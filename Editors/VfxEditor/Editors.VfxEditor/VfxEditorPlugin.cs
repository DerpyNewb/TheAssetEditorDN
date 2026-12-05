using Editors.VfxEditor.ViewModels;
using Editors.VfxEditor.Preview;
using Editors.VfxEditor.VariantMesh;
using Editors.VfxEditor.Views;
using Editors.VfxEditor.Vocabulary;
using Microsoft.Extensions.DependencyInjection;
using Shared.Core.Plugins;
using Shared.Core.ToolCreation;

[assembly: AssetEditorPlugin(typeof(Editors.VfxEditor.VfxEditorPlugin))]

namespace Editors.VfxEditor
{
    public class VfxEditorPlugin : AssetEditorPlugin
    {
        public static readonly EditorId VfxEditor = new("Vfx_Editor");
        public static readonly EditorId VariantMeshEditor = new("VariantMesh_Editor");

        public override PluginInfo Info => new("vfx-editor", "VFX Editor");

        public override void ConfigureServices(IServiceCollection serviceCollection)
        {
            serviceCollection.AddTransient<VfxEditorView>();
            serviceCollection.AddScoped<VfxEditorViewModel>();
            serviceCollection.AddScoped<IEditorInterface, VfxEditorViewModel>();
            serviceCollection.AddSingleton<VfxVocabularyService>();

            serviceCollection.AddTransient<VmdEditorView>();
            serviceCollection.AddScoped<VmdEditorViewModel>();
        }

        public override void Register(IPluginRegistrar registrar)
        {
            // vfx\*.xml only; every other .xml keeps the text editor. Both match a vfx file, so the AssetEditor asks which to use.
            registrar
                .AddEditor<VfxEditorViewModel, VfxEditorView>(VfxEditor, "VFX Editor")
                .AddToToolsMenu(ToolsMenuSection.Misc)
                .AddGameComponent<VfxPreviewComponent>()
                .AddExtension(".xml", EditorPriority.High)
                .ValidForFoldersContaining("vfx\\");

            // Joins the text editor, Kitbash and SuperView in the chooser a variant mesh opens with, ranked first so it is the one
            // picked already; the text editor is next.
            registrar
                .AddEditor<VmdEditorViewModel, VmdEditorView>(VariantMeshEditor, "Variant Mesh Editor")
                .AddExtension(".variantmeshdefinition", EditorPriority.High + 1);
        }
    }
}
