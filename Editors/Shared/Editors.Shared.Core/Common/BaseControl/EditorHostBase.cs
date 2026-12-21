using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Editors.Shared.Core.Common.AnimationPlayer;
using Editors.Shared.Core.Common.ReferenceModel;
using GameWorld.Core.Components.Navigation;
using GameWorld.Core.Components.Rendering;
using Editors.Shared.Core.Common.RenderSettingsDialog;
using GameWorld.Core.WpfWindow;
using Shared.Core.Misc;
using Shared.Core.Editors;
using Shared.Ui.Common.MenuSystem;
using System.Windows.Input;

namespace Editors.Shared.Core.Common.BaseControl
{
    public abstract partial class EditorHostBase : ObservableObject, IEditor, IEditorViewModelTypeProvider
    {
        private readonly FocusSelectableObjectService _focusSelectableObjectService;
        private readonly IEditorHostParameters _inputParams;
        protected readonly SceneObjectViewModelBuilder _sceneObjectViewModelBuilder;
        protected readonly SceneObjectEditor _sceneObjectEditor;

        protected FocusSelectableObjectService FocusService => _focusSelectableObjectService;
        protected SceneObjectEditor SceneObjectEditor => _sceneObjectEditor;

        public abstract Type EditorViewModelType { get; }

        /// <summary>The editor type its dock layout is kept under.</summary>
        public abstract EditorId LayoutKey { get; }

        /// <summary>Panes of the editor's own, tabbed where the single editor panel is; none keeps that panel.</summary>
        public virtual IReadOnlyList<EditorPane> EditorPanes => [];

        /// <summary>Raised from the base <see cref="Close"/>, while the editor's view still exists. An editor that overrides Close
        /// tears its own parts down before calling the base, so a handler can rely only on what outlives them, such as the view's
        /// dock layout.</summary>
        public event EventHandler? Closing;

        [ObservableProperty] string _displayName = "Not set";
        [ObservableProperty] IWpfGame? _gameWorld;
        [ObservableProperty] ObservableCollection<SceneObjectViewModel> _sceneObjects = new();
        [ObservableProperty] AnimationPlayerViewModel _player;
        public EditorHostBase(IEditorHostParameters inputParams)
        {
            GameWorld = inputParams.GameWorld;
            Player = inputParams.AnimationPlayerViewModel;

            _focusSelectableObjectService = inputParams.FocusSelectableObjectService;
            _inputParams = inputParams;
            _sceneObjectViewModelBuilder = inputParams.SceneObjectViewModelBuilder;
            _sceneObjectEditor = inputParams.SceneObjectEditor;

            if (this is IUndoRedoEditor editor)
            {
                UndoCommand = new RelayCommand(editor.Undo, () => editor.CanUndo);
                RedoCommand = new RelayCommand(editor.Redo, () => editor.CanRedo);
            }

            inputParams.ComponentInserter.Execute();
        }

        /// <summary>Space, Left and Right by default; the Hotkeys tab in Settings changes them.</summary>
        public const string PlayPauseHotkey = "AnimationEditors.PlayPause";
        public const string PreviousFrameHotkey = "AnimationEditors.PreviousFrame";
        public const string NextFrameHotkey = "AnimationEditors.NextFrame";

        /// <summary>Plays, pauses or steps the animation when the key is one of its hotkeys. False leaves the key to whatever has
        /// focus. A held key steps on but does not toggle play again, and a list, tree or slider with focus keeps the step keys.</summary>
        public bool OnKeyPressed(Key key, ModifierKeys modifiers, bool isRepeat = false, bool focusUsesKeys = false)
        {
            bool Is(string id) => _inputParams.Hotkeys.Get(id)?.Matches(key, modifiers) == true;
            if (Is(PlayPauseHotkey))
            {
                if (isRepeat)
                    return false;
                Player.ToggleAnimationPausePlay();
                return true;
            }
            if (focusUsesKeys)
                return false;
            if (Is(PreviousFrameHotkey))
                Player.SetAnimationPrivFrame();
            else if (Is(NextFrameHotkey))
                Player.SetAnimationNextFrame();
            else
                return false;
            return true;
        }

        // Ctrl+Z, and Ctrl+Y or Ctrl+Shift+Z, anywhere in the editor (the 3D view included); null unless it is an IUndoRedoEditor
        public ICommand? UndoCommand { get; }
        public ICommand? RedoCommand { get; }

        [RelayCommand] void ResetCamera() => _focusSelectableObjectService.ResetCamera();
        [RelayCommand] void FocusCamera() => _focusSelectableObjectService.FocusSelection();

        /// <summary>Where a screenshot goes, and whether that folder opens after.</summary>
        public string ScreenshotFolder { get; set; } = Path.Combine(DirectoryHelper.ApplicationDirectory, "PhotoStudio", "Screenshots");
        public bool OpenScreenshotFolder { get; set; } = true;

        /// <summary>A screenshot's name, before its number.</summary>
        protected virtual string ScreenshotName => DisplayName;

        /// <summary>The Kitbash editor's render settings: the light's intensity, colour and turn, which lights the models and lit
        /// smoke, the environment's turn, and the grid.</summary>
        [RelayCommand]
        void OpenRenderSettings() => new RenderSettingsWindow(_inputParams.RenderEngine, _inputParams.SceneParameters, _inputParams.Grid) { Owner = Application.Current.MainWindow }.ShowDialog();

        /// <summary>The next frame at twice the view's size, as PhotoStudio takes one.</summary>
        [RelayCommand]
        void TakeScreenshot() => _inputParams.RenderEngine.SaveNextFrame(new SaveRenderImageSettings(ScreenshotName, OpenScreenshotFolder, false, 2, ScreenshotFolder));

        public virtual void Close()
        {
            Closing?.Invoke(this, EventArgs.Empty);
            GameWorld = null;
        }

        /// <summary>The parts a model dropped on the 3D view can go into: those whose panel is shown.</summary>
        public IReadOnlyList<SceneObjectViewModel> ModelDropTargets => SceneObjects.Where(x => x.IsControlVisible && x.IsEnabled).ToList();

        public SceneObjectViewModel? GetSceneObjectFromId(string id)
        {
            var view = SceneObjects.FirstOrDefault(x => x.Data.Id == id);
            return view;
        }
    }
}
