using Shared.Core.Games;
using System.IO;
using Shared.Core.Events;
using Shared.Core.Misc;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.Core.PackFiles.Utility;
using Shared.Core.Services;
using Shared.Core.Settings;

namespace AssetEditor.UiCommands
{
    /// <summary>A pack or folder from File > Open Recent or the start panel's Recent list, opened as it was opened before.</summary>
    public class OpenRecentPackCommand(IPackFileService packFileService, IPackFileContainerLoader packFileContainerLoader, IStandardDialogs standardDialogs, LocalizationManager localizationManager) : IAeCommand
    {
        RecentPackFileInfo? _recent;

        public void Configure(RecentPackFileInfo recent) => _recent = recent;

        public void Execute()
        {
            var info = _recent!;
            // The loader skips a missing file, which would give an empty pack that saves over the old path
            if (info.ContainerType != PackFileContainerType.SystemFolder && File.Exists(info.Path) == false)
            {
                standardDialogs.ShowDialogBox(string.Format(localizationManager.Get("OpenPackForEditingCommand.NotFound"), info.Path), localizationManager.Get("OpenPackForEditingCommand.Title"));
                return;
            }

            using var busy = BusyWork.Doing($"Opening {Path.GetFileName(info.Path)}");
            var container = info.ContainerType == PackFileContainerType.SystemFolder
                ? packFileContainerLoader.CreateFromSystemFolder(info.Path)
                : packFileContainerLoader.CreateFromPackFile(info.ContainerType, info.Path, info.IsReadOnly);

            if (container == null)
            {
                standardDialogs.ShowDialogBox(string.Format(localizationManager.Get("MenuBar.RecentPackLoadFailed"), info.Path), localizationManager.Get("Dialog.ErrorTitle"));
                return;
            }

            packFileService.AddContainer(container, true);
        }
    }
}
