using Editors.KitbasherEditor.ChildEditors.MeshFitter;
using Editors.KitbasherEditor.ChildEditors.PhotoStudio;
using Editors.KitbasherEditor.ChildEditors.PinTool;
using Editors.KitbasherEditor.ChildEditors.PinTool.Commands;
using Editors.KitbasherEditor.ChildEditors.ReplaceTexturePaths;
using Editors.KitbasherEditor.ChildEditors.SaveDialog;
using Editors.KitbasherEditor.ChildEditors.ReRiggingTool;
using Editors.KitbasherEditor.ChildEditors.SnapTool;
using Editors.KitbasherEditor.ChildEditors.VertexDebugger;
using Editors.KitbasherEditor.Commands;
using Editors.KitbasherEditor.Core;
using Editors.KitbasherEditor.Core.MenuBarViews;
using Editors.KitbasherEditor.EventHandlers;
using Editors.KitbasherEditor.Services;
using Editors.KitbasherEditor.UiCommands;
using Editors.KitbasherEditor.ViewModels;
using Editors.KitbasherEditor.ViewModels.PinTool;
using Editors.KitbasherEditor.ViewModels.SaveDialog;
using Editors.KitbasherEditor.ViewModels.SceneExplorer;
using Editors.KitbasherEditor.ViewModels.SceneExplorer.Nodes;
using Editors.KitbasherEditor.ViewModels.SceneExplorer.Nodes.MeshSubViews;
using Editors.KitbasherEditor.ViewModels.SceneExplorer.Nodes.Rmv2;
using Editors.KitbasherEditor.ViewModels.SceneNodeEditor;
using KitbasherEditor.ViewModels.BmiEditor;
using KitbasherEditor.ViewModels.MenuBarViews;
using KitbasherEditor.Views.EditorViews;
using KitbasherEditor.ViewModels.SaveDialog;
using KitbasherEditor.ViewModels.SceneExplorerNodeViews;
using KitbasherEditor.Views;
using Microsoft.Extensions.DependencyInjection;
using GameWorld.Core.Rendering.Geometry;
using Shared.Core.DependencyInjection;
using System.Runtime.CompilerServices;
using Shared.Core.DevConfig;
using Shared.Core.Plugins;
using Shared.Core.ToolCreation;
using Shared.Ui.Common.MenuSystem;

[assembly: AssetEditorPlugin(typeof(Editors.KitbasherEditor.KitbasherPlugin))]

namespace Editors.KitbasherEditor
{
    public class KitbasherPlugin : AssetEditorPlugin
    {
        public static readonly EditorId KitbashEditor = new("Kitbash_Editor");

        public override PluginInfo Info => new("kitbash", "Kitbash Tool");

        public override void ConfigureServices(IServiceCollection serviceCollection)
        {
            // Node views
            serviceCollection.AddTransient<MainEditableNodeViewModel>();
            serviceCollection.AddTransient<MeshEditorViewModel>();
            serviceCollection.AddTransient<SkeletonSceneNodeViewModel>();
            serviceCollection.AddTransient<GroupNodeViewModel>();

            // Creators
            serviceCollection.AddScoped<KitbashSceneCreator>();
            // One per Kitbash tab, on its undo stack: the material and skeleton panels' slider edits.
            serviceCollection.AddScoped<global::Shared.Ui.Common.ValueUndo>();

            // View models 
            serviceCollection.AddScoped<KitbasherView>();
            serviceCollection.AddScoped<KitbasherViewModel>();
            serviceCollection.AddScoped<IEditorInterface, KitbasherViewModel>();
            serviceCollection.AddScoped<SceneExplorerViewModel>();
            serviceCollection.AddTransient<SceneExplorerContextMenuHandler>();
            serviceCollection.AddScoped<AnimationControllerViewModel>();

            // View models - scene node editors
            serviceCollection.AddTransient<SceneNodeEditorViewModel>();
            serviceCollection.AddTransient<MeshViewModel>();
            serviceCollection.AddTransient<AnimationViewModel>();
            serviceCollection.AddTransient<WeightedMaterialViewModel>();
            serviceCollection.AddTransient<WsMaterialViewModel>();

            // Commands
            serviceCollection.AddTransient<AssignMaterialFromOtherMeshCommand>();
            serviceCollection.AddTransient<SetPivotPointCommand>();
            serviceCollection.AddTransient<ConstructPrimitiveCommand>();
            serviceCollection.AddTransient<PrimitiveConstructor>();
            
            // Mesh fitter
            RegisterWindow<MeshFitterWindow>(serviceCollection);
            serviceCollection.AddTransient<MeshFitterViewModel>();

            // Re-Rigging
            serviceCollection.AddTransient<ReRiggingViewModel>();
            RegisterWindow<ReRiggingWindow>(serviceCollection);
            
            // Vertex debugger
            serviceCollection.AddScoped<VertexDebuggerViewModel>();
            RegisterWindow<VertexDebuggerWindow>(serviceCollection);

            // Snap tool
            serviceCollection.AddScoped<SnapToolViewModel>();
            RegisterWindow<SnapToolWindow>(serviceCollection);

            // BMI tool
            serviceCollection.AddTransient<BmiViewModel>();
            RegisterWindow<BmiWindow>(serviceCollection);

            // Pin tool
            serviceCollection.AddTransient<PinToolViewModel>();
            RegisterWindow<PinToolWindow>(serviceCollection);
            serviceCollection.AddTransient<PinMeshToVertexCommand>();
            serviceCollection.AddTransient<SkinWrapRiggingCommand>();
            serviceCollection.AddTransient<BindMeshToBoneCommand>();
            serviceCollection.AddTransient<CompoundCommand>();

            // Replace in texture paths
            serviceCollection.AddTransient<ReplaceTexturePathsViewModel>();
            RegisterWindow<ReplaceTexturePathsWindow>(serviceCollection);

            // PhotoStudio
            serviceCollection.AddScoped<PhotoStudioViewModel>();
            RegisterWindow<PhotoStudioWindow>(serviceCollection);

            // Save dialog
            serviceCollection.AddTransient<SaveDialogViewModel>();
            RegisterWindow<SaveDialogWindow>(serviceCollection);
            serviceCollection.AddTransient<SaveCheckViewModel>();
            RegisterWindow<SaveCheckWindow>(serviceCollection);

            // Menubar 
            serviceCollection.AddScoped<TransformToolViewModel>();
            serviceCollection.AddScoped<MenuBarViewModel>();
            serviceCollection.AddScoped<MenuItemVisibilityRuleEngine>();

            // Misc
      
            serviceCollection.AddScoped<KitbashViewDropHandler>();
            serviceCollection.AddScoped<KitbasherRootScene>();
            serviceCollection.AddScoped<BonePicker>();

            // Event handlers
            serviceCollection.AddScoped<SkeletonChangedHandler>();

            // Commands
            RegisterAllAsOriginalType<ITransientKitbasherUiCommand>(serviceCollection, ServiceLifetime.Transient);
            RegisterAllAsOriginalType<IScopedKitbasherUiCommand>(serviceCollection, ServiceLifetime.Scoped);
            foreach (var command in typeof(IKitbasherUiCommand).Assembly.GetTypes().Where(x => typeof(IKitbasherUiCommand).IsAssignableFrom(x) && x.IsAbstract == false && x.ContainsGenericParameters == false))
            {
                if (((IKitbasherUiCommand)RuntimeHelpers.GetUninitializedObject(command)).HotKey is { } hotkey)
                    serviceCollection.AddSingleton(new HotkeyDefinition(MenuBarViewModel.HotkeyId(command), "Hotkeys.Group.Kitbash", "Hotkeys." + MenuBarViewModel.HotkeyId(command), hotkey));
            }
            serviceCollection.AddTransient<CopyTexturesToPackCommand>();
            serviceCollection.AddTransient<ImportReferenceMeshCommand>();

            RegisterAllAsInterface<IDeveloperConfiguration>(serviceCollection, ServiceLifetime.Transient);

            // Commands
            serviceCollection.AddTransient<RemapBoneIndexesCommand>();
        }

        public override void Register(IPluginRegistrar registrar)
        {
            registrar
                .AddEditor<KitbasherViewModel, KitbasherView>(KitbashEditor, "Kitbash Tool")
                .AddToToolsMenu(ToolsMenuSection.Top)
                .AddExtension(".rigid_model_v2", EditorPriority.High)
                .AddExtension(".variantmeshdefinition", EditorPriority.Default)
                .AddExtension(".wsmodel", EditorPriority.High);
        }
    }
}
