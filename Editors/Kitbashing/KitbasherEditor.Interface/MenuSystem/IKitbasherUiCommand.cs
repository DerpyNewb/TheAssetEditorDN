using Shared.Core.Events;
using Shared.Ui.Common.MenuSystem;

namespace Editors.KitbasherEditor.Core.MenuSystem
{
    public interface IKitbasherUiCommand : IAeCommand
    {
        public string ToolTip { get; set; }
        public ActionEnabledRule EnabledRule { get; }
        /// <summary>The default. Kitbash's DependencyInjectionContainer reads it off a command it never constructed, so it must not
        /// read the command's fields.</summary>
        public Hotkey? HotKey { get; }

        public void Execute();
    }

    public interface ITransientKitbasherUiCommand : IKitbasherUiCommand
    {
    }

    public interface IScopedKitbasherUiCommand : IKitbasherUiCommand
    {
    }
}
