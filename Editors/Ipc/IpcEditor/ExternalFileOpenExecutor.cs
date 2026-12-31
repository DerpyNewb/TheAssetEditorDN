using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Shared.Core.Commands;
using Shared.Core.Editors;
using Shared.Ui.Common;
using Shared.Core.Events;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;

namespace Editors.Ipc
{
    public class ExternalFileOpenExecutor : IExternalFileOpenExecutor
    {
        private readonly IUiCommandFactory _uiCommandFactory;
        private readonly IEditorManager _editorManager;
        private readonly IEditorDatabase _editorDatabase;
        private readonly IPackFileService _packFileService;

        public ExternalFileOpenExecutor(IUiCommandFactory uiCommandFactory, IEditorManager editorManager, IEditorDatabase editorDatabase, IPackFileService packFileService)
        {
            _uiCommandFactory = uiCommandFactory;
            _editorManager = editorManager;
            _editorDatabase = editorDatabase;
            _packFileService = packFileService;
        }

        public async Task<string?> OpenAsync(PackFile file, bool bringToFront, bool openInExistingKitbashTab, EditorId? openWith, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var app = Application.Current;
            if (app?.Dispatcher == null || app.Dispatcher.CheckAccess())
                return OpenOnUiThread(file, bringToFront, openInExistingKitbashTab, openWith);

            var error = await app.Dispatcher.InvokeAsync(() => OpenOnUiThread(file, bringToFront, openInExistingKitbashTab, openWith));
            // The new tab reaches the window some frames after this returns, so a picture taken on the reply would show the tab before it
            if (error == null)
                await Task.WhenAny(app.Dispatcher.InvokeAsync(() => FramesDrawn(3), DispatcherPriority.ContextIdle).Task.Unwrap(), Task.Delay(TimeSpan.FromSeconds(5), cancellationToken));
            return error;
        }

        static Task FramesDrawn(int count)
        {
            var drawn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var last = TimeSpan.MinValue;
            CompositionTarget.Rendering += OnRendering;
            return drawn.Task;

            void OnRendering(object? sender, EventArgs e)
            {
                var time = ((RenderingEventArgs)e).RenderingTime;
                if (time == last)
                    return;
                last = time;
                if (--count > 0)
                    return;
                CompositionTarget.Rendering -= OnRendering;
                drawn.SetResult();
            }
        }

        private string? OpenOnUiThread(PackFile file, bool bringToFront, bool openInExistingKitbashTab, EditorId? openWith)
        {
            // An editor that cannot open the file is refused here: with one candidate, the editor database ignores the
            // editor asked for and opens the file in that one.
            if (openWith != null)
            {
                var candidates = _editorDatabase.EditorsFor(_packFileService.GetFullPath(file));
                if (candidates.Contains(openWith.Value) == false)
                    return $"{openWith} cannot open {file.Name}; " + (candidates.Count == 0 ? "no editor can" : $"these can: {string.Join(", ", candidates)}");
            }

            // The flag keeps its Kitbash name for the callers that send it. Kitbash is the editor that accepts
            // imported files.
            var intoImportEditor = openWith == null || openWith == FindImportEditor(file);
            if (openInExistingKitbashTab && intoImportEditor && TryImportIntoOpenEditor(file))
            {
                if (bringToFront)
                    BringMainWindowToFront();
                return null;
            }

            var command = _uiCommandFactory.Create<OpenEditorCommand>();
            var importEditor = openWith == null && ShouldOpenInImportEditor(file) ? FindImportEditor(file) : null;
            if (openWith == null && importEditor == null && BackgroundMode.Enabled)
            {
                var candidates = _editorDatabase.EditorsFor(_packFileService.GetFullPath(file));
                if (candidates.Count > 1)
                    return $"{file.Name} opens in more than one editor; name one with openWith: {string.Join(", ", candidates)}";
            }

            if (openWith != null)
                command.Execute(file, openWith);
            else if (importEditor != null)
                command.Execute(file, importEditor.Value);
            else
                command.Execute(file);

            if (bringToFront)
                BringMainWindowToFront();
            return null;
        }

        private void BringMainWindowToFront()
        {
            var app = Application.Current;
            var window = app?.MainWindow ?? app?.Windows.OfType<Window>().FirstOrDefault();
            if (window == null)
                return;

            if (window.WindowState == WindowState.Minimized)
                window.WindowState = WindowState.Normal;

            window.Activate();
            _ = window.Focus();

            if (window.Topmost == false)
            {
                window.Topmost = true;
                window.Topmost = false;
            }

            window.Activate();
        }

        internal bool TryImportIntoOpenEditor(PackFile file)
        {
            var target = _editorManager.GetAllEditors()
                .OfType<IAcceptsImportedFile>()
                .LastOrDefault(x => x.CanImport(file));
            if (target == null)
                return false;

            target.Import(file);
            _editorManager.SetEditorAsCurrent(target);
            return true;
        }

        /// <summary>The editor that accepts imported files of this type, so a mesh sent here opens in Kitbash
        /// without asking which editor to use. Null if no loaded editor does.</summary>
        public EditorId? FindImportEditor(PackFile file)
        {
            var editor = _editorDatabase.GetEditorInfos().FirstOrDefault(info =>
                typeof(IAcceptsImportedFile).IsAssignableFrom(info.ViewModel)
                && info.Extensions.Any(x => string.Equals(x.Extension, file.Extension, StringComparison.InvariantCultureIgnoreCase)));
            return editor?.Id;
        }

        /// <summary>Files that open in the editor that imports them, instead of asking which editor to use.</summary>
        public static bool ShouldOpenInImportEditor(PackFile file)
        {
            return string.Equals(file.Extension, ".wsmodel", StringComparison.InvariantCultureIgnoreCase)
                || string.Equals(file.Extension, ".variantmeshdefinition", StringComparison.InvariantCultureIgnoreCase);
        }
    }
}
