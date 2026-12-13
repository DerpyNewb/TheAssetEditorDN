using Editors.Shared.Core.Common.BaseControl;
using Shared.Core.Plugins;
using Shared.Core.ToolCreation;

[assembly: AssetEditorPlugin(typeof(Editors.PortraitSettingsEditor.PortraitSettingsEditorPlugin))]

namespace Editors.PortraitSettingsEditor
{
    public class PortraitSettingsEditorPlugin : AssetEditorPlugin
    {
        public static readonly EditorId PortraitSettingsEditor = new("PortraitSettings_Editor");

        public override PluginInfo Info => new("portrait-settings-editor", "Portrait Settings Editor");

        public override void Register(IPluginRegistrar registrar)
        {
            registrar
                .AddEditor<PortraitSettingsViewModel, EditorHostView>(PortraitSettingsEditor, "Portrait Settings Editor")
                .AddExtension(".bin", EditorPriority.High)
                .ValidForFoldersContaining("portrait_settings");
        }
    }
}
