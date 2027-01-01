using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Shared.Ui.Common;

namespace Editors.Ipc
{
    public class AssetEditorIpcServer : IDisposable
    {
        public const string BackgroundPipeName = "TheAssetEditor.Ipc.Background";
        /// <summary>An instance started with --background serves BackgroundPipeName, so it never takes the pipe from the user's own.</summary>
        public static string PipeName
        {
            get => _pipeName ?? (BackgroundMode.Enabled == false ? "TheAssetEditor.Ipc" : BackgroundMode.Instance is { } instance ? $"{BackgroundPipeName}.{instance}" : BackgroundPipeName);
            set => _pipeName = value;
        }
        static string? _pipeName;
        public static string OwnershipMutexName => $@"Local\{PipeName}.Owner";

        // The pipe serves one client at a time, so a client that never finishes its request, or sends an
        // endless one, would otherwise hold it (and the memory for the request) forever.
        internal const int MaxRequestChars = 1024 * 1024;
        internal static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(5);
        internal static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(5);

        private static readonly JsonSerializerOptions SerializerOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        internal static readonly JsonSerializerOptions RequestOptions = new(SerializerOptions) { Converters = { new TextFromAnyValue() } };

        // A slot's index and the values of "values" are text here, and a caller may write them as the numbers and booleans they are
        sealed class TextFromAnyValue : JsonConverter<string>
        {
            public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
            {
                JsonTokenType.Number => Encoding.UTF8.GetString(reader.ValueSpan),
                JsonTokenType.True => "true",
                JsonTokenType.False => "false",
                _ => reader.GetString(),
            };

            public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
        }

        private readonly ILogger _logger = Logging.Create<AssetEditorIpcServer>();
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly object _syncLock = new();

        private CancellationTokenSource? _cancellationTokenSource;
        private Thread? _serverThread;
        private NamedPipeServerStream? _activePipe;
        private bool _disposed;

        public AssetEditorIpcServer(IServiceScopeFactory scopeFactory)
        {
            _scopeFactory = scopeFactory;
        }

        public void Start()
        {
            lock (_syncLock)
            {
                if (_disposed)
                    throw new ObjectDisposedException(nameof(AssetEditorIpcServer));

                if (_serverThread != null)
                    return;

                var cancellationTokenSource = new CancellationTokenSource();
                var serverThread = new Thread(() => RunOwnershipLoop(cancellationTokenSource.Token))
                {
                    IsBackground = true,
                    Name = "AssetEditor IPC ownership"
                };

                _cancellationTokenSource = cancellationTokenSource;
                _serverThread = serverThread;

                try
                {
                    serverThread.Start();
                }
                catch
                {
                    _cancellationTokenSource = null;
                    _serverThread = null;
                    cancellationTokenSource.Dispose();
                    throw;
                }
            }
        }

        private void RunOwnershipLoop(CancellationToken cancellationToken)
        {
            try
            {
                using var ownershipMutex = new Mutex(false, OwnershipMutexName);
                _logger.Here().Information($"Waiting for IPC ownership on {OwnershipMutexName}");

                var ownsMutex = false;
                try
                {
                    int waitResult;
                    try
                    {
                        waitResult = WaitHandle.WaitAny([ownershipMutex, cancellationToken.WaitHandle]);
                    }
                    catch (AbandonedMutexException ex) when (ex.MutexIndex == 0)
                    {
                        // The previous owner exited without releasing the mutex. Windows
                        // grants ownership to this thread, so it is safe to start the pipe.
                        waitResult = 0;
                        _logger.Here().Warning("Taking over IPC ownership from an exited Asset Editor instance");
                    }

                    if (waitResult != 0)
                        return;

                    ownsMutex = true;
                    _logger.Here().Information("Acquired IPC ownership");

                    // A Windows mutex must be released by the thread that acquired it.
                    // Keep this thread alive while the async server loop runs elsewhere.
                    RunServerLoopAsync(cancellationToken).GetAwaiter().GetResult();
                }
                finally
                {
                    if (ownsMutex)
                    {
                        ownershipMutex.ReleaseMutex();
                        _logger.Here().Information("Released IPC ownership");
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                _logger.Here().Error(ex, "IPC ownership coordinator stopped unexpectedly");
            }
        }

        private async Task RunServerLoopAsync(CancellationToken cancellationToken)
        {
            _logger.Here().Information($"Starting IPC named pipe server on {PipeName}");

            while (cancellationToken.IsCancellationRequested == false)
            {
                NamedPipeServerStream? pipe = null;
                var retryAfterFailure = false;
                try
                {
                    pipe = new NamedPipeServerStream(
                        PipeName,
                        PipeDirection.InOut,
                        1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    SetActivePipe(pipe);

                    await pipe.WaitForConnectionAsync(cancellationToken);

                    var response = await ProcessRequestAsync(pipe, cancellationToken);
                    await WriteResponseAsync(pipe, response, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.Here().Error(ex, "Unhandled exception in IPC server loop");
                    retryAfterFailure = true;
                }
                finally
                {
                    if (pipe != null)
                        ClearActivePipe(pipe);

                    pipe?.Dispose();
                }

                if (retryAfterFailure)
                {
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }
                }
            }

            _logger.Here().Information("IPC named pipe server stopped");
        }

        private async Task<IpcResponse> ProcessRequestAsync(NamedPipeServerStream pipe, CancellationToken cancellationToken)
        {
            string? line;
            using (var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                readTimeout.CancelAfter(ReadTimeout);
                using var reader = new StreamReader(pipe, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
                try
                {
                    line = await ReadBoundedLineAsync(reader, MaxRequestChars, readTimeout.Token);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested == false)
                {
                    return IpcResponse.Failure("Timed out waiting for the request");
                }
                catch (InvalidDataException)
                {
                    return IpcResponse.Failure($"Request is longer than {MaxRequestChars} characters");
                }
            }

            if (string.IsNullOrWhiteSpace(line))
                return IpcResponse.Failure("Empty request");

            IpcRequest? request;
            try
            {
                request = JsonSerializer.Deserialize<IpcRequest>(line, RequestOptions);
            }
            catch (JsonException e)
            {
                return IpcResponse.Failure($"Invalid JSON: {e.Message}");
            }

            if (request == null)
                return IpcResponse.Failure("Invalid JSON");

            return await HandleAsync(request, cancellationToken);
        }

        internal async Task<IpcResponse> HandleAsync(IpcRequest request, CancellationToken cancellationToken)
        {
            var scope = _scopeFactory.CreateScope();
            Task? stillRunning = null;
            try
            {
                var response = await scope.ServiceProvider.GetRequiredService<IIpcRequestHandler>().HandleAsync(request, cancellationToken);
                if (response.Pending == true)
                    stillRunning = scope.ServiceProvider.GetRequiredService<PendingReplies>().Find(response.PendingId)?.Work;
                return response;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return IpcResponse.Failure("Canceled");
            }
            catch (Exception ex)
            {
                _logger.Here().Error(ex, "IPC request handling failed");
                return IpcResponse.Failure($"{request.Action} failed: {ex.Message}");
            }
            finally
            {
                // The work behind a pending reply goes on using the scope's services
                if (stillRunning == null)
                    scope.Dispose();
                else
                    _ = stillRunning.ContinueWith(_ => scope.Dispose(), TaskScheduler.Default);
            }
        }

        private static async Task WriteResponseAsync(NamedPipeServerStream pipe, IpcResponse response, CancellationToken cancellationToken)
        {
            using var writeTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            writeTimeout.CancelAfter(WriteTimeout);

            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), bufferSize: 1024, leaveOpen: true);
            var json = JsonSerializer.Serialize(response, SerializerOptions);
            await writer.WriteLineAsync(json.AsMemory(), writeTimeout.Token);
            await writer.FlushAsync(writeTimeout.Token);
        }

        /// <summary>One request line, ended by \n (a \r before it is dropped). Null at the end of the stream
        /// with nothing read. Throws InvalidDataException once the line passes maxChars.</summary>
        internal static async Task<string?> ReadBoundedLineAsync(TextReader reader, int maxChars, CancellationToken cancellationToken)
        {
            var buffer = new char[1024];
            var line = new StringBuilder();
            var pendingCarriageReturn = false;

            void Append(char character)
            {
                line.Append(character);
                if (line.Length > maxChars)
                    throw new InvalidDataException($"IPC request is longer than {maxChars} characters");
            }

            while (true)
            {
                var charsRead = await reader.ReadAsync(buffer.AsMemory(), cancellationToken);
                if (charsRead == 0)
                {
                    if (pendingCarriageReturn)
                        Append('\r');
                    return line.Length == 0 ? null : line.ToString();
                }

                for (var i = 0; i < charsRead; i++)
                {
                    var character = buffer[i];
                    if (character == '\n')
                        return line.ToString();

                    if (pendingCarriageReturn)
                    {
                        Append('\r');
                        pendingCarriageReturn = false;
                    }

                    if (character == '\r')
                        pendingCarriageReturn = true;
                    else
                        Append(character);
                }
            }
        }

        private void SetActivePipe(NamedPipeServerStream pipe)
        {
            lock (_syncLock)
            {
                _activePipe = pipe;
            }
        }

        private void ClearActivePipe(NamedPipeServerStream pipe)
        {
            lock (_syncLock)
            {
                if (ReferenceEquals(_activePipe, pipe))
                    _activePipe = null;
            }
        }

        public void Dispose()
        {
            CancellationTokenSource? cancellationTokenSource;
            Thread? serverThread;
            NamedPipeServerStream? activePipe;

            lock (_syncLock)
            {
                if (_disposed)
                    return;

                _disposed = true;
                cancellationTokenSource = _cancellationTokenSource;
                serverThread = _serverThread;
                activePipe = _activePipe;

                _cancellationTokenSource = null;
                _serverThread = null;
                _activePipe = null;
            }

            try
            {
                cancellationTokenSource?.Cancel();
            }
            catch
            {
            }

            try
            {
                activePipe?.Dispose();
            }
            catch
            {
            }

            var serverStopped = true;
            if (serverThread != null)
            {
                try
                {
                    serverStopped = serverThread.Join(TimeSpan.FromSeconds(2));
                }
                catch
                {
                    serverStopped = false;
                }
            }

            if (serverStopped)
                cancellationTokenSource?.Dispose();
        }
    }
}
