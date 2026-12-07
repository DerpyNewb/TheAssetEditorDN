using Shared.Core.Plugins;
using Shared.Core.ToolCreation;

[assembly: AssetEditorPlugin(typeof(Editors.AnimIdMigrator.AnimIdMigratorPlugin))]

namespace Editors.AnimIdMigrator
{
    public class AnimIdMigratorPlugin : AssetEditorPlugin
    {
        public static readonly EditorId AnimIdMigrator = new("AnimIdMigrator_Editor");

        public override PluginInfo Info => new("anim-id-migrator", "Anim ID Migrator");

        public override void Register(IPluginRegistrar registrar)
        {
            registrar
                .AddEditor<AnimIdMigratorViewModel, AnimIdMigratorView>(AnimIdMigrator, "Anim ID Migrator")
                .AddToToolsMenu(ToolsMenuSection.Animation);
        }
    }
}
