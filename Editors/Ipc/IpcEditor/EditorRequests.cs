using System.Reflection;
using Editors.KitbasherEditor;
using Editors.KitbasherEditor.Interactions;
using Editors.KitbasherEditor.UiCommands;
using Editors.KitbasherEditor.UvEditor;
using Editors.KitbasherEditor.Core.MenuSystem;
using Editors.KitbasherEditor.Core;
using Editors.KitbasherEditor.Core.MenuBarViews;
using Editors.Shared.Core.Common.BaseControl;
using GameWorld.Core.Commands.Object;
using GameWorld.Core.Components;
using GameWorld.Core.Components.Gizmo;
using GameWorld.Core.Components.Rendering;
using GameWorld.Core.Components.Selection;
using GameWorld.Core.SceneNodes;
using GameWorld.Core.WpfWindow;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Xna.Framework;
using Shared.Core.ErrorHandling;
using Shared.Core.Events;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.History;
using Shared.Core.PackFiles.Utility;
using Shared.Core.Editors;
using Shared.Core.Services;
using Shared.Core.Settings;
using Shared.Ui.BaseDialogs.PackFileTree.ContextMenu.Commands;

namespace Editors.Ipc
{
    // The pipe's way into an open editor: its tabs, its 3D scene, its camera and the Kitbash toolbar. Called on the UI
    // thread. Every change goes through the editor's own commands, so the editor's Undo takes it back.
    public partial class EditorRequests
    {
        public static readonly string[] Actions = ["editors", "scene", "select", "visible", "transform", "command", "camera", "keyframe",
            "undo", "redo", "save", "savepack", "close", "packs", "import", "export", "skeleton", "play", "vm"];

        readonly IEditorManager _editorManager;
        readonly IScopeRepository _scopes;
        readonly IUiCommandFactory _commands;
        readonly IPackFileService _packFileService;
        readonly EditorSaveService _editorSaveService;
        readonly IPackFileContainerLoader _packLoader;
        readonly FileExplorerHistory _history;
        readonly PackExportService _packExport;
        readonly IServiceScopeFactory _serviceScopes;
        readonly ApplicationSettingsService _settings;
        readonly LocalizationManager _localization;

        public EditorRequests(IEditorManager editorManager, IScopeRepository scopes, IUiCommandFactory commands, IPackFileService packFileService, EditorSaveService editorSaveService,
            IPackFileContainerLoader packLoader, FileExplorerHistory history, PackExportService packExport, IServiceScopeFactory serviceScopes, ApplicationSettingsService settings, LocalizationManager localization)
        {
            _serviceScopes = serviceScopes;
            _settings = settings;
            _localization = localization;
            _packLoader = packLoader;
            _history = history;
            _packExport = packExport;
            _editorSaveService = editorSaveService;
            _editorManager = editorManager;
            _scopes = scopes;
            _commands = commands;
            _packFileService = packFileService;
        }

        public static bool Handles(string action) => Actions.Contains(action, StringComparer.OrdinalIgnoreCase);

        public IpcResponse Handle(IpcRequest request)
        {
            var action = request.Action.Trim().ToLowerInvariant();
            try
            {
                return Run(action, request);
            }
            catch (Exception e)
            {
                e = (e as TargetInvocationException)?.InnerException ?? e;
                Logging.Create<EditorRequests>().Here().Error(e, $"IPC {action} failed");
                return IpcResponse.Failure($"{action} failed: {e.Message}");
            }
        }

        IpcResponse Run(string action, IpcRequest request)
        {
            var editors = _editorManager.GetAllEditors();
            if (action == "editors")
            {
                var current = _editorManager.GetCurrentEditor();
                return Data(editors.Select((e, i) => new EditorInfo(i, e.DisplayName, e.GetType().Name, e == current)).ToList());
            }

            if (action == "keyframe" && string.Equals(request.Name, "open", StringComparison.OrdinalIgnoreCase))
                return KeyframeOpen(request);
            if (action == "savepack")
                return SavePack();
            if (action == "packs")
                return Packs(request);
            if (action == "import")
                return Import(request);
            if (action == "export")
                return Export(request);
            if (action == "skeleton")
                return Skeleton(request);

            if (FindEditor(request, out var editor) is { } error)
                return error;
            if (action == "save")
                return string.IsNullOrWhiteSpace(request.Path) ? Save(editor) : SaveTo(editor, request);
            if (action == "close")
                return Close(editor, request.Discard == true);
            if (action == "vm")
                return ViewModel(editor, request);
            if (action == "play")
                return Play(editor, request);
            if (action is "undo" or "redo")
                return Undo(editor, action == "redo");

            // SceneManager is registered for every editor, so asking a text editor for one would build an empty scene.
            if (editor is not (KitbasherViewModel or EditorHostBase) && (action != "camera" || Has3DView(editor) == false))
                return NoScene(editor);

            // The lock would drop these without a word
            if (action is "select" or "visible" or "transform" && editor is KitbasherViewModel && Get<KitbashToolLock>(editor).IsLocked)
                return IpcResponse.Failure(ToolOwnsTheMesh);

            return action switch
            {
                "scene" => Data(Scene(editor, request.Lod, request.Contains)),
                "select" => Select(editor, request),
                "visible" => SetVisible(editor, request),
                "transform" => Transform(editor, request),
                "command" => Command(editor, request.Name),
                "camera" => Camera(editor, request),
                "keyframe" => Keyframe(editor, request),
                _ => IpcResponse.Failure("Unsupported action"),
            };
        }

        IpcResponse? FindEditor(IpcRequest request, out IEditor editor)
        {
            var editors = _editorManager.GetAllEditors();
            var index = request.Editor ?? (_editorManager.GetCurrentEditor() is { } selected ? editors.IndexOf(selected) : -1);
            var isOpen = index >= 0 && index < editors.Count;
            editor = isOpen ? editors[index] : null!;
            return isOpen ? null : IpcResponse.Failure(editors.Count == 0 ? "No editor is open" : $"No editor {index}; {editors.Count} are open, 0 to {editors.Count - 1}");
        }

        static bool Has3DView(IEditor editor) => editor.GetType().GetProperties().Any(x => x.PropertyType == typeof(IWpfGame));

        static IpcResponse NoScene(IEditor editor) => IpcResponse.Failure($"{editor.DisplayName} ({editor.GetType().Name}) has no 3D scene");

        T Get<T>(IEditor editor) where T : notnull => _scopes.GetRequiredService<T>(editor);

        List<SceneNodeInfo> Scene(IEditor editor, int? lod, string? contains)
        {
            var selected = (Get<SelectionManager>(editor).GetState() as ObjectSelectionState)?.CurrentSelection() ?? [];
            var nodes = new List<SceneNodeInfo>();
            Walk(Get<SceneManager>(editor).RootNode, "", 0);
            return nodes;

            void Walk(ISceneNode node, string parentPath, int depth)
            {
                if (lod != null && node is Rmv2LodNode other && other.LodValue != lod)
                    return;
                var path = parentPath.Length == 0 ? node.Name : $"{parentPath}/{node.Name}";
                var geometry = (node as ISelectable)?.Geometry;
                if (contains == null || path.Contains(contains, StringComparison.OrdinalIgnoreCase))
                    nodes.Add(new SceneNodeInfo(node.Id, path, depth, node.GetType().Name, node.IsVisible, node.IsEditable,
                        node is ISelectable s && selected.Contains(s), geometry?.VertexCount(), geometry?.GetIndexCount() / 3));
                foreach (var child in node.Children)
                    Walk(child, path, depth + 1);
            }
        }

        // A node by its id, its path from Root, or its name when only one node has it.
        (List<ISceneNode> Nodes, string? Error) Find(IEditor editor, List<string>? keys)
        {
            var all = new List<(ISceneNode Node, string Path)>();
            Collect(Get<SceneManager>(editor).RootNode, "");
            var found = new List<ISceneNode>();
            foreach (var key in keys ?? [])
            {
                var hits = all.Where(x => x.Node.Id == key).ToList();
                if (hits.Count == 0)
                    hits = all.Where(x => string.Equals(x.Path, key, StringComparison.OrdinalIgnoreCase)).ToList();
                if (hits.Count == 0)
                    hits = all.Where(x => string.Equals(x.Node.Name, key, StringComparison.OrdinalIgnoreCase)).ToList();
                if (hits.Count == 0)
                    return ([], $"No node \"{key}\". Use the id or path from the scene action.");
                if (hits.Count > 1)
                    return ([], $"\"{key}\" names {hits.Count} nodes; use an id: {string.Join(", ", hits.Select(x => $"{x.Node.Id} ({x.Path})"))}");
                found.Add(hits[0].Node);
            }
            return (found, null);

            void Collect(ISceneNode node, string parentPath)
            {
                var path = parentPath.Length == 0 ? node.Name : $"{parentPath}/{node.Name}";
                all.Add((node, path));
                foreach (var child in node.Children)
                    Collect(child, path);
            }
        }

        IpcResponse Select(IEditor editor, IpcRequest request)
        {
            var (nodes, error) = Find(editor, request.Nodes);
            if (error != null)
                return IpcResponse.Failure(error);
            var notSelectable = nodes.Where(x => x is not ISelectable).Select(x => x.Name).ToList();
            if (notSelectable.Count != 0)
                return IpcResponse.Failure($"Only meshes can be selected, not {string.Join(", ", notSelectable)}");
            var locked = nodes.Where(IsLocked).ToList();
            if (locked.Count != 0)
                return IpcResponse.Failure($"Locked, as in the viewport (a reference mesh or a locked part): {Describe(locked)}");

            // No nodes and no add clears the selection, as a click on empty space does.
            var items = nodes.Cast<ISelectable>().ToList();
            Get<IUiCommandFactory>(editor).CreateWithBuilder<ObjectSelectionCommand>()
                .Configure(x => x.Configure(items, request.Add == true, false)).BuildAndExecute();
            return Data(items.Select(x => x.Id).ToList());
        }

        IpcResponse SetVisible(IEditor editor, IpcRequest request)
        {
            if (request.Visible == null)
                return IpcResponse.Failure("visible needs \"visible\": true or false");
            var (nodes, error) = Find(editor, request.Nodes);
            if (error != null)
                return IpcResponse.Failure(error);
            if (nodes.Count == 0)
                return IpcResponse.Failure("visible needs \"nodes\"");
            Get<IUiCommandFactory>(editor).CreateWithBuilder<SetVisibilityCommand>()
                .Configure(x => x.Configure(nodes, request.Visible.Value)).BuildAndExecute();
            return Data(nodes.Select(x => x.Id).ToList());
        }

        // The viewport's own rule: a mesh marked not selectable (every reference mesh, and a part locked in the scene
        // tree), or one inside a locked group, cannot be clicked, so the pipe does not pick or move it either.
        static bool IsLocked(ISceneNode node)
        {
            if (node is ISelectable { IsSelectable: false })
                return true;
            for (var parent = node.Parent; parent != null; parent = parent.Parent)
            {
                if (parent is GroupNode { IsLockable: true, IsSelectable: false })
                    return true;
            }
            return false;
        }

        static string Describe(IEnumerable<ISceneNode> nodes) => string.Join(", ", nodes.Select(x => $"{x.Name} ({x.Id})"));

        // As the Kitbash transform box does it, one mode per undo step: scale, then rotate, then translate.
        IpcResponse Transform(IEditor editor, IpcRequest request)
        {
            if (request.Translate == null && request.Rotate == null && request.Scale == null)
                return IpcResponse.Failure("transform needs translate, rotate or scale, each [x, y, z]");
            foreach (var (name, v) in new[] { ("translate", request.Translate), ("rotate", request.Rotate), ("scale", request.Scale) })
            {
                if (v != null && v.Length != 3)
                    return IpcResponse.Failure($"{name} must be [x, y, z]");
            }
            if (request.Scale is { } s && s[0] * s[1] * s[2] == 0)
                return IpcResponse.Failure("A scale with a 0 in it cannot be undone");

            var pivot = request.Pivot?.ToLowerInvariant() switch
            {
                null or "object" => PivotType.ObjectCenter,
                "origin" => PivotType.WorldOrigin,
                _ => (PivotType?)null,
            };
            if (pivot == null)
                return IpcResponse.Failure("pivot is \"object\" (default) or \"origin\"");

            var selection = Get<SelectionManager>(editor);
            // A part selected before it was locked stays selected; moving it would still be moving a locked part.
            var lockedSelection = ((selection.GetState() as ObjectSelectionState)?.CurrentSelection() ?? []).Where(IsLocked).ToList();
            if (lockedSelection.Count != 0)
                return IpcResponse.Failure($"The selection holds a locked part, which the viewport would not move: {Describe(lockedSelection)}");
            var commandFactory = Get<IUiCommandFactory>(editor);
            var commands = Get<CommandManager>(editor);
            var logger = Get<IScopedLogger>(editor);
            var steps = 0;

            void Apply(Action<TransformGizmoWrapper> change)
            {
                var wrapper = TransformGizmoWrapper.CreateFromSelectionState(selection.GetState(), commandFactory, logger)
                    ?? throw new InvalidOperationException("Nothing is selected to transform; use select first");
                wrapper.Start(commands);
                change(wrapper);
                wrapper.Stop(commands);
                steps++;
            }

            if (request.Scale is { } scale)
                Apply(w => w.GizmoScaleEvent(new Vector3(scale[0] - 1, scale[1] - 1, scale[2] - 1), pivot.Value));    // the wrapper adds the 1 back
            if (request.Rotate is { } r)
                Apply(w => w.GizmoRotateEvent(Matrix.CreateRotationX(MathHelper.ToRadians(r[0])) * Matrix.CreateRotationY(MathHelper.ToRadians(r[1]))
                    * Matrix.CreateRotationZ(MathHelper.ToRadians(r[2])), pivot.Value));
            if (request.Translate is { } t)
                Apply(w => w.GizmoTranslateEvent(new Vector3(t[0], t[1], t[2]), pivot.Value));
            return Data(new { undoSteps = steps });
        }

        static readonly Type[] KitbashCommands = new[] { typeof(KitbasherPlugin).Assembly, typeof(OpenUvEditorCommand).Assembly }.SelectMany(x => x.GetTypes())
            .Where(t => t.IsClass && !t.IsAbstract && typeof(IKitbasherUiCommand).IsAssignableFrom(t))
            .OrderBy(t => t.Name).ToArray();

        const string ToolOwnsTheMesh = "The UV editor is open on a mesh and nothing else can be edited until it is closed";

        // A Kitbash toolbar or menu command by its class name, run as its button runs it. No name lists them.
        IpcResponse Command(IEditor editor, string? name)
        {
            if (editor is not KitbasherViewModel)
                return IpcResponse.Failure("command works in the Kitbash editor only");
            if (string.IsNullOrWhiteSpace(name))
                return Data(KitbashCommands.Select(x => x.Name).ToList());

            var type = KitbashCommands.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (type == null)
                return IpcResponse.Failure($"No Kitbash command \"{name}\"; send command with no name for the list");
            if (Get<KitbashToolLock>(editor).ActionOverride(type) == false)
                return IpcResponse.Failure(ToolOwnsTheMesh);
            if (type == typeof(UndoCommand) || type == typeof(RedoCommand))
                return Undo(editor, type == typeof(RedoCommand));

            var command = (IKitbasherUiCommand)typeof(IScopeRepository).GetMethod(nameof(IScopeRepository.GetRequiredService))!
                .MakeGenericMethod(type).Invoke(_scopes, [editor])!;
            command.Execute();
            return IpcResponse.Success();
        }

        IpcResponse Camera(IEditor editor, IpcRequest request)
        {
            if (request.LookAt is { Length: not 3 })
                return IpcResponse.Failure(LookAtIsNoPoint);

            var camera = Get<ArcBallCamera>(editor);
            Turn(camera, request.Yaw, request.Pitch, request.Zoom, request.LookAt);

            return Data(new
            {
                yaw = MathHelper.ToDegrees(camera.Yaw),
                pitch = MathHelper.ToDegrees(camera.Pitch),
                zoom = camera.Zoom,
                lookAt = new[] { camera.LookAt.X, camera.LookAt.Y, camera.LookAt.Z },
            });
        }

        const string LookAtIsNoPoint = "lookAt must be [x, y, z]";

        static void Turn(ArcBallCamera camera, float? yaw, float? pitch, float? zoom, float[]? lookAt)
        {
            camera.Yaw = yaw is { } y ? MathHelper.ToRadians(y) : camera.Yaw;
            camera.Pitch = pitch is { } p ? MathHelper.ToRadians(p) : camera.Pitch;
            camera.Zoom = zoom ?? camera.Zoom;
            camera.LookAt = lookAt is { } l ? new Vector3(l[0], l[1], l[2]) : camera.LookAt;
        }

        static IpcResponse Undo(IEditor editor, bool redo)
        {
            if (editor is not IUndoRedoEditor history)
                return IpcResponse.Failure($"{editor.DisplayName} ({editor.GetType().Name}) has no undo");
            if ((redo ? history.CanRedo : history.CanUndo) == false)
                return IpcResponse.Failure($"Nothing to {(redo ? "redo" : "undo")} in {editor.DisplayName}");

            var step = redo ? history.RedoDescription : history.UndoDescription;
            if (redo)
                history.Redo();
            else
                history.Undo();
            return Data(new { step, canUndo = history.CanUndo, canRedo = history.CanRedo });
        }

        // The tab's own Save, as Ctrl+S runs it: into the editable pack in memory; savepack puts that on disk. A save that
        // asks first, as Kitbash's dialog does the first time, answers pending and the dialog is the user's.
        IpcResponse Save(IEditor editor)
        {
            if (editor is not ISaveEditor)
                return IpcResponse.Failure($"{editor.DisplayName} ({editor.GetType().Name}) does not save");
            if (!_editorSaveService.HasActiveProjectOrPack)
                return IpcResponse.Failure("No project or pack is open to save into");
            return _editorSaveService.Save(editor) ? IpcResponse.Success() : IpcResponse.Failure($"{editor.DisplayName} did not save; its status bar or the log says why");
        }

        // The tab's own Save as, with the path given here in place of the save window.
        IpcResponse SaveTo(IEditor editor, IpcRequest request)
        {
            if (_packFileService.GetActiveContainer() is not { } pack)
                return IpcResponse.Failure(NoActivePack);
            if (editor is KitbasherViewModel)
                return IpcResponse.Failure("Kitbash saves through a window of its own; send save with no path");
            if (_editorSaveService.CanSaveAs(editor) == false)
                return IpcResponse.Failure($"{editor.DisplayName} ({editor.GetType().Name}) has no Save as, or nothing to save");

            var asked = PathNormalization.NormalizeFileName(request.Path).TrimStart('\\');
            string? target = null, taken = null;
            var saver = Get<IFileSaveService>(editor);
            saver.PickPath = extension =>
            {
                target = PathNormalization.WithExtension(asked, extension);
                taken = request.Replace != true && _packFileService.FindFile(target, pack) != null ? target : null;
                return taken == null ? target : null;
            };
            try
            {
                if (_editorSaveService.SaveAs(editor))
                    return Data(new { path = target });
            }
            finally
            {
                saver.PickPath = null;
            }
            return IpcResponse.Failure(taken != null ? $"{pack.Name} already has {taken}; pass \"replace\": true to replace it"
                : $"{editor.DisplayName} did not save; its status bar or the log says why");
        }

        const string NoActivePack = "No pack is active; use packs to create, open or activate one";

        // File > Save Pack: the editable pack to its file. A pack never saved asks where, and a failed save shows its error, both
        // in a dialog, so either answers pending.
        IpcResponse SavePack()
        {
            var pack = _packFileService.GetActiveContainer();
            if (pack == null)
                return IpcResponse.Failure(NoActivePack);
            _commands.Create<SavePackFileContainerCommand>().ExecuteForEditablePack();
            return Data(new { pack = pack.Name, path = pack.SystemFilePath });
        }

        // A tab with unsaved changes would ask "Are you sure?" in a box the pipe cannot answer, so it stays open unless
        // discard says to drop them.
        IpcResponse Close(IEditor editor, bool discard)
        {
            if (editor is ISaveEditor { HasUnsavedChanges: true } && !discard)
                return IpcResponse.Failure($"{editor.DisplayName} has unsaved changes; save it, or close with \"discard\": true");
            _editorManager.CloseEditorWithoutAsking(editor);
            return _editorManager.GetAllEditors().Contains(editor) ? IpcResponse.Failure($"{editor.DisplayName} did not close") : IpcResponse.Success();
        }

        static IpcResponse Data(object data) => new() { Ok = true, Data = data };

        public record EditorInfo(int Index, string Title, string Type, bool Current);
        public record SceneNodeInfo(string Id, string Path, int Depth, string Type, bool Visible, bool Editable, bool Selected, int? Vertices, int? Faces);
    }
}
