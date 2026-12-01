using AnimationEditor.Common.BaseControl;
using CommonControls.Editors.BoneMapping.View;
using CommonControls.Editors.TextEditor;
using Editors.Shared.Core.Common;
using Editors.Shared.Core.Common.AnimationPlayer;
using Editors.Shared.Core.Common.BaseControl;
using Editors.Shared.Core.Editors.VariantMeshDefinition;
using Microsoft.Extensions.DependencyInjection;
using Shared.Core.DependencyInjection;
using Shared.Core.ToolCreation;
using Shared.Ui.Editors.BoneMapping;
using Shared.Ui.Common.MenuSystem;
using Shared.Ui.Editors.TextEditor;
using System.Windows.Input;

namespace Editors.Shared.Core
{
    public class DependencyInjectionContainer : DependencyContainer
    {
        public override void Register(IServiceCollection serviceCollection)
        {
            serviceCollection.AddTransient<VariantMeshToXmlConverter>();
            serviceCollection.AddTransient<TextEditorViewModel<VariantMeshToXmlConverter>>();

            serviceCollection.AddTransient<TextEditorView>();
            serviceCollection.AddTransient<DefaultTextConverter>();
            serviceCollection.AddTransient<TextEditorViewModel<DefaultTextConverter>>();


            serviceCollection.AddScoped<BoneMappingView>();
            serviceCollection.AddScoped<BoneMappingViewModel>();


            serviceCollection.AddScoped<SceneObjectEditor>();
            serviceCollection.AddScoped<AnimationPlayerViewModel>();
            serviceCollection.AddScoped<SceneObjectViewModelBuilder>();
            serviceCollection.AddScoped<EditorHostView>();

            serviceCollection.AddScoped<IEditorHostParameters, EditorHostParameters>();
            serviceCollection.AddSingleton(new HotkeyDefinition(EditorHostBase.PlayPauseHotkey, "Hotkeys.Group.AnimationEditors", "Hotkeys." + EditorHostBase.PlayPauseHotkey, new Hotkey(Key.Space, ModifierKeys.None)));
            serviceCollection.AddSingleton(new HotkeyDefinition(EditorHostBase.PreviousFrameHotkey, "Hotkeys.Group.AnimationEditors", "Hotkeys." + EditorHostBase.PreviousFrameHotkey, new Hotkey(Key.Left, ModifierKeys.None)));
            serviceCollection.AddSingleton(new HotkeyDefinition(EditorHostBase.NextFrameHotkey, "Hotkeys.Group.AnimationEditors", "Hotkeys." + EditorHostBase.NextFrameHotkey, new Hotkey(Key.Right, ModifierKeys.None)));

        }

        public override void RegisterTools(IEditorDatabase factory)
        {
            EditorInfoBuilder
                .Create<TextEditorViewModel<VariantMeshToXmlConverter>, TextEditorView>(EditorEnums.XML_VariantMesh_Editor)
                .AddExtention(".variantmeshdefinition", EditorPriorites.High)
                .Build(factory);


            EditorInfoBuilder
                .Create<TextEditorViewModel<DefaultTextConverter>, TextEditorView>(EditorEnums.XML_Editor)
                .AddToToolbar("Text Editor", section: ToolsMenuSection.Misc)
                .AddExtention(".json", EditorPriorites.Default)
                .AddExtention(".xml", EditorPriorites.Default)
                .AddExtention(".txt", EditorPriorites.Default)
                .AddExtention(".wsmodel", EditorPriorites.Default)
                .AddExtention(".xml.material", EditorPriorites.Default)
                .AddExtention(".anm.meta.xml", EditorPriorites.Default)
                .AddExtention(".bmd.xml", EditorPriorites.Default)
                .AddExtention(".csv", EditorPriorites.Default)
                .AddExtention(".bnk.xml", EditorPriorites.Default)
                .AddExtention(".aproj", EditorPriorites.Default)
                .AddExtention(".twui.xml", EditorPriorites.Default)
                .Build(factory);
        }
    }
}
