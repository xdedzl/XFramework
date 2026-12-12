using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace XFramework.Command
{
    public enum XFrameworkCliProcessType
    {
        Editor,
        DevelopmentPlayer
    }

    public sealed class XFrameworkCliServer
    {
        internal XFrameworkCliServer(IXFrameworkCliOperationProvider operationProvider)
        {
            s_OperationProvider = operationProvider;
        }

        private const int ProtocolVersion = 1;
        private const int MaxRequestBytes = 4 * 1024 * 1024;
        private const int MaxHistoryPageBytes = 4 * 1024 * 1024;
        private const int MaxHistoryPageSize = 100;
        private const int MaxHistoryTextCharacters = 65536;
        private const double DefaultOperationTimeoutSeconds = 60d;
        private const double OperationRestoreGraceSeconds = 5d;
        private readonly object s_StateLock = new object();
        private readonly ConcurrentQueue<PendingRequest> s_PendingRequests = new ConcurrentQueue<PendingRequest>();
        private readonly ConcurrentQueue<Exception> s_BackgroundErrors = new ConcurrentQueue<Exception>();
        private readonly List<PendingOperationResponse> s_PendingOperations = new List<PendingOperationResponse>();
        private readonly JsonSerializerSettings s_JsonSettings = new JsonSerializerSettings {
            Culture = CultureInfo.InvariantCulture,
            NullValueHandling = NullValueHandling.Include,
            ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
        };

        private TcpListener s_Listener;
        private Thread s_ListenerThread;
        private volatile bool s_IsRunning;
        private int s_Port;
        private XFrameworkCliProcessType s_ProcessType;
        private string s_ProjectPath;
        private string s_RegistrationPath;
        private IXFrameworkCliOperationProvider s_OperationProvider;
        private string instanceId;
        private XFrameworkLanDiscovery lanDiscovery;
        private volatile XFrameworkCliServerInfo pingServerInfo;

        public bool IsRunning => s_IsRunning;
        public int Port => s_Port;

        internal void Start(XFrameworkCliProcessType processType, string projectPath)
        {
            lock (s_StateLock)
            {
                if (s_IsRunning)
                    return;

                var listener = new TcpListener(IPAddress.Any, 0);
                listener.Start();
                try
                {
                    s_Listener = listener;
                    s_Port = ((IPEndPoint)listener.LocalEndpoint).Port;
                    s_ProcessType = processType;
                    s_ProjectPath = Path.GetFullPath(projectPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    instanceId = CreateInstanceId();
                    pingServerInfo = CreateServerInfo();
                    s_IsRunning = true;
#if UNITY_EDITOR || UNITY_STANDALONE
                    WriteRegistration();
#endif
                    if (Application.platform == RuntimePlatform.WindowsEditor || Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.Android)
                    {
                        lanDiscovery = new XFrameworkLanDiscovery(CreateAnnouncement(), s_BackgroundErrors.Enqueue);
                        lanDiscovery.Start();
                    }
                    s_ListenerThread = new Thread(ListenLoop) {
                        IsBackground = true,
                        Name = "XFramework CLI Server",
                    };
                    s_ListenerThread.Start(listener);
                }
                catch
                {
                    lanDiscovery?.Stop();
                    lanDiscovery = null;
                    pingServerInfo = null;
                    s_IsRunning = false;
                    s_Listener = null;
                    s_Port = 0;
                    listener.Stop();
                    throw;
                }
            }
        }

        internal void Stop()
        {
            TcpListener listener;
            Thread listenerThread;
            string registrationPath;
            XFrameworkLanDiscovery discovery;
            lock (s_StateLock)
            {
                if (!s_IsRunning)
                    return;
                s_IsRunning = false;
                listener = s_Listener;
                listenerThread = s_ListenerThread;
                registrationPath = s_RegistrationPath;
                discovery = lanDiscovery;
                lanDiscovery = null;
                s_Listener = null;
                s_ListenerThread = null;
                s_RegistrationPath = null;
                pingServerInfo = null;
                s_Port = 0;
            }

            discovery?.Stop();
            listener.Stop();
            if (listenerThread != null && listenerThread != Thread.CurrentThread)
                listenerThread.Join(1000);

            while (s_PendingRequests.TryDequeue(out PendingRequest request))
                CompleteRequest(request, CreateErrorResponse(request.Request?.requestId, 4, "ServerStopped", "XFramework CLI Server has stopped."));
            for (int i = 0; i < s_PendingOperations.Count; i++)
            {
                PendingRequest request = s_PendingOperations[i].Request;
                CompleteRequest(request, CreateErrorResponse(request.Request?.requestId, 4, "ServerStopped", "XFramework CLI Server has stopped."));
            }
            s_PendingOperations.Clear();

            if (!string.IsNullOrEmpty(registrationPath) && File.Exists(registrationPath))
            {
                try
                {
                    File.Delete(registrationPath);
                }
                catch (Exception exception)
                {
                    UnityEngine.Debug.LogException(exception);
                }
            }
        }

        internal void Pump()
        {
            XFrameworkCliServerInfo currentPingServerInfo = pingServerInfo;
            if (currentPingServerInfo != null && currentPingServerInfo.isPlaying != Application.isPlaying)
            {
                pingServerInfo = CreateServerInfo();
            }

            while (s_BackgroundErrors.TryDequeue(out Exception backgroundError))
                UnityEngine.Debug.LogException(backgroundError);

            while (s_PendingRequests.TryDequeue(out PendingRequest pendingRequest))
            {
                try
                {
                    ProcessRequest(pendingRequest);
                }
                catch (Exception exception)
                {
                    CompleteRequest(pendingRequest, CreateExceptionResponse(pendingRequest.Request?.requestId, 1, "Failed", exception));
                }
            }

            UpdatePendingOperations();
        }

        private void ListenLoop(object state)
        {
            var listener = (TcpListener)state;
            while (s_IsRunning)
            {
                try
                {
                    TcpClient client = listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(HandleClient, client);
                }
                catch (SocketException exception)
                {
                    if (s_IsRunning)
                        s_BackgroundErrors.Enqueue(exception);
                }
                catch (ObjectDisposedException)
                {
                    if (s_IsRunning)
                        s_BackgroundErrors.Enqueue(new InvalidOperationException("XFramework CLI listener was disposed while running."));
                }
                catch (Exception exception)
                {
                    s_BackgroundErrors.Enqueue(exception);
                }
            }
        }

        private void HandleClient(object state)
        {
            using (var client = (TcpClient)state)
            {
                client.ReceiveTimeout = 5000;
                client.SendTimeout = 5000;
                NetworkStream stream = client.GetStream();
                PendingRequest pendingRequest = null;
                try
                {
                    string requestJson = ReadRequest(stream);
                    var request = JsonConvert.DeserializeObject<XFrameworkCliRequest>(requestJson, s_JsonSettings);
                    pendingRequest = new PendingRequest(request);
                    lock (s_StateLock)
                    {
                        if (s_IsRunning)
                        {
                            if (string.Equals(request?.action?.Trim(), "ping", StringComparison.OrdinalIgnoreCase))
                            {
                                ProcessRequest(pendingRequest);
                            }
                            else
                            {
                                s_PendingRequests.Enqueue(pendingRequest);
                            }
                        }
                        else
                            CompleteRequest(pendingRequest, CreateErrorResponse(request?.requestId, 4, "ServerStopped", "XFramework CLI Server has stopped."));
                    }
                    pendingRequest.Completed.Wait();
                    WriteResponse(stream, pendingRequest.Response);
                }
                catch (Exception exception)
                {
                    if (pendingRequest == null)
                    {
                        try
                        {
                            WriteResponse(stream, CreateExceptionResponse(null, 4, "ProtocolError", exception));
                        }
                        catch (Exception writeException)
                        {
                            s_BackgroundErrors.Enqueue(writeException);
                        }
                    }
                }
                finally
                {
                    pendingRequest?.Completed.Dispose();
                }
            }
        }

        private string ReadRequest(NetworkStream stream)
        {
            using (var buffer = new MemoryStream())
            {
                bool endedWithNewline = false;
                while (buffer.Length <= MaxRequestBytes)
                {
                    int value = stream.ReadByte();
                    if (value < 0)
                        break;
                    if (value == '\n')
                    {
                        endedWithNewline = true;
                        break;
                    }
                    if (value != '\r')
                        buffer.WriteByte((byte)value);
                }
                if (buffer.Length > MaxRequestBytes)
                    throw new InvalidDataException($"CLI request exceeds {MaxRequestBytes} bytes.");
                if (!endedWithNewline)
                    throw new InvalidDataException("CLI request must end with a newline.");
                return Encoding.UTF8.GetString(buffer.ToArray());
            }
        }

        private void WriteResponse(NetworkStream stream, XFrameworkCliResponse response)
        {
            string json = JsonConvert.SerializeObject(response, Formatting.None, s_JsonSettings) + "\n";
            byte[] bytes = new UTF8Encoding(false).GetBytes(json);
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush();
        }

        private void ProcessRequest(PendingRequest pendingRequest)
        {
            XFrameworkCliRequest request = pendingRequest.Request;
            if (request == null)
            {
                CompleteRequest(pendingRequest, CreateErrorResponse(null, 4, "ProtocolError", "Request JSON cannot be null."));
                return;
            }
            if (request.protocolVersion != ProtocolVersion)
            {
                CompleteRequest(pendingRequest, CreateErrorResponse(request.requestId, 4, "ProtocolError", $"Unsupported protocol version: {request.protocolVersion}."));
                return;
            }
            if (string.IsNullOrWhiteSpace(request.requestId))
            {
                CompleteRequest(pendingRequest, CreateErrorResponse(null, 4, "ProtocolError", "requestId cannot be empty."));
                return;
            }

            if (!string.IsNullOrEmpty(request.instanceId) && !string.Equals(request.instanceId, instanceId, StringComparison.Ordinal))
            {
                CompleteRequest(pendingRequest, CreateErrorResponse(request.requestId, 4, "TargetChanged", "The target Unity instance has changed."));
                return;
            }

            switch (request.action?.Trim().ToLowerInvariant())
            {
                case "ping":
                    CompleteRequest(pendingRequest, new XFrameworkCliResponse {
                        protocolVersion = ProtocolVersion,
                        requestId = request.requestId,
                        exitCode = 0,
                        status = "Succeeded",
                        message = "XFramework CLI Server is ready.",
                        server = pingServerInfo,
                    });
                    break;
                case "commands":
                    CompleteRequest(pendingRequest, CreateCommandsResponse(request));
                    break;
                case "diagnostics":
                    CompleteRequest(pendingRequest, CreateDiagnosticsResponse(request.requestId));
                    break;
                case "history":
                    CompleteRequest(pendingRequest, CreateHistoryResponse(request));
                    break;
                case "history-text":
                    CompleteRequest(pendingRequest, CreateHistoryTextResponse(request));
                    break;
                case "history-input":
                    CompleteRequest(pendingRequest, CreateHistoryInputResponse(request));
                    break;
                case "execute":
                    ExecuteCommand(pendingRequest);
                    break;
                case "wait-operation":
                    WaitOperation(pendingRequest);
                    break;
                default:
                    CompleteRequest(pendingRequest, CreateErrorResponse(request.requestId, 4, "ProtocolError", $"Unsupported action: {request.action}"));
                    break;
            }
        }

        private XFrameworkCliResponse CreateCommandsResponse(XFrameworkCliRequest request)
        {
            XFrameworkCliResponse response = CreateSuccessResponse(request.requestId, "Commands discovered.");
            response.commands = new List<XFrameworkCliCommandInfo>();
            response.modes = new List<XFrameworkCliModeInfo>();
            bool hasEditor = false, hasRuntime = false, hasBoth = false;
            IReadOnlyList<XCommandDescriptor> commands = request.includeHidden ? XCommand.Registry.Commands : XCommand.Registry.VisibleCommands;
            for (int i = 0; i < commands.Count; i++)
            {
                XCommandDescriptor command = commands[i];
                bool available = XCommand.Registry.CanExecute(command);
                if (!request.availableOnly || available)
                {
                    response.commands.Add(CreateCommandInfo(command));
                    switch (command.Mode)
                    {
                        case XCommandMode.Editor:
                            hasEditor = true;
                            break;
                        case XCommandMode.Runtime:
                            hasRuntime = true;
                            break;
                        case XCommandMode.Both:
                            hasBoth = true;
                            break;
                    }
                }
            }
            if (hasEditor)
            {
                response.modes.Add(new XFrameworkCliModeInfo {
                    mode = XCommandMode.Editor.ToString(),
                    displayName = GetCommandModeDisplayName(XCommandMode.Editor),
                    order = 0,
                });
            }
            if (hasRuntime)
            {
                response.modes.Add(new XFrameworkCliModeInfo {
                    mode = XCommandMode.Runtime.ToString(),
                    displayName = GetCommandModeDisplayName(XCommandMode.Runtime),
                    order = 1,
                });
            }
            if (hasBoth)
            {
                response.modes.Add(new XFrameworkCliModeInfo {
                    mode = XCommandMode.Both.ToString(),
                    displayName = GetCommandModeDisplayName(XCommandMode.Both),
                    order = 2,
                });
            }
            return response;
        }

        private XFrameworkCliResponse CreateDiagnosticsResponse(string requestId)
        {
            XFrameworkCliResponse response = CreateSuccessResponse(requestId, "Diagnostics discovered.");
            response.diagnostics = new List<XFrameworkCliDiagnosticInfo>();
            IReadOnlyList<XCommandDiagnostic> diagnostics = XCommand.Registry.Diagnostics;
            for (int i = 0; i < diagnostics.Count; i++)
            {
                XCommandDiagnostic diagnostic = diagnostics[i];
                response.diagnostics.Add(new XFrameworkCliDiagnosticInfo {
                    command = diagnostic.Command,
                    message = diagnostic.Message,
                    declaringType = diagnostic.DeclaringTypeName,
                    method = diagnostic.MethodName,
                });
            }
            return response;
        }

        private XFrameworkCliResponse CreateHistoryResponse(XFrameworkCliRequest request)
        {
            if (request.afterRecordId < 0 || request.pageSize < 0)
            {
                return CreateErrorResponse(request.requestId, 2, "InvalidArguments", "afterRecordId and pageSize cannot be negative.");
            }

            XFrameworkCliResponse response = CreateSuccessResponse(request.requestId, "Command history discovered.");
            response.historyVersion = XCommand.Hub.HistoryVersion;
            bool sameVersion = string.Equals(request.historyVersion, response.historyVersion, StringComparison.Ordinal);
            if (request.afterRecordId > 0 && !sameVersion)
            {
                return CreateErrorResponse(request.requestId, 4, "HistoryChanged", "Command history changed while reading pages; restart from the first page.");
            }

            IReadOnlyList<XCommandRecord> records = XCommand.Hub.Records;
            response.unchanged = request.afterRecordId == 0 && sameVersion;
            response.recordLimit = XCommand.Hub.RecordLimit;
            response.recordCount = records.Count;
            response.commandHistoryCount = XCommand.Hub.CommandHistory.Count;
            response.nextRecordId = request.afterRecordId;
            if (response.unchanged)
            {
                return response;
            }

            int pageSize = request.pageSize == 0 ? MaxHistoryPageSize : Math.Min(request.pageSize, MaxHistoryPageSize);
            response.records = new List<XFrameworkCliRecordInfo>(pageSize);
            if (request.afterRecordId == 0)
            {
                IReadOnlyList<string> commandHistory = XCommand.Hub.CommandHistory;
                int historyBytes = 2;
                for (int i = 0; i < commandHistory.Count; i++)
                {
                    historyBytes += Encoding.UTF8.GetByteCount(JsonConvert.SerializeObject(commandHistory[i], Formatting.None, s_JsonSettings)) + (i == 0 ? 0 : 1);
                    if (historyBytes > MaxHistoryPageBytes / 2)
                    {
                        break;
                    }
                }
                if (historyBytes <= MaxHistoryPageBytes / 2)
                {
                    response.commandHistory = new List<string>(commandHistory);
                }
            }
            response.nextRecordId = long.MaxValue;
            int pageBytes = Encoding.UTF8.GetByteCount(JsonConvert.SerializeObject(response, Formatting.None, s_JsonSettings));
            response.nextRecordId = request.afterRecordId;
            for (int i = 0; i < records.Count; i++)
            {
                XCommandRecord record = records[i];
                if (record.Id <= request.afterRecordId)
                {
                    continue;
                }
                if (response.records.Count == pageSize)
                {
                    response.hasMore = true;
                    break;
                }

                XFrameworkCliRecordInfo info = CreateHistoryRecordInfo(record);
                int recordBytes = Encoding.UTF8.GetByteCount(JsonConvert.SerializeObject(info, Formatting.None, s_JsonSettings)) + (response.records.Count == 0 ? 0 : 1);
                if (response.records.Count > 0 && pageBytes + recordBytes > MaxHistoryPageBytes)
                {
                    response.hasMore = true;
                    break;
                }
                response.records.Add(info);
                response.nextRecordId = record.Id;
                pageBytes += recordBytes;
            }
            return response;
        }

        private XFrameworkCliRecordInfo CreateHistoryRecordInfo(XCommandRecord record)
        {
            return new XFrameworkCliRecordInfo {
                id = record.Id,
                createdTimeUtc = record.ExecutedAtUtc.ToString("O", CultureInfo.InvariantCulture),
                completedTimeUtc = record.CompletedAtUtc?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
                source = record.Source.ToString(),
                state = record.State.ToString(),
                commandLine = GetHistoryTextChunk(record.CommandLine ?? string.Empty, 0),
                commandLineLength = record.CommandLine?.Length ?? 0,
                status = record.Status.ToString(),
                durationMilliseconds = record.DurationMilliseconds,
                message = GetHistoryTextChunk(record.Message ?? string.Empty, 0),
                messageLength = record.Message?.Length ?? 0,
                output = GetHistoryTextChunk(record.Output ?? string.Empty, 0),
                outputLength = record.Output?.Length ?? 0,
                exception = GetHistoryTextChunk(record.Exception ?? string.Empty, 0),
                exceptionLength = record.Exception?.Length ?? 0,
            };
        }

        private XFrameworkCliResponse CreateHistoryTextResponse(XFrameworkCliRequest request)
        {
            if (!string.Equals(request.historyVersion, XCommand.Hub.HistoryVersion, StringComparison.Ordinal))
            {
                return CreateErrorResponse(request.requestId, 4, "HistoryChanged", "Command history changed; refresh history before reading the full text.");
            }
            if (request.recordId <= 0 || request.textOffset < 0 || (request.recordField != "output" && request.recordField != "exception" && request.recordField != "commandLine" && request.recordField != "message"))
            {
                return CreateErrorResponse(request.requestId, 2, "InvalidArguments", "A positive recordId, a commandLine, message, output or exception recordField, and a nonnegative textOffset are required.");
            }

            IReadOnlyList<XCommandRecord> records = XCommand.Hub.Records;
            for (int i = 0; i < records.Count; i++)
            {
                XCommandRecord record = records[i];
                if (record.Id != request.recordId)
                {
                    continue;
                }

                string text;
                switch (request.recordField)
                {
                    case "commandLine":
                        text = record.CommandLine;
                        break;
                    case "message":
                        text = record.Message;
                        break;
                    case "output":
                        text = record.Output;
                        break;
                    default:
                        text = record.Exception;
                        break;
                }
                text = text ?? string.Empty;
                if (request.textOffset > text.Length)
                {
                    return CreateErrorResponse(request.requestId, 2, "InvalidArguments", "textOffset exceeds the record text length.");
                }
                XFrameworkCliResponse response = CreateSuccessResponse(request.requestId, "Command record text discovered.");
                response.historyVersion = XCommand.Hub.HistoryVersion;
                response.recordId = record.Id;
                response.recordText = GetHistoryTextChunk(text, request.textOffset);
                response.textLength = text.Length;
                return response;
            }
            return CreateErrorResponse(request.requestId, 4, "RecordNotFound", "The command record is no longer retained by XCommand.Hub.");
        }

        private XFrameworkCliResponse CreateHistoryInputResponse(XFrameworkCliRequest request)
        {
            if (!string.Equals(request.historyVersion, XCommand.Hub.HistoryVersion, StringComparison.Ordinal))
            {
                return CreateErrorResponse(request.requestId, 4, "HistoryChanged", "Command history changed; refresh history before reading the input history.");
            }

            IReadOnlyList<string> commandHistory = XCommand.Hub.CommandHistory;
            if (request.historyIndex < 0 || request.historyIndex >= commandHistory.Count || request.textOffset < 0)
            {
                return CreateErrorResponse(request.requestId, 2, "InvalidArguments", "A retained historyIndex and a nonnegative textOffset are required.");
            }
            string text = commandHistory[request.historyIndex];
            if (request.textOffset > text.Length)
            {
                return CreateErrorResponse(request.requestId, 2, "InvalidArguments", "textOffset exceeds the input history text length.");
            }

            XFrameworkCliResponse response = CreateSuccessResponse(request.requestId, "Command input history text discovered.");
            response.historyVersion = XCommand.Hub.HistoryVersion;
            response.historyIndex = request.historyIndex;
            response.recordText = GetHistoryTextChunk(text, request.textOffset);
            response.textLength = text.Length;
            return response;
        }

        private string GetHistoryTextChunk(string text, int offset)
        {
            int length = Math.Min(MaxHistoryTextCharacters, text.Length - offset);
            int end = offset + length;
            if (length > 0 && end < text.Length && char.IsHighSurrogate(text[end - 1]) && char.IsLowSurrogate(text[end]))
            {
                length--;
            }
            return offset == 0 && length == text.Length ? text : text.Substring(offset, length);
        }

        private void ExecuteCommand(PendingRequest pendingRequest)
        {
            XFrameworkCliRequest request = pendingRequest.Request;
            if (string.IsNullOrWhiteSpace(request.commandLine))
            {
                CompleteRequest(pendingRequest, CreateErrorResponse(request.requestId, 2, "InvalidArguments", "commandLine cannot be empty."));
                return;
            }

            if (XCommand.Registry.TryGetCommand(request.commandLine, out XCommandDescriptor descriptor) && descriptor.RequireConfirmation && !request.confirm)
            {
                XFrameworkCliResponse confirmationResponse = CreateErrorResponse(request.requestId, 1, "ConfirmationRequired", $"Command {descriptor.Command} requires explicit confirmation.");
                confirmationResponse.command = CreateCommandInfo(descriptor);
                CompleteRequest(pendingRequest, confirmationResponse);
                return;
            }

            XCommandSource source = string.Equals(request.source, "Web", StringComparison.Ordinal) ? XCommandSource.Web : XCommandSource.Cli;
            XCommandExecutionResult result = XCommand.Hub.Execute(request.commandLine, source, out long recordId);
            XFrameworkCliResponse response = CreateExecutionResponse(request.requestId, result);
            response.recordId = recordId;
            IXFrameworkCliOperationProvider operationProvider = s_OperationProvider;
            if (!result.Succeeded || !TryGetOperation(operationProvider, result.Value, out XFrameworkCliOperationInfo operation))
            {
                CompleteRequest(pendingRequest, response);
                return;
            }

            response.operation = CreateOperationResponse(operation);
            if (!request.waitForOperation)
            {
                CompleteRequest(pendingRequest, response);
                return;
            }

            if (IsOperationCompleted(operation.State))
            {
                ApplyOperation(response, operation);
                CompleteRequest(pendingRequest, response);
                return;
            }

            double timeoutSeconds = request.timeoutSeconds > 0d ? request.timeoutSeconds : DefaultOperationTimeoutSeconds;
            s_PendingOperations.Add(new PendingOperationResponse(pendingRequest, response, operationProvider, operation.Id, DateTime.UtcNow.AddSeconds(timeoutSeconds), DateTime.MinValue));
        }

        private void WaitOperation(PendingRequest pendingRequest)
        {
            XFrameworkCliRequest request = pendingRequest.Request;
            if (request.operationId <= 0)
            {
                CompleteRequest(pendingRequest, CreateErrorResponse(request.requestId, 2, "InvalidArguments", "operationId must be greater than zero."));
                return;
            }

            IXFrameworkCliOperationProvider provider = s_OperationProvider;
            if (provider == null)
            {
                CompleteRequest(pendingRequest, CreateErrorResponse(request.requestId, 4, "ServerNotReady", "XFramework operation provider is not ready."));
                return;
            }

            double timeoutSeconds = request.timeoutSeconds > 0d ? request.timeoutSeconds : DefaultOperationTimeoutSeconds;
            DateTime now = DateTime.UtcNow;
            XFrameworkCliResponse response = CreateSuccessResponse(request.requestId, $"Waiting for operation {request.operationId}.");
            if (provider.TryGetOperation(request.operationId, out XFrameworkCliOperationInfo operation) && IsOperationCompleted(operation.State))
            {
                ApplyOperation(response, operation);
                CompleteRequest(pendingRequest, response);
                return;
            }

            s_PendingOperations.Add(new PendingOperationResponse(pendingRequest, response, provider, request.operationId, now.AddSeconds(timeoutSeconds), now.AddSeconds(OperationRestoreGraceSeconds)));
        }
        private void UpdatePendingOperations()
        {
            DateTime now = DateTime.UtcNow;
            for (int i = s_PendingOperations.Count - 1; i >= 0; i--)
            {
                PendingOperationResponse pending = s_PendingOperations[i];
                if (!pending.OperationProvider.TryGetOperation(pending.OperationId, out XFrameworkCliOperationInfo operation))
                {
                    if (now < pending.MissingDeadlineUtc && now < pending.DeadlineUtc)
                    {
                        continue;
                    }

                    if (now >= pending.MissingDeadlineUtc)
                    {
                        pending.Response.exitCode = 1;
                        pending.Response.status = "Failed";
                        pending.Response.message = $"Operation no longer exists: {pending.OperationId}.";
                    }
                    else
                    {
                        pending.Response.exitCode = 124;
                        pending.Response.status = "Timeout";
                        pending.Response.message = $"Timed out waiting for operation {pending.OperationId}. The operation was not cancelled.";
                    }
                    CompleteRequest(pending.Request, pending.Response);
                    s_PendingOperations.RemoveAt(i);
                    continue;
                }

                if (IsOperationCompleted(operation.State))
                {
                    ApplyOperation(pending.Response, operation);
                    CompleteRequest(pending.Request, pending.Response);
                    s_PendingOperations.RemoveAt(i);
                    continue;
                }

                if (now >= pending.DeadlineUtc)
                {
                    pending.Response.exitCode = 124;
                    pending.Response.status = "Timeout";
                    pending.Response.message = $"Timed out waiting for operation {operation.Id}. The operation was not cancelled.";
                    pending.Response.operation = CreateOperationResponse(operation);
                    CompleteRequest(pending.Request, pending.Response);
                    s_PendingOperations.RemoveAt(i);
                }
            }
        }

        private bool TryGetOperation(IXFrameworkCliOperationProvider provider, object value, out XFrameworkCliOperationInfo operation)
        {
            operation = null;
            if (provider == null || !provider.TryResolveOperation(value, out long operationId))
                return false;
            return provider.TryGetOperation(operationId, out operation);
        }

        private void ApplyOperation(XFrameworkCliResponse response, XFrameworkCliOperationInfo operation)
        {
            response.operation = CreateOperationResponse(operation);
            switch (operation.State)
            {
                case XFrameworkCliOperationState.Succeeded:
                    response.exitCode = 0;
                    response.status = "Succeeded";
                    response.message = "Operation succeeded.";
                    break;
                case XFrameworkCliOperationState.Failed:
                    response.exitCode = 1;
                    response.status = "Failed";
                    response.message = operation.Error;
                    break;
                case XFrameworkCliOperationState.Cancelled:
                    response.exitCode = 1;
                    response.status = "Cancelled";
                    response.message = operation.Error;
                    break;
            }
        }

        private bool IsOperationCompleted(XFrameworkCliOperationState state)
        {
            return state == XFrameworkCliOperationState.Succeeded || state == XFrameworkCliOperationState.Failed || state == XFrameworkCliOperationState.Cancelled;
        }

        private XFrameworkCliResponse CreateExecutionResponse(string requestId, XCommandExecutionResult result)
        {
            return new XFrameworkCliResponse {
                protocolVersion = ProtocolVersion,
                requestId = requestId,
                exitCode = result.Succeeded ? 0 : 1,
                status = result.Status.ToString(),
                message = result.Message,
                durationMilliseconds = result.DurationMilliseconds,
                value = NormalizeValue(result.Value),
                command = result.Command == null ? null : CreateCommandInfo(result.Command),
                exception = result.Exception == null ? null : CreateExceptionInfo(result.Exception),
                server = CreateServerInfo(),
            };
        }

        private object NormalizeValue(object value)
        {
            if (value == null || value is JToken)
                return value;
            if (value is string text)
            {
                string trimmed = text.Trim();
                if (!trimmed.StartsWith("{", StringComparison.Ordinal) && !trimmed.StartsWith("[", StringComparison.Ordinal))
                    return text;
                try
                {
                    return JToken.Parse(trimmed);
                }
                catch (JsonException)
                {
                    return text;
                }
            }
            if (value is UnityEngine.Object unityObject)
            {
                return new JObject {
                    ["type"] = unityObject.GetType().FullName,
                    ["name"] = unityObject == null ? string.Empty : unityObject.name,
                    ["instanceId"] = unityObject == null ? 0 : unityObject.GetInstanceID(),
                };
            }

            Type type = value.GetType();
            if (type.IsPrimitive || type.IsEnum || value is decimal || value is DateTime || value is Guid)
                return value;
            try
            {
                return JToken.FromObject(value, JsonSerializer.Create(s_JsonSettings));
            }
            catch (JsonException)
            {
                return value.ToString();
            }
        }

        private XFrameworkCliResponse CreateSuccessResponse(string requestId, string message)
        {
            return new XFrameworkCliResponse {
                protocolVersion = ProtocolVersion,
                requestId = requestId,
                exitCode = 0,
                status = "Succeeded",
                message = message,
                server = CreateServerInfo(),
            };
        }

        private XFrameworkCliResponse CreateErrorResponse(string requestId, int exitCode, string status, string message)
        {
            return new XFrameworkCliResponse {
                protocolVersion = ProtocolVersion,
                requestId = requestId,
                exitCode = exitCode,
                status = status,
                message = message,
            };
        }

        private XFrameworkCliResponse CreateExceptionResponse(string requestId, int exitCode, string status, Exception exception)
        {
            XFrameworkCliResponse response = CreateErrorResponse(requestId, exitCode, status, exception.Message);
            response.exception = CreateExceptionInfo(exception);
            return response;
        }

        private static string GetCommandModeDisplayName(XCommandMode mode)
        {
            switch (mode)
            {
                case XCommandMode.Editor:
                    return "编辑器";
                case XCommandMode.Runtime:
                    return "运行时";
                case XCommandMode.Both:
                    return "编辑器与运行时";
                default:
                    return mode.ToString();
            }
        }

        private XFrameworkCliCommandInfo CreateCommandInfo(XCommandDescriptor command)
        {
            bool available = XCommand.Registry.CanExecute(command);
            return new XFrameworkCliCommandInfo {
                command = command.Command,
                name = command.Name,
                category = command.Category,
                description = command.Description,
                usage = command.Usage,
                order = command.Order,
                mode = command.Mode.ToString(),
                displayType = command.DisplayType.ToString(),
                available = available,
                unavailableReason = available ? string.Empty : $"Command {command.Command} cannot execute while Unity is in {(Application.isPlaying ? "Runtime" : "Edit Mode")}.",
                hasArgument = command.HasArgument,
                requireConfirmation = command.RequireConfirmation,
                declaringType = command.DeclaringTypeName,
                method = command.MethodName,
                assembly = command.AssemblyName,
            };
        }

        private XFrameworkCliOperationResponse CreateOperationResponse(XFrameworkCliOperationInfo operation)
        {
            return new XFrameworkCliOperationResponse {
                id = operation.Id,
                name = operation.Name,
                state = operation.State.ToString(),
                createdTimeUtc = operation.CreatedTimeUtc.ToString("O", CultureInfo.InvariantCulture),
                startedTimeUtc = operation.StartedTimeUtc?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
                completedTimeUtc = operation.CompletedTimeUtc?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
                durationMilliseconds = operation.DurationMilliseconds,
                output = NormalizeValue(operation.Output),
                error = operation.Error,
            };
        }

        private XFrameworkCliExceptionInfo CreateExceptionInfo(Exception exception)
        {
            return new XFrameworkCliExceptionInfo {
                type = exception.GetType().FullName,
                message = exception.Message,
                stackTrace = exception.ToString(),
            };
        }

        private string CreateInstanceId()
        {
            if (!string.IsNullOrEmpty(instanceId))
            {
                return instanceId;
            }
#if UNITY_EDITOR
            const string key = "XFramework.Cli.InstanceId";
            instanceId = UnityEditor.SessionState.GetString(key, string.Empty);
            if (string.IsNullOrEmpty(instanceId))
            {
                instanceId = Guid.NewGuid().ToString("N");
                UnityEditor.SessionState.SetString(key, instanceId);
            }
#else
            instanceId = Guid.NewGuid().ToString("N");
#endif
            return instanceId;
        }

        private string CreateAnnouncement()
        {
            return new JObject {
                ["type"] = "XFrameworkDiscovery",
                ["discoveryVersion"] = 1,
                ["instanceId"] = instanceId,
                ["pid"] = Process.GetCurrentProcess().Id,
                ["port"] = s_Port,
            }.ToString(Formatting.None);
        }

        private XFrameworkCliServerInfo CreateServerInfo()
        {
            return new XFrameworkCliServerInfo {
                instanceId = instanceId,
                deviceId = SystemInfo.deviceUniqueIdentifier,
                deviceName = SystemInfo.deviceName,
                productName = Application.productName,
                platform = Application.platform.ToString(),
                appVersion = Application.version,
                pid = Process.GetCurrentProcess().Id,
                port = s_Port,
                processStartTimeUtc = string.Empty,
                processStartTimeUtcTicks = 0,
                processType = s_ProcessType.ToString(),
                projectPath = s_ProjectPath,
                dataPath = Application.dataPath,
                isPlaying = Application.isPlaying,
            };
        }

        private void CompleteRequest(PendingRequest pendingRequest, XFrameworkCliResponse response)
        {
            if (Interlocked.Exchange(ref pendingRequest.IsCompleted, 1) != 0)
                return;
            pendingRequest.Response = response;
            pendingRequest.Completed.Set();
        }

        private void WriteRegistration()
        {
            string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XFrameworkCLI", "servers");
            Directory.CreateDirectory(directory);
            s_RegistrationPath = Path.Combine(directory, $"{Process.GetCurrentProcess().Id}-{s_Port}.json");
            string json = JsonConvert.SerializeObject(CreateServerInfo(), Formatting.Indented, s_JsonSettings);
            File.WriteAllText(s_RegistrationPath, json, new UTF8Encoding(false));
        }

        private sealed class PendingRequest
        {
            public PendingRequest(XFrameworkCliRequest request)
            {
                Request = request;
            }

            public readonly XFrameworkCliRequest Request;
            public readonly ManualResetEventSlim Completed = new ManualResetEventSlim(false);
            public XFrameworkCliResponse Response;
            public int IsCompleted;
        }

        private sealed class PendingOperationResponse
        {
            public PendingOperationResponse(PendingRequest request, XFrameworkCliResponse response, IXFrameworkCliOperationProvider operationProvider, long operationId, DateTime deadlineUtc, DateTime missingDeadlineUtc)
            {
                Request = request;
                Response = response;
                OperationProvider = operationProvider;
                OperationId = operationId;
                DeadlineUtc = deadlineUtc;
                MissingDeadlineUtc = missingDeadlineUtc;
            }

            public readonly PendingRequest Request;
            public readonly XFrameworkCliResponse Response;
            public readonly IXFrameworkCliOperationProvider OperationProvider;
            public readonly long OperationId;
            public readonly DateTime DeadlineUtc;
            public readonly DateTime MissingDeadlineUtc;
        }

        private sealed class XFrameworkCliRequest
        {
            public int protocolVersion;
            public string requestId;
            public string instanceId;
            public string action;
            public string commandLine;
            public string source;
            public string historyVersion;
            public long afterRecordId;
            public int pageSize;
            public long recordId;
            public string recordField;
            public int textOffset;
            public int historyIndex;
            public long operationId;
            public bool waitForOperation;
            public double timeoutSeconds;
            public bool confirm;
            public bool availableOnly;
            public bool includeHidden;
        }

        private sealed class XFrameworkCliResponse
        {
            public int protocolVersion;
            public string requestId;
            public int exitCode;
            public string status;
            public string message;
            public double durationMilliseconds;
            public object value;
            public XFrameworkCliCommandInfo command;
            public XFrameworkCliExceptionInfo exception;
            public XFrameworkCliOperationResponse operation;
            public XFrameworkCliServerInfo server;
            public List<XFrameworkCliCommandInfo> commands;
            public List<XFrameworkCliModeInfo> modes;
            public List<XFrameworkCliDiagnosticInfo> diagnostics;
            public long recordId;
            public string historyVersion;
            public bool unchanged;
            public int recordLimit;
            public int recordCount;
            public int commandHistoryCount;
            public int historyIndex;
            public bool hasMore;
            public long nextRecordId;
            public string recordText;
            public int textLength;
            public List<XFrameworkCliRecordInfo> records;
            public List<string> commandHistory;
        }

        private sealed class XFrameworkCliRecordInfo
        {
            public long id;
            public string createdTimeUtc;
            public string completedTimeUtc;
            public string source;
            public string state;
            public string commandLine;
            public int commandLineLength;
            public string status;
            public double durationMilliseconds;
            public string message;
            public int messageLength;
            public string output;
            public int outputLength;
            public string exception;
            public int exceptionLength;
        }

        private sealed class XFrameworkCliServerInfo
        {
            public string instanceId;
            public string deviceId;
            public string deviceName;
            public string productName;
            public string platform;
            public string appVersion;
            public int pid;
            public int port;
            public string processStartTimeUtc;
            public long processStartTimeUtcTicks;
            public string processType;
            public string projectPath;
            public string dataPath;
            public bool isPlaying;
        }

        private sealed class XFrameworkCliCommandInfo
        {
            public string command;
            public string name;
            public string category;
            public string description;
            public string usage;
            public int order;
            public string mode;
            public string displayType;
            public bool available;
            public string unavailableReason;
            public bool hasArgument;
            public bool requireConfirmation;
            public string declaringType;
            public string method;
            public string assembly;
        }

        private sealed class XFrameworkCliModeInfo
        {
            public string mode;
            public string displayName;
            public int order;
        }

        private sealed class XFrameworkCliDiagnosticInfo
        {
            public string command;
            public string message;
            public string declaringType;
            public string method;
        }

        private sealed class XFrameworkCliOperationResponse
        {
            public long id;
            public string name;
            public string state;
            public string createdTimeUtc;
            public string startedTimeUtc;
            public string completedTimeUtc;
            public double durationMilliseconds;
            public object output;
            public string error;
        }

        private sealed class XFrameworkCliExceptionInfo
        {
            public string type;
            public string message;
            public string stackTrace;
        }
    }
}
