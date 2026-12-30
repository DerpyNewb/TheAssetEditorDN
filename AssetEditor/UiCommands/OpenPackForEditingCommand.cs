using System.IO;
using Shared.Core.Events;
using Shared.Core.Games;
using Shared.Core.Misc;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Utility;
using Shared.Core.Services;

namespace AssetEditor.UiCommands
{
    // Direct pack editing: opens a .pack to be edited in place, as AE did before folder projects
    // (OpenPackFile in 32055ecf^).
    public class OpenPackForEditingCommand : IAeCommand
    {
        private readonly IPackFileService _packFileService;
        private readonly IPackFileContainerLoader _packFileContainerLoader;
        private readonly IStandardDialogs _standardDialogs;
        private readonly LocalizationManager _localizationManager;
        private string _packPath = string.Empty;

        public OpenPackForEditingCommand(
            IPackFileService packFileService,
            IPackFileContainerLoader packFileContainerLoader,
            IStandardDialogs standardDialogs,
            LocalizationManager localizationManager)
        {
            _packFileService = packFileService;
            _packFileContainerLoader = packFileContainerLoader;
            _standardDialogs = standardDialogs;
            _localizationManager = localizationManager;
        }

        public void Configure(string packPath)
        {
            _packPath = packPath;
        }

        public void Execute()
        {
            // The loader skips a missing file, which would give an empty pack that saves over the old path
            if (File.Exists(_packPath) == false)
            {
                _standardDialogs.ShowDialogBox(string.Format(_localizationManager.Get("OpenPackForEditingCommand.NotFound"), _packPath), _localizationManager.Get("OpenPackForEditingCommand.Title"));
                return;
            }

            // Checked before loading, so an open pack isn't read a second time just to be refused
            if (_packFileService.IsPackFileLoaded(_packPath))
            {
                _standardDialogs.ShowDialogBox(string.Format(_localizationManager.Get("OpenPackForEditingCommand.AlreadyOpen"), _packPath), _localizationManager.Get("OpenPackForEditingCommand.Title"));
                return;
            }

            // Asked for by Always edit packs directly or Open Recent, as Set as Editable isn't offered on one
            if (_packFileContainerLoader.IsCaPack(_packPath))
            {
                _standardDialogs.ShowDialogBox(string.Format(_localizationManager.Get("OpenPackForEditingCommand.GamePack"), Path.GetFileName(_packPath)), _localizationManager.Get("OpenPackForEditingCommand.Title"));
                _packFileService.AddContainer(_packFileContainerLoader.CreateFromPackFile(PackFileContainerType.Normal, _packPath, true), false);
                return;
            }

            // The pack tree is rebuilt after the load, still under this name.
            using var busy = BusyWork.Doing($"Opening {Path.GetFileName(_packPath)}");
            var container = _packFileContainerLoader.CreateFromPackFile(PackFileContainerType.Normal, _packPath, false);

            // If the loader opened it read-only, it said why (AE can't write it back safely); it can still be browsed
            _packFileService.AddContainer(container, container.IsReadOnly == false);
        }
    }
}
