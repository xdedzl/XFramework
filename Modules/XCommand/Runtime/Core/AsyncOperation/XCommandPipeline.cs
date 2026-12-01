using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif
using Object = UnityEngine.Object;

namespace XFramework.Command
{
    public enum XCommandOperationState
    {
        Queued,
        Running,
        Succeeded,
        Failed,
        Cancelled
    }

    public sealed class XCommandOperationInfo
    {
        internal XCommandOperationInfo(long id, string name, Func<XCommandOperationContext, IEnumerator> routineFactory)
        {
            Id = id;
            Name = name;
            State = XCommandOperationState.Queued;
            CreatedTimeUtc = DateTime.UtcNow;
            RoutineFactory = routineFactory;
        }

        internal XCommandOperationInfo(long id, string name, XCommandOperationState state, DateTime createdTimeUtc, DateTime? startedTimeUtc, DateTime? completedTimeUtc, double durationMilliseconds, string output, string error, bool canCancel)
        {
            Id = id;
            Name = name;
            State = state;
            CreatedTimeUtc = createdTimeUtc;
            StartedTimeUtc = startedTimeUtc;
            CompletedTimeUtc = completedTimeUtc;
            DurationMilliseconds = durationMilliseconds;
            Output = output ?? string.Empty;
            Error = error ?? string.Empty;
            CanCancel = canCancel;
        }

        public long Id { get; }
        public string Name { get; }
        public XCommandOperationState State { get; internal set; }
        public DateTime CreatedTimeUtc { get; }
        public DateTime? StartedTimeUtc { get; internal set; }
        public DateTime? CompletedTimeUtc { get; internal set; }
        public double DurationMilliseconds { get; internal set; }
        public string Output { get; internal set; } = string.Empty;
        public string Error { get; internal set; } = string.Empty;
        internal bool CanCancel { get; set; } = true;

        internal Func<XCommandOperationContext, IEnumerator> RoutineFactory { get; }
        internal bool CancellationRequested { get; set; }
    }

    public sealed class XCommandOperationContext
    {
        private readonly XCommandOperationInfo m_Operation;

        public XCommandOperationContext(XCommandOperationInfo operation)
        {
            m_Operation = operation;
        }

        public long Id => m_Operation.Id;
        public bool IsCancellationRequested => m_Operation.CancellationRequested;

        public void SetOutput(string output)
        {
            m_Operation.Output = output ?? string.Empty;
        }
    }

    /// <summary>可被 XCommandPipeline 调度执行的跨帧异步操作：提交后立即返回 operation id，结果由调度器逐帧推进。</summary>
    public interface IXCommandAsyncOperation
    {
        /// <summary>操作名称，写入 operation 记录与日志。</summary>
        string Name { get; }

        /// <summary>是否允许通过 operation-cancel 取消。</summary>
        bool CanCancel { get; }

        /// <summary>在主线程执行的协程体；由调度器逐帧驱动，支持嵌套 IEnumerator。</summary>
        IEnumerator Run(XCommandOperationContext context);
    }

    public sealed class XCommandPipeline
    {
        internal XCommandPipeline()
        {
        }

        private const int OperationHistoryLimit = 100;
        private readonly Queue<XCommandOperationInfo> s_PendingOperations = new Queue<XCommandOperationInfo>();
        private readonly List<XCommandOperationInfo> s_Operations = new List<XCommandOperationInfo>();
        private long s_NextOperationId = 1;
        private XCommandPipelineRunner s_Runner;
        private Coroutine s_OperationCoroutine;
        private bool s_IsRunnerActive;
        private bool s_IsRunning;
#if UNITY_EDITOR
        private IEnumerator s_EditorOperationEnumerator;
#endif
        private Func<object> s_EditorStopHandler;

        public IReadOnlyList<XCommandOperationInfo> Operations => s_Operations;

        public void SetEditorStopHandler(Func<object> handler)
        {
            s_EditorStopHandler = handler;
        }

        internal void Start()
        {
            s_IsRunning = true;
        }

        internal void Stop()
        {
            s_IsRunning = false;
            CancelAllOperations();
        }

        public object StopRunning()
        {
            if (Application.isEditor)
            {
                if (s_EditorStopHandler == null)
                    throw new InvalidOperationException("XCommand Editor stop handler is not registered.");
                return s_EditorStopHandler.Invoke();
            }
            Application.Quit();
            return "Quit requested.";
        }

        internal void ResetRunner()
        {
#if UNITY_EDITOR
            StopEditorOperations();
#endif
            if (s_Runner != null)
            {
                if (s_OperationCoroutine != null)
                    s_Runner.StopCoroutine(s_OperationCoroutine);
                // 退出 Play 后 delayCall 会在 Edit 模式下执行，此时必须用 DestroyImmediate
                if (Application.isPlaying)
                    Object.Destroy(s_Runner.gameObject);
                else
                    Object.DestroyImmediate(s_Runner.gameObject);
            }
            s_Runner = null;
            s_OperationCoroutine = null;
            s_IsRunnerActive = false;
        }

        internal void ResetOperations()
        {
            ResetRunner();
            s_PendingOperations.Clear();
            s_Operations.Clear();
            s_NextOperationId = 1;
            XCommand.Hub.RequestCommandRuntimeReset();
        }

        /// <summary>提交一个跨帧操作，返回包含 operation id 与初始状态的 JSON。</summary>
        public string RunOperation(IXCommandAsyncOperation operation)
        {
            if (!s_IsRunning)
            {
                DateTime now = DateTime.UtcNow;
                var disabledOperation = new XCommandOperationInfo(0, operation?.Name ?? string.Empty, XCommandOperationState.Failed, now, null, now, 0d, string.Empty, "XCommand 已关闭。", false);
                return SerializeOperation(disabledOperation);
            }

            long operationId = EnqueueOperation(operation);
            TryGetOperation(operationId, out XCommandOperationInfo info);
            return SerializeOperation(info);
        }

        public bool TryGetOperation(long operationId, out XCommandOperationInfo operation)
        {
            operation = s_Operations.Find(item => item.Id == operationId);
            return operation != null;
        }

        public bool CancelOperation(long operationId)
        {
            if (!TryGetOperation(operationId, out XCommandOperationInfo operation) || IsCompleted(operation.State))
                return false;
            if (!operation.CanCancel)
            {
                return false;
            }
            operation.CancellationRequested = true;
            if (operation.State == XCommandOperationState.Queued)
                CompleteOperation(operation, XCommandOperationState.Cancelled, "操作已取消。");
            return true;
        }

        public int CancelAllOperations()
        {
            int cancelled = 0;
            for (int i = 0; i < s_Operations.Count; i++)
            {
                if (CancelOperation(s_Operations[i].Id))
                    cancelled++;
            }
            return cancelled;
        }

        /// <summary>恢复跨程序集重载保留的 operation；仅供 Editor 侧编译/播放模式 operation 使用。</summary>
        internal void RestoreOperation(string operationJson, bool canCancel)
        {
            if (string.IsNullOrWhiteSpace(operationJson))
            {
                return;
            }

            XCommandOperationJson data;
            try
            {
                data = JsonUtility.FromJson<XCommandOperationJson>(operationJson);
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"[XCommand] 恢复 operation 失败：{exception.Message}");
                return;
            }

            if (data == null || data.id <= 0 || string.IsNullOrWhiteSpace(data.name))
            {
                return;
            }
            if (!Enum.TryParse(data.state, true, out XCommandOperationState state))
            {
                return;
            }
            if (!DateTime.TryParse(data.createdTimeUtc, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime createdTimeUtc))
            {
                return;
            }

            DateTime? startedTimeUtc = null;
            DateTime? completedTimeUtc = null;
            if (!string.IsNullOrEmpty(data.startedTimeUtc))
            {
                if (!DateTime.TryParse(data.startedTimeUtc, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime startedTime))
                {
                    return;
                }
                startedTimeUtc = startedTime;
            }
            if (!string.IsNullOrEmpty(data.completedTimeUtc))
            {
                if (!DateTime.TryParse(data.completedTimeUtc, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime completedTime))
                {
                    return;
                }
                completedTimeUtc = completedTime;
            }

            s_Operations.RemoveAll(item => item.Id == data.id);
            XCommandOperationInfo operation = new XCommandOperationInfo(data.id, data.name, state, createdTimeUtc, startedTimeUtc, completedTimeUtc, data.durationMilliseconds, data.output, data.error, canCancel);
            s_Operations.Add(operation);
            s_Operations.Sort((left, right) => left.Id.CompareTo(right.Id));
            if (data.id >= s_NextOperationId)
            {
                s_NextOperationId = data.id + 1;
            }
            TrimOperationHistory();
        }

        internal string SerializeOperation(XCommandOperationInfo operation, bool prettyPrint = false)
        {
            return JsonUtility.ToJson(XCommandOperationJson.From(operation), prettyPrint);
        }

        internal string SerializeOperations(int limit, bool prettyPrint = false)
        {
            int count = Mathf.Clamp(limit, 1, OperationHistoryLimit);
            var output = new XCommandOperationListJson();
            for (int i = s_Operations.Count - 1; i >= 0 && output.operations.Count < count; i--)
                output.operations.Add(XCommandOperationJson.From(s_Operations[i]));
            output.count = output.operations.Count;
            return JsonUtility.ToJson(output, prettyPrint);
        }

        internal long EnqueueOperation(IXCommandAsyncOperation operation)
        {
            if (operation == null)
                throw new ArgumentNullException(nameof(operation));
            if (string.IsNullOrWhiteSpace(operation.Name))
                throw new ArgumentException("操作名称不能为空。", nameof(operation));
            bool hasExistingWork = s_PendingOperations.Count > 0;
            if (!hasExistingWork)
            {
                for (int i = 0; i < s_Operations.Count; i++)
                {
                    XCommandOperationState state = s_Operations[i].State;
                    if (state == XCommandOperationState.Queued || state == XCommandOperationState.Running)
                    {
                        hasExistingWork = true;
                        break;
                    }
                }
            }
            if (!hasExistingWork)
            {
                ResetRunner();
            }
            var info = new XCommandOperationInfo(s_NextOperationId++, operation.Name, context => operation.Run(context));
            info.CanCancel = operation.CanCancel;
            s_Operations.Add(info);
            s_PendingOperations.Enqueue(info);
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                StartEditorOperations();
                return info.Id;
            }
#endif
            if (s_Runner != null && !s_Runner.isActiveAndEnabled)
            {
                Object.Destroy(s_Runner.gameObject);
                s_Runner = null;
            }
            if (!s_IsRunnerActive || s_Runner == null || s_OperationCoroutine == null)
            {
                s_IsRunnerActive = false;
                s_OperationCoroutine = null;
                EnsureRunner();
                s_IsRunnerActive = true;
                Coroutine runner = s_Runner.StartCoroutine(RunOperations());
                if (s_IsRunnerActive)
                    s_OperationCoroutine = runner;
            }
            return info.Id;
        }

        /// <summary>用委托实现 IXCommandAsyncOperation，便于业务程序集快速接入。</summary>
        public sealed class DelegateOperation : IXCommandAsyncOperation
        {
            private readonly Func<XCommandOperationContext, IEnumerator> routineFactory;

            public DelegateOperation(string name, Func<XCommandOperationContext, IEnumerator> routineFactory)
            {
                if (string.IsNullOrWhiteSpace(name))
                    throw new ArgumentException("操作名称不能为空。", nameof(name));
                Name = name;
                this.routineFactory = routineFactory ?? throw new ArgumentNullException(nameof(routineFactory));
            }

            public string Name { get; }
            public bool CanCancel => true;

            public IEnumerator Run(XCommandOperationContext context)
            {
                return routineFactory(context);
            }
        }
#if UNITY_EDITOR
        private void StartEditorOperations()
        {
            if (s_IsRunnerActive)
            {
                return;
            }

            s_EditorOperationEnumerator = RunOperations();
            s_IsRunnerActive = true;
            EditorApplication.update -= TickEditorOperations;
            EditorApplication.update += TickEditorOperations;
            TickEditorOperations();
        }

        private void TickEditorOperations()
        {
            if (!s_IsRunnerActive || s_EditorOperationEnumerator == null)
            {
                EditorApplication.update -= TickEditorOperations;
                return;
            }

            try
            {
                if (!s_EditorOperationEnumerator.MoveNext())
                {
                    EditorApplication.update -= TickEditorOperations;
                    s_EditorOperationEnumerator = null;
                }
            }
            catch (Exception exception)
            {
                EditorApplication.update -= TickEditorOperations;
                s_EditorOperationEnumerator = null;
                s_IsRunnerActive = false;
                Debug.LogException(exception);
            }
        }

        private void StopEditorOperations()
        {
            EditorApplication.update -= TickEditorOperations;
            if (s_EditorOperationEnumerator is IDisposable disposable)
            {
                disposable.Dispose();
            }
            s_EditorOperationEnumerator = null;
        }
#endif

        private void EnsureRunner()
        {
            if (s_Runner != null)
                return;
            var gameObject = new GameObject("[XFramework XCommand Pipeline]") {
                hideFlags = HideFlags.HideAndDontSave,
            };
            if (Application.isPlaying)
            {
                Object.DontDestroyOnLoad(gameObject);
            }
            s_Runner = gameObject.AddComponent<XCommandPipelineRunner>();
        }

        private IEnumerator RunOperations()
        {
            try
            {
                while (s_PendingOperations.Count > 0)
                {
                    XCommandOperationInfo operation = s_PendingOperations.Dequeue();
                    if (operation.State == XCommandOperationState.Cancelled)
                        continue;

                    operation.State = XCommandOperationState.Running;
                    operation.StartedTimeUtc = DateTime.UtcNow;
                    var context = new XCommandOperationContext(operation);
                    Exception failure = null;
                    var enumerators = new Stack<IEnumerator>();
                    try
                    {
                        enumerators.Push(operation.RoutineFactory(context));
                        while (enumerators.Count > 0 && !operation.CancellationRequested)
                        {
                            IEnumerator current = enumerators.Peek();
                            bool moved;
                            object yielded = null;
                            try
                            {
                                moved = current.MoveNext();
                                if (moved)
                                    yielded = current.Current;
                            }
                            catch (Exception exception)
                            {
                                failure = exception;
                                break;
                            }

                            if (!moved)
                            {
                                try
                                {
                                    (enumerators.Pop() as IDisposable)?.Dispose();
                                }
                                catch (Exception exception)
                                {
                                    failure = exception;
                                    break;
                                }
                                continue;
                            }

                            if (yielded is IEnumerator nested)
                                enumerators.Push(nested);
                            else
                                yield return yielded;
                        }
                    }
                    finally
                    {
                        while (enumerators.Count > 0)
                        {
                            try
                            {
                                (enumerators.Pop() as IDisposable)?.Dispose();
                            }
                            catch (Exception exception)
                            {
                                if (failure == null)
                                    failure = exception;
                            }
                        }
                    }

                    if (operation.CancellationRequested)
                    {
                        string cancellationError = "操作已取消。";
                        if (failure != null)
                        {
                            cancellationError += $" 取消清理失败：{failure}";
                        }
                        CompleteOperation(operation, XCommandOperationState.Cancelled, cancellationError);
                    }
                    else if (failure != null)
                        CompleteOperation(operation, XCommandOperationState.Failed, failure.ToString());
                    else
                        CompleteOperation(operation, XCommandOperationState.Succeeded, string.Empty);
                }
            }
            finally
            {
                s_OperationCoroutine = null;
                s_IsRunnerActive = false;
            }
        }

        private void CompleteOperation(XCommandOperationInfo operation, XCommandOperationState state, string error)
        {
            if (IsCompleted(operation.State))
                return;
            operation.State = state;
            operation.Error = error ?? string.Empty;
            operation.CompletedTimeUtc = DateTime.UtcNow;
            DateTime started = operation.StartedTimeUtc ?? operation.CreatedTimeUtc;
            operation.DurationMilliseconds = (operation.CompletedTimeUtc.Value - started).TotalMilliseconds;
            Debug.Log($"[XCommand] {SerializeOperation(operation)}");
            TrimOperationHistory();
        }

        private void TrimOperationHistory()
        {
            while (s_Operations.Count > OperationHistoryLimit && IsCompleted(s_Operations[0].State))
                s_Operations.RemoveAt(0);
        }

        private bool IsCompleted(XCommandOperationState state)
        {
            return state == XCommandOperationState.Succeeded || state == XCommandOperationState.Failed || state == XCommandOperationState.Cancelled;
        }

        [Serializable]
        internal sealed class XCommandOperationJson
        {
            public long id;
            public string name;
            public string state;
            public string createdTimeUtc;
            public string startedTimeUtc;
            public string completedTimeUtc;
            public double durationMilliseconds;
            public string output;
            public string error;

            internal static XCommandOperationJson From(XCommandOperationInfo operation)
            {
                return new XCommandOperationJson {
                    id = operation.Id,
                    name = operation.Name,
                    state = operation.State.ToString(),
                    createdTimeUtc = operation.CreatedTimeUtc.ToString("O"),
                    startedTimeUtc = operation.StartedTimeUtc?.ToString("O") ?? string.Empty,
                    completedTimeUtc = operation.CompletedTimeUtc?.ToString("O") ?? string.Empty,
                    durationMilliseconds = operation.DurationMilliseconds,
                    output = operation.Output,
                    error = operation.Error,
                };
            }
        }

        [Serializable]
        private sealed class XCommandOperationListJson
        {
            public int count;
            public List<XCommandOperationJson> operations = new List<XCommandOperationJson>();
        }

        [ExecuteInEditMode]
        [ExecuteAlways]
        private sealed class XCommandPipelineRunner : MonoBehaviour
        {
        }
    }
}
