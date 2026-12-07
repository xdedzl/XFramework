using System;
using System.Collections.Generic;
using UnityEngine;

namespace XFramework
{
    /// <summary>
    /// 全局鼠标光标状态调度器。业务只提交状态，最终 Cursor 状态只在这里写入。
    /// </summary>
    public static class GameCursor
    {
        public const int PriorityDebug = 4000;
        public const int PriorityProcedureVisible = 3000;
        public const int PriorityUI = 2000;
        public const int PriorityProcedureHidden = 0;

        public const string SourceProcedure = "Procedure";
        public const string SourceDebug = "Debug";
        public const string PanelSourcePrefix = "Panel:";

        private struct Request
        {
            public bool Visible;
            public CursorLockMode LockMode;
            public int Priority;
            public long Sequence;
        }

        private static readonly Dictionary<string, Request> s_Requests = new Dictionary<string, Request>();
        private static long s_Sequence;
        private static bool s_HasFocus = true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRuntimeState()
        {
            Application.focusChanged -= OnFocusChanged;
            Application.focusChanged += OnFocusChanged;
            s_Requests.Clear();
            s_Sequence = 0;
            s_HasFocus = Application.isFocused;
            Apply();
        }

        /// <summary>
        /// 设置某个来源的光标状态；同来源会覆盖，不同来源按优先级和设置顺序取最高。
        /// </summary>
        public static void SetState(string source, bool visible, CursorLockMode lockMode, int priority)
        {
            if (string.IsNullOrWhiteSpace(source))
            {
                throw new ArgumentException("Cursor state source cannot be empty.", nameof(source));
            }

            s_Requests[source] = new Request
            {
                Visible = visible,
                LockMode = lockMode,
                Priority = priority,
                Sequence = ++s_Sequence
            };
            Apply();
        }

        /// <summary>
        /// 清除某个来源的光标状态。
        /// </summary>
        public static void ClearState(string source)
        {
            if (string.IsNullOrWhiteSpace(source))
            {
                throw new ArgumentException("Cursor state source cannot be empty.", nameof(source));
            }

            if (s_Requests.Remove(source))
            {
                Apply();
            }
        }

        /// <summary>
        /// 查询某个来源是否仍有状态。
        /// </summary>
        public static bool HasState(string source)
        {
            if (string.IsNullOrWhiteSpace(source))
            {
                throw new ArgumentException("Cursor state source cannot be empty.", nameof(source));
            }

            return s_Requests.ContainsKey(source);
        }

        private static void Apply()
        {
            if (!s_HasFocus)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                return;
            }

            bool hasTarget = false;
            Request target = default;
            foreach (Request request in s_Requests.Values)
            {
                if (!hasTarget || request.Priority > target.Priority ||
                    request.Priority == target.Priority && request.Sequence > target.Sequence)
                {
                    target = request;
                    hasTarget = true;
                }
            }

            if (!hasTarget)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                return;
            }

            Cursor.lockState = target.LockMode;
            Cursor.visible = target.Visible;
        }

        private static void OnFocusChanged(bool hasFocus)
        {
            s_HasFocus = hasFocus;
            Apply();
        }
    }
}
