using System;
using Shared.Core.Events;
using Shared.Core.Games;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.Core.Services;

namespace AssetEditor.UiCommands
{
    // Direct pack editing: a new, empty pack held in memory until its first save asks where to put it,
    // as AE did before folder projects (CreateGamePack in a0d05135)
    public class CreateNewPackCommand : IAeCommand
    {
        private readonly IPackFileService _packFileService;
        private readonly IStandardDialogs _standardDialogs;
        private readonly LocalizationManager _localizationManager;

        public CreateNewPackCommand(
            IPackFileService packFileService,
            IStandardDialogs standardDialogs,
            LocalizationManager localizationManager)
        {
            _packFileService = packFileService;
            _standardDialogs = standardDialogs;
            _localizationManager = localizationManager;
        }

        public void Execute()
        {
            var input = _standardDialogs.ShowTextInputDialog(_localizationManager.Get("CreateNewPackCommand.Title"));
            if (input.Result == false)
                return;

            var name = input.Text?.Trim() ?? string.Empty;
            if (name.EndsWith(".pack", StringComparison.OrdinalIgnoreCase))
                name = name[..^".pack".Length].Trim();

            if (string.IsNullOrWhiteSpace(name))
            {
                _standardDialogs.ShowDialogBox(string.Format(_localizationManager.Get("CreateNewPackCommand.InvalidName"), input.Text), _localizationManager.Get("CreateNewPackCommand.Title"));
                return;
            }

            _packFileService.CreateNewPackFileContainer(name, PackFileType.MOD, true);
        }
    }
}
