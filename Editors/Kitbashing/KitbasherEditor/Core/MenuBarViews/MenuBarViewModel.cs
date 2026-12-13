using System.Collections.ObjectModel;
using System.Windows.Input;
using Editors.KitbasherEditor.ChildEditors.MeshFitter;
using Editors.KitbasherEditor.ChildEditors.PhotoStudio;
using Editors.KitbasherEditor.ChildEditors.PinTool.UiCommands;
using Editors.KitbasherEditor.ChildEditors.ReplaceTexturePaths;
using Editors.KitbasherEditor.ChildEditors.ReRiggingTool;
using Editors.KitbasherEditor.ChildEditors.SaveDialog;
using Editors.KitbasherEditor.ChildEditors.SnapTool;
using Editors.KitbasherEditor.ChildEditors.VertexDebugger;
using Editors.KitbasherEditor.Core.MenuBarViews.Helpers;
using Editors.KitbasherEditor.Services;
using Editors.KitbasherEditor.UiCommands;
using Editors.KitbasherEditor.Interactions;
using GameWorld.Core.Components.Selection;
using GameWorld.Core.Services;
using Shared.Core.Events;
using Shared.Core.Services;
using Shared.EmbeddedResources;
using Editors.KitbasherEditor.Core.MenuSystem;

namespace Editors.KitbasherEditor.Core.MenuBarViews
{
    public class MenuBarViewModel : IKeyboardHandler
    {
        public ObservableCollection<ToolbarItem> MenuItems { get; set; } = new ObservableCollection<ToolbarItem>();
        public ObservableCollection<MenuBarButton> CustomButtons { get; set; } = new ObservableCollection<MenuBarButton>();
        public ObservableCollection<MenuBarButton> SidebarButtons { get; set; } = new ObservableCollection<MenuBarButton>();
        public TransformToolViewModel TransformTool { get; set; }
        internal KitbashInteractionHost? InteractionHost { get; set; }

        private readonly IUiCommandFactory _uiCommandFactory;
        private readonly global::Shared.Core.Events.CommandManager _commandExecutor;
        private readonly MenuItemVisibilityRuleEngine _menuItemVisibilityRuleEngine;
        private readonly ActionHotkeyHandler _hotKeyHandler = new ActionHotkeyHandler();
        private readonly LocalizationManager _localizationManager;
        private readonly HotkeyService _hotkeys;
        private readonly Dictionary<Type, MenuAction> _uiCommands = new();

        public MenuBarViewModel(global::Shared.Core.Events.CommandManager commandExecutor, IEventHub eventHub, MenuItemVisibilityRuleEngine menuItemVisibilityRuleEngine, TransformToolViewModel transformToolViewModel, IUiCommandFactory uiCommandFactory, LocalizationManager localizationManager, BonePicker bonePicker, HotkeyService hotkeys)
        {
            _hotkeys = hotkeys;
            _commandExecutor = commandExecutor;
            _menuItemVisibilityRuleEngine = menuItemVisibilityRuleEngine;
            _uiCommandFactory = uiCommandFactory;
            _localizationManager = localizationManager;
            TransformTool = transformToolViewModel;

            RegisterActions();
            RegisterHotkeys();
            CustomButtons = CreateButtons();
            SidebarButtons = CreateVerticalButtons();
            // The other grouped buttons only ever turn on. This one shows whether pick mode is on, so a second click turns it off.
            var pickBone = SidebarButtons.OfType<MenuBarGroupButton>().Single(x => x.Action == GetMenuAction<PickBoneModeCommand>());
            bonePicker.ActiveChanged += on => pickBone.IsChecked.Value = on;
            MenuItems = CreateToolbarMenu();

            eventHub.Register<CommandStackChangedEvent>(this, OnUndoStackChanged);
            eventHub.Register<CommandStackUndoEvent>(this, _ => UpdateUndoRedo());
            eventHub.Register<SelectionChangedEvent>(this, OnSelectionChanged);
            eventHub.Register<HotkeysChangedEvent>(this, _ => ApplyHotkeys());
        }

        void RegisterActions()
        {
            RegisterUiCommand<OpenModelCommand>();
            RegisterUiCommand<SaveCommand>();
            RegisterUiCommand<SaveAsCommand>();
            RegisterUiCommand<QuickExportPosedMeshCommand>();

            RegisterUiCommand<BrowseForReferenceCommand>();
            RegisterUiCommand<ImportGeneralReferenceCommand>();
            RegisterUiCommand<ImportKarlHammerReferenceCommand>();
            RegisterUiCommand<ConstructBoxUiCommand>();
            RegisterUiCommand<ConstructPlaneUiCommand>();
            RegisterUiCommand<ConstructSphereUiCommand>();
            
            RegisterUiCommand<DeleteLodsCommand>();    
            RegisterUiCommand<UndoCommand>();
            RegisterUiCommand<RedoCommand>();
            RegisterUiCommand<SortMeshesCommand>();

            RegisterUiCommand<GroupItemsCommand>();
            RegisterUiCommand<ScaleGizmoUpCommand>();
            RegisterUiCommand<ScaleGizmoDownCommand>();
            RegisterUiCommand<SelectGizmoModeCommand>();
            RegisterUiCommand<MoveGizmoModeCommand>();
            RegisterUiCommand<RotateGizmoModeCommand>();
            RegisterUiCommand<ScaleGizmoModeCommand>();

            RegisterUiCommand<ObjectSelectionModeCommand>();
            RegisterUiCommand<FaceSelectionModeCommand>();
            RegisterUiCommand<VertexSelectionModeCommand>();
            RegisterUiCommand<PickBoneModeCommand>();

            RegisterUiCommand<ToggleViewSelectedCommand>();
            RegisterUiCommand<ResetCameraCommand>();
            RegisterUiCommand<FocusCameraCommand>();
            RegisterUiCommand<OpenRenderSettingsWindowCommand>();

            RegisterUiCommand<DivideSubMeshCommand>();
            RegisterUiCommand<MergeObjectsCommand>();
            RegisterUiCommand<DuplicateObjectCommand>();
            RegisterUiCommand<DeleteObjectCommand>();
            RegisterUiCommand<CreateStaticMeshCommand>();

            RegisterUiCommand<ReduceMeshCommand>();
            RegisterUiCommand<MirrorMeshCommand>();
            RegisterUiCommand<MirrorMeshKeepBonesCommand>();
            RegisterUiCommand<RecalculateNormalsCommand>();
            RegisterUiCommand<FlipFacesCommand>();
            RegisterUiCommand<BakePivotCommand>();
            RegisterUiCommand<CheckModelCommand>();
            RegisterUiCommand<OpenBmiToolCommand>();
            RegisterUiCommand<OpenMeshFitterToolCommand>();
            RegisterUiCommand<OpenReriggingToolCommand>();
            RegisterUiCommand<OpenPinToolCommand>();
            RegisterUiCommand<OpenSnapToolCommand>();
            RegisterUiCommand<AssignMaterialFromOtherMeshUiCommand>();
            RegisterUiCommand<OpenReplaceTexturePathsCommand>();

            RegisterUiCommand<ExpandFaceSelectionCommand>();
            RegisterUiCommand<ConvertFaceToVertexCommand>();
            RegisterUiCommand<OpenVertexDebuggerCommand>();
            RegisterUiCommand<OpenPhotoStudioCommand>();
        }

        ObservableCollection<ToolbarItem> CreateToolbarMenu()
        {
            var builder = new ToolbarBuilder(_uiCommands);

            var fileToolbar = builder.CreateRootToolBar(_localizationManager.Get("KitbashTool.Menu.File"));
            builder.CreateToolBarItem<OpenModelCommand>(fileToolbar, _localizationManager.Get("KitbashTool.Menu.Open"));
            builder.CreateToolBarSeparator(fileToolbar);
            builder.CreateToolBarItem<SaveCommand>(fileToolbar, _localizationManager.Get("KitbashTool.Menu.Save"));
            builder.CreateToolBarItem<SaveAsCommand>(fileToolbar, _localizationManager.Get("KitbashTool.Menu.SaveAs"));
            builder.CreateToolBarItem<QuickExportPosedMeshCommand>(fileToolbar, _localizationManager.Get("KitbashTool.Menu.AdvancedExport"));
            builder.CreateToolBarSeparator(fileToolbar);
            builder.CreateToolBarItem<BrowseForReferenceCommand>(fileToolbar, _localizationManager.Get("KitbashTool.Menu.ImportReference"));

            var debugToolbar = builder.CreateRootToolBar(_localizationManager.Get("KitbashTool.Menu.Debug"));
            builder.CreateToolBarItem<ImportGeneralReferenceCommand>(debugToolbar, _localizationManager.Get("KitbashTool.Menu.ImportGeneral"));
            builder.CreateToolBarItem<ImportKarlHammerReferenceCommand>(debugToolbar, _localizationManager.Get("KitbashTool.Menu.ImportHammer"));

            var geometryToolbar = new ToolbarItem() { Name = _localizationManager.Get("KitbashTool.Debug.Geometry.Menu") };
            debugToolbar.Children.Add(geometryToolbar);
            builder.CreateToolBarItem<ConstructBoxUiCommand>(geometryToolbar, _localizationManager.Get("KitbashTool.Debug.Geometry.CreateBox.Menu"));
            builder.CreateToolBarItem<ConstructPlaneUiCommand>(geometryToolbar, _localizationManager.Get("KitbashTool.Debug.Geometry.CreatePlane.Menu"));
            builder.CreateToolBarItem<ConstructSphereUiCommand>(geometryToolbar, _localizationManager.Get("KitbashTool.Debug.Geometry.CreateSphere.Menu"));

            builder.CreateToolBarItem<DeleteLodsCommand>(debugToolbar, _localizationManager.Get("KitbashTool.Menu.DeleteLods"));

            var toolsToolbar = builder.CreateRootToolBar(_localizationManager.Get("KitbashTool.Menu.Tools"));
            builder.CreateToolBarItem<GroupItemsCommand>(toolsToolbar, _localizationManager.Get("KitbashTool.Menu.GroupSelection"));
            builder.CreateToolBarItem<ReduceMeshCommand>(toolsToolbar, _localizationManager.Get("KitbashTool.Menu.ReduceMesh"));
            builder.CreateToolBarItem<SortMeshesCommand>(toolsToolbar, _localizationManager.Get("KitbashTool.Menu.SortModels"));
            builder.CreateToolBarItem<OpenReplaceTexturePathsCommand>(toolsToolbar, _localizationManager.Get("KitbashTool.ReplaceTexturePaths.Menu"));
            builder.CreateToolBarItem<OpenSnapToolCommand>(toolsToolbar, "Snap to bone or vertex...");
            builder.CreateToolBarSeparator(toolsToolbar);
            builder.CreateToolBarItem<MirrorMeshCommand>(toolsToolbar, "Mirror left to right");
            builder.CreateToolBarItem<MirrorMeshKeepBonesCommand>(toolsToolbar, "Mirror left to right, keep bones");
            builder.CreateToolBarItem<RecalculateNormalsCommand>(toolsToolbar, "Recalculate normals");
            builder.CreateToolBarItem<FlipFacesCommand>(toolsToolbar, "Flip faces");
            builder.CreateToolBarItem<BakePivotCommand>(toolsToolbar, "Bake pivot into mesh");
            builder.CreateToolBarSeparator(toolsToolbar);
            builder.CreateToolBarItem<CheckModelCommand>(toolsToolbar, "Check model");

            var renderingToolbar = builder.CreateRootToolBar(_localizationManager.Get("KitbashTool.Menu.Rendering"));
            builder.CreateToolBarItem<FocusCameraCommand>(renderingToolbar, _localizationManager.Get("KitbashTool.Menu.FocusCamera"));
            builder.CreateToolBarItem<ResetCameraCommand>(renderingToolbar, _localizationManager.Get("KitbashTool.Menu.ResetCamera"));
            builder.CreateToolBarItem<OpenRenderSettingsWindowCommand>(renderingToolbar, _localizationManager.Get("KitbashTool.Menu.OpenRenderSettings"));

            return builder.Build();
        }

        ObservableCollection<MenuBarButton> CreateButtons()
        {
            var builder = new ButtonBuilder(_uiCommands);

            // General
            builder.CreateButton<SaveCommand>(IconLibrary.SaveFileIcon);
            builder.CreateButton<BrowseForReferenceCommand>(IconLibrary.OpenReferenceMeshIcon);
            builder.CreateButton<UndoCommand>(IconLibrary.UndoIcon);
            builder.CreateButton<RedoCommand>(IconLibrary.RedoIcon);
            builder.CreateButtonSeparator();

            // Object buttons
            builder.CreateButton<DivideSubMeshCommand>(IconLibrary.DivideIntoSubMeshIcon, ButtonVisibilityRule.ObjectMode);
            builder.CreateButton<MergeObjectsCommand>(IconLibrary.MergeMeshIcon, ButtonVisibilityRule.ObjectMode);
            builder.CreateButton<DuplicateObjectCommand>(IconLibrary.DuplicateIcon, ButtonVisibilityRule.ObjectMode);
            builder.CreateButton<DeleteObjectCommand>(IconLibrary.DeleteIcon, ButtonVisibilityRule.ObjectMode);
            builder.CreateButton<CreateStaticMeshCommand>(IconLibrary.FreezeAnimationIcon, ButtonVisibilityRule.ObjectMode);
            builder.CreateButtonSeparator();
            builder.CreateButton<ReduceMeshCommand>(IconLibrary.ReduceMeshIcon, ButtonVisibilityRule.ObjectMode);
            builder.CreateButton<OpenBmiToolCommand>(IconLibrary.BmiToolIcon, ButtonVisibilityRule.ObjectMode);
            builder.CreateButton<OpenMeshFitterToolCommand>(IconLibrary.SkeletonReshaperIcon, ButtonVisibilityRule.ObjectMode);
            builder.CreateButton<OpenReriggingToolCommand>(IconLibrary.ReRiggingIcon, ButtonVisibilityRule.ObjectMode);
            builder.CreateButton<OpenPinToolCommand>(IconLibrary.PinIcon, ButtonVisibilityRule.ObjectMode);
            builder.CreateButton<AssignMaterialFromOtherMeshUiCommand>(IconLibrary.AssignTextureFromOtherIcon, ButtonVisibilityRule.ObjectMode);
            builder.CreateButton<MirrorMeshCommand>(IconLibrary.MirrorIcon, ButtonVisibilityRule.ObjectMode);
            builder.CreateButton<RecalculateNormalsCommand>(IconLibrary.RecalculateNormalsIcon, ButtonVisibilityRule.ObjectMode);
            builder.CreateButton<FlipFacesCommand>(IconLibrary.FlipFacesIcon, ButtonVisibilityRule.ObjectMode);
            builder.CreateButton<BakePivotCommand>(IconLibrary.BakePivotIcon, ButtonVisibilityRule.ObjectMode);
            builder.CreateButton<OpenReplaceTexturePathsCommand>(IconLibrary.ReplaceTexturePathsIcon, ButtonVisibilityRule.Always);
            builder.CreateButton<OpenSnapToolCommand>(IconLibrary.SnapIcon, ButtonVisibilityRule.Always);
            builder.CreateButton<CheckModelCommand>(IconLibrary.CheckModelIcon, ButtonVisibilityRule.Always);
            builder.CreateButton<OpenPhotoStudioCommand>(IconLibrary.CameraTool, ButtonVisibilityRule.Always);

            // Face buttons
            builder.CreateButton<ConvertFaceToVertexCommand>(IconLibrary.FaceToVertexIcon, ButtonVisibilityRule.FaceMode);
            builder.CreateButton<ExpandFaceSelectionCommand>(IconLibrary.GrowSelectionIcon, ButtonVisibilityRule.FaceMode);
            builder.CreateButton<DivideSubMeshCommand>(IconLibrary.DivideIntoSubMeshIcon, ButtonVisibilityRule.FaceMode);
            builder.CreateButton<DuplicateObjectCommand>(IconLibrary.DuplicateIcon, ButtonVisibilityRule.FaceMode);
            builder.CreateButton<DeleteObjectCommand>(IconLibrary.DeleteIcon, ButtonVisibilityRule.FaceMode);

            // Vertex buttons
            builder.CreateButton<OpenVertexDebuggerCommand>(IconLibrary.VertexDebuggerIcon, ButtonVisibilityRule.VertexMode);
            
            return builder.Build();
        }


        ObservableCollection<MenuBarButton> CreateVerticalButtons()
        {
            var builder = new ButtonBuilder(_uiCommands);

            // Gizmo buttons
            builder.CreateGroupedButton<SelectGizmoModeCommand>("Gizmo", true, IconLibrary.Gizmo_CursorIcon);
            builder.CreateGroupedButton<MoveGizmoModeCommand>("Gizmo", false, IconLibrary.Gizmo_MoveIcon);
            builder.CreateGroupedButton<RotateGizmoModeCommand>("Gizmo", false, IconLibrary.Gizmo_RotateIcon);
            builder.CreateGroupedButton<ScaleGizmoModeCommand>("Gizmo", false, IconLibrary.Gizmo_ScaleIcon);
            builder.CreateButtonSeparator();

            // Selection buttons
            builder.CreateGroupedButton<ObjectSelectionModeCommand>("SelectionMode", true, IconLibrary.Selection_Object_Icon);
            builder.CreateGroupedButton<FaceSelectionModeCommand>("SelectionMode", false, IconLibrary.Selection_Face_Icon);
            builder.CreateGroupedButton<VertexSelectionModeCommand>("SelectionMode", false, IconLibrary.Selection_Vertex_Icon);
            builder.CreateGroupedButton<PickBoneModeCommand>("PickBone", false, IconLibrary.PickBoneIcon);
            builder.CreateButton<ToggleViewSelectedCommand>(IconLibrary.ViewSelectedIcon);
 
            return builder.Build();
        }

        void RegisterUiCommand<T>() where T : IKitbasherUiCommand
        {
            if (_uiCommands.ContainsKey(typeof(T)))
                throw new Exception($"Ui Action of type {typeof(T)} already added");
            _uiCommands[typeof(T)] = new KitbasherMenuItem<T>(_uiCommandFactory);
        }

        /// <summary>A Kitbash command's hotkey in the settings file and the settings window.</summary>
        public static string HotkeyId(Type command) => "Kitbash." + command.Name;

        void RegisterHotkeys()
        {
            foreach (var item in _uiCommands.Values)
                _hotKeyHandler.Register(item);
            ApplyHotkeys();
        }

        // Each command's hotkey as the settings window has it, again whenever that window saves.
        void ApplyHotkeys()
        {
            foreach (var (command, action) in _uiCommands)
            {
                action.Hotkey = _hotkeys.Get(HotkeyId(command));
                action.UpdateToolTip();
            }
        }

        // With Alt held the key comes as Key.System, the real one in systemKey.
        public bool OnKeyReleased(Key key, Key systemKey, ModifierKeys modifierKeys)
        {
            return _hotKeyHandler.TriggerCommand(key == Key.System ? systemKey : key, modifierKeys);
        }

        public void OnKeyDown(Key key, Key systemKey, ModifierKeys modifiers)
        {

        }

        void OnUndoStackChanged(CommandStackChangedEvent notification)
        {
            GetMenuAction<UndoCommand>().ToolTip = notification.HintText;
            UpdateUndoRedo();
        }

        void UpdateUndoRedo()
        {
            GetMenuAction<UndoCommand>().IsActionEnabled.Value = _commandExecutor.CanUndo();
            GetMenuAction<RedoCommand>().IsActionEnabled.Value = _commandExecutor.CanRedo;
        }

        void OnSelectionChanged(SelectionChangedEvent notification)
        {
            var state = notification.NewState;

            if (state.Mode == GeometrySelectionMode.Object)
                GetMenuAction<ObjectSelectionModeCommand>().TriggerAction();
            else if (state.Mode == GeometrySelectionMode.Face)
                GetMenuAction<FaceSelectionModeCommand>().TriggerAction();
            else if (state.Mode == GeometrySelectionMode.Vertex)
                GetMenuAction<VertexSelectionModeCommand>().TriggerAction();
            else if (state.Mode == GeometrySelectionMode.Edge)
            {
                foreach (var button in SidebarButtons.OfType<MenuBarGroupButton>().Where(button => button.GroupName == "SelectionMode"))
                    button.IsChecked.Value = false;
            }
            else
                throw new NotImplementedException("Unknown state");

            // Validate if tool button is visible
            foreach (var button in CustomButtons)
                _menuItemVisibilityRuleEngine.Validate(button);

            foreach (var button in SidebarButtons)
                _menuItemVisibilityRuleEngine.Validate(button);

            // Validate if menu action is enabled
            foreach (var action in _uiCommands.Values)
                _menuItemVisibilityRuleEngine.Validate(action);
        }

        MenuAction GetMenuAction<T>() where T : ITransientKitbasherUiCommand
        {
            return _uiCommands.First(x => x.Key == typeof(T)).Value;
        }
    }
}
