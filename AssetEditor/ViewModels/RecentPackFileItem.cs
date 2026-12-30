using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Shared.Core.Games;
using Shared.Core.Services;
using Shared.Core.Settings;

namespace AssetEditor.ViewModels
{
    public class RecentPackFileItem
    {
        public RecentPackFileItem(RecentPackFileInfo info, LocalizationManager localizationManager, Action execute)
        {
            var key = "MenuBar.File.OpenRecent.Pack";
            if (info.ContainerType == PackFileContainerType.SystemFolder)
                key = "MenuBar.File.OpenRecent.Project";
            else if (info.IsReadOnly)
                key = "MenuBar.File.OpenRecent.ReadOnlyPack";

            Path = info.Path;
            Header = string.Format(localizationManager.Get(key), System.IO.Path.GetFileName(info.Path));
            Command = new RelayCommand(execute);
        }

        public string Header { get; set; }
        public string Path { get; }

        public ICommand Command { get; }
    }
}
