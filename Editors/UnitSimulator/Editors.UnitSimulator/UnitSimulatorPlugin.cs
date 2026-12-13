using Editors.Shared.Core.Common.BaseControl;
using Microsoft.Extensions.DependencyInjection;
using Shared.Core.Plugins;
using Shared.Core.ToolCreation;

[assembly: AssetEditorPlugin(typeof(Editors.UnitSimulator.UnitSimulatorPlugin))]

namespace Editors.UnitSimulator
{
    public class UnitSimulatorPlugin : AssetEditorPlugin
    {
        public static readonly EditorId UnitSimulator = new("UnitSimulator_Editor");

        public override PluginInfo Info => new("unit-simulator", "Unit Simulator");

        public override void ConfigureServices(IServiceCollection serviceCollection)
        {
            serviceCollection.AddScoped<UnitSimulatorViewModel>();
        }

        // A tool, not a file editor: it opens from the Tools menu and the parts are picked in it.
        public override void Register(IPluginRegistrar registrar)
        {
            registrar
                .AddEditor<UnitSimulatorViewModel, EditorHostView>(UnitSimulator, "Unit Simulator")
                .AddToToolsMenu(ToolsMenuSection.Misc);
        }
    }
}
