using Shared.Core.Editors;

namespace Editors.Ipc
{
    public class IpcRequestHandler : IIpcRequestHandler
    {
        private readonly ILogger _logger = Logging.Create<IpcRequestHandler>();
        private readonly IExternalPackLoader _packLoader;
        private readonly IExternalPackFileLookup _packFileLookup;
        private readonly IExternalFileOpenExecutor _fileOpenExecutor;
        private readonly IIpcUserNotifier _userNotifier;
        private readonly EditorRequests? _editorRequests;
        private readonly IUiDispatcher? _uiDispatcher;
        private readonly IEditorDatabase? _editorDatabase;

        static readonly TimeSpan EditorReplyTimeout = TimeSpan.FromSeconds(5);
        internal TimeSpan FileReplyTimeout { get; init; } = TimeSpan.FromSeconds(30);

        public IpcRequestHandler(IExternalPackLoader packLoader, IExternalPackFileLookup packFileLookup, IExternalFileOpenExecutor fileOpenExecutor, IIpcUserNotifier userNotifier,
            EditorRequests? editorRequests = null, IUiDispatcher? uiDispatcher = null, IEditorDatabase? editorDatabase = null)
        {
            _packLoader = packLoader;
            _packFileLookup = packFileLookup;
            _fileOpenExecutor = fileOpenExecutor;
            _userNotifier = userNotifier;
            _editorRequests = editorRequests;
            _uiDispatcher = uiDispatcher;
            _editorDatabase = editorDatabase;
        }

        public async Task<IpcResponse> HandleAsync(IpcRequest request, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);

            var action = request.Action?.Trim();
            if (string.IsNullOrWhiteSpace(action))
                return IpcResponse.Failure("Unsupported action");

            // ping: is an AssetEditor listening. load: a pack from disk, with no file opened. find: the paths open takes.
            if (Is(action, "ping"))
                return IpcResponse.Success();
            if (EditorRequests.Handles(action) && _editorRequests != null && _uiDispatcher != null)
            {
                // A command can open a modal dialog and hold the UI thread until it closes. Answer before then, so the
                // caller can see the dialog; the dialog's own loop keeps serving the pipe's next requests.
                return await ReplyWithin(EditorReplyTimeout, action, _uiDispatcher.InvokeAsync(() => _editorRequests.Handle(request), cancellationToken), cancellationToken);
            }
            if (Is(action, "render") && _editorRequests != null && _uiDispatcher != null)
                return await ReplyWithin(FileReplyTimeout, action, _uiDispatcher.InvokeAsync(() => _editorRequests.RenderAsync(request), cancellationToken).Unwrap(), cancellationToken);
            if (Is(action, "open") == false && Is(action, "load") == false && Is(action, "find") == false)
                return IpcResponse.Failure("Unsupported action");

            return await ReplyWithin(FileReplyTimeout, action, HandleFileAsync(request, action, cancellationToken), cancellationToken);
        }

        async Task<IpcResponse> ReplyWithin(TimeSpan time, string action, Task<IpcResponse> work, CancellationToken cancellationToken)
        {
            if (await Task.WhenAny(work, Task.Delay(time, cancellationToken)) == work)
                return await work;
            _ = LogWhenDone(action, work);
            return new IpcResponse { Ok = true, Pending = true };
        }

        async Task LogWhenDone(string action, Task<IpcResponse> work)
        {
            try
            {
                var reply = await work;
                if (reply.Ok == false)
                    _logger.Here().Warning($"IPC {action} failed after its pending reply: {reply.Error}");
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                _logger.Here().Error(e, $"IPC {action} failed after its pending reply");
            }
        }

        async Task<IpcResponse> HandleFileAsync(IpcRequest request, string action, CancellationToken cancellationToken)
        {
            var packPathOnDisk = GetPackPathOnDisk(request);
            if (string.IsNullOrWhiteSpace(packPathOnDisk) == false)
            {
                var loadResult = await _packLoader.EnsureLoadedAsync(packPathOnDisk, cancellationToken);
                if (loadResult.Success == false)
                    return IpcResponse.Failure(loadResult.Error ?? "Pack file load failed");
            }

            if (Is(action, "load"))
                return string.IsNullOrWhiteSpace(packPathOnDisk) ? IpcResponse.Failure("packPathOnDisk is empty") : IpcResponse.Success();
            if (Is(action, "find"))
                return Find(request);

            var normalizedPath = PackPathResolver.ResolvePackPath(request.Path);
            if (string.IsNullOrWhiteSpace(normalizedPath))
                return IpcResponse.Failure("Path is empty");

            EditorId? openWith = null;
            if (string.IsNullOrWhiteSpace(request.OpenWith) == false)
            {
                var editors = _editorDatabase?.GetEditorInfos().Select(x => x.Id).ToList() ?? [];
                openWith = ParseEditor(request.OpenWith, editors);
                if (openWith == null)
                    return IpcResponse.Failure($"No editor \"{request.OpenWith}\"; one of {string.Join(", ", editors)}");
            }

            var packFile = _packFileLookup.FindByPath(normalizedPath);
            if (packFile == null)
            {
                _logger.Here().Information($"External open failed. File not found: {normalizedPath}");
                // Not awaited: the notice is a modal box, and the reply, and every other client of the one pipe, waited until it closed.
                _ = _userNotifier.ShowExternalOpenFailedAsync(normalizedPath, cancellationToken);
                return IpcResponse.Failure("File not found", normalizedPath);
            }

            var bringToFront = request.BringToFront != false;
            var openInExistingKitbashTab = request.OpenInExistingKitbashTab == true;
            var error = await _fileOpenExecutor.OpenAsync(packFile, bringToFront, openInExistingKitbashTab, openWith, cancellationToken);

            return error == null ? IpcResponse.Success() : IpcResponse.Failure(error, normalizedPath);
        }

        // "SuperView", "superview_editor" and "SuperView_Editor" all name the editor registered as SuperView_Editor.
        public static EditorId? ParseEditor(string name, IEnumerable<EditorId> editors)
        {
            name = name.Trim();
            foreach (var editor in editors)
            {
                var full = editor.Value;
                var shortName = full.EndsWith("_Editor", StringComparison.Ordinal) ? full[..^"_Editor".Length] : full;
                if (string.Equals(name, full, StringComparison.OrdinalIgnoreCase) || string.Equals(name, shortName, StringComparison.OrdinalIgnoreCase))
                    return editor;
            }
            return null;
        }

        private IpcResponse Find(IpcRequest request)
        {
            var text = request.Path?.Trim().Replace('/', '\\');
            if (string.IsNullOrWhiteSpace(text))
                return IpcResponse.Failure("Path is empty");

            var limit = request.Limit is > 0 ? request.Limit.Value : DefaultFindLimit;
            var files = _packFileLookup.Search(text, limit + 1);
            return new IpcResponse { Ok = true, Files = files.Take(limit).ToList(), Truncated = files.Count > limit };
        }

        public const int DefaultFindLimit = 200;

        static bool Is(string action, string name) => string.Equals(action, name, StringComparison.OrdinalIgnoreCase);

        private static string GetPackPathOnDisk(IpcRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.PackPathOnDisk) == false)
                return request.PackPathOnDisk;

            return string.Empty;
        }
    }
}
