using Editors.AnimationMeta.Presentation;
using Shared.Core.Editors;
using Shared.Core.Events;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.Core.PackFiles.Utility;
using Shared.Core.Services;
using Shared.Core.Settings;
using Shared.GameFormats.AnimationMeta.Parsing;

namespace Editors.AnimationMeta.MetaEditor.Commands
{
    class SaveCommand : IAeCommand
    {
        private readonly ILogger _logger = Logging.Create<SaveCommand>();
        private readonly IPackFileService _packFileService;
        private readonly IEventHub _eventHub;
        private readonly IFileSaveService _packFileSaveService;
        private readonly IStandardDialogs _standardDialogs;
        private readonly IPackFileDialogs _packFileDialogs;
        private readonly MetaDataFileParser _metaDataFileParser;
        private readonly ApplicationSettingsService _settings;

        void IAeCommand.Execute() => throw new NotSupportedException("Use Save(MetaDataEditorViewModel) or SaveAs(MetaDataEditorViewModel) instead.");

        public SaveCommand(IPackFileService packFileService, IEventHub eventHub, IFileSaveService packFileSaveService, IStandardDialogs standardDialogs, IPackFileDialogs packFileDialogs, MetaDataFileParser metaDataFileParser, ApplicationSettingsService settings)
        {
            _settings = settings;
            _packFileService = packFileService;
            _eventHub = eventHub;
            _packFileSaveService = packFileSaveService;
            _standardDialogs = standardDialogs;
            _packFileDialogs = packFileDialogs;
            _metaDataFileParser = metaDataFileParser;
        }

        public bool Save(MetaDataEditorViewModel editor) => Save(editor, null);

        public bool SaveAs(MetaDataEditorViewModel editor) =>
            Save(editor, bytes => _packFileSaveService.SaveAs(ExtensionOf(editor.CurrentFile!), bytes));

        // saveAs is null for Save, which writes to the open file's own path
        bool Save(MetaDataEditorViewModel editor, Func<byte[], PackFile?>? saveAs)
        {
            if (editor.ParsedFile == null || editor.CurrentFile == null)
                return false;

            // Ensure there are no errors
            foreach (var tag in editor.Tags)
            {
                var currentErrorMessage = tag.HasError();
                if (string.IsNullOrWhiteSpace(currentErrorMessage) == false)
                {
                    _standardDialogs.ShowDialogBox($"Unable to save : {currentErrorMessage}");
                    return false;
                }
            }

            // Save the file
            var path = saveAs == null ? _packFileService.TryGetFullPath(editor.CurrentFile) : null;

            // A path the editable pack does not have yet is someone else's file: saved there, the copy overrides it for every bin
            // that names it. Without an editable pack the save fails below, as it always has, so there is nothing to ask.
            var editable = _packFileService.GetEditablePack();
            if (path != null && editable != null && _packFileService.FindFile(path, editable) == null)
            {
                var source = CustomMeta.Source(_packFileService, path);
                var (whose, from) = source switch
                {
                    "vanilla" => ("vanilla", "a vanilla file"),
                    "" => ("the", "not in your pack"),
                    _ => ($"{source}'s", $"from {source}"),
                };
                var choice = _standardDialogs.ShowChoiceBox(
                    $"{CustomMeta.Normalise(path)} is {from}. Saving it puts a copy at the same path in your pack, and that copy replaces it for every unit whose animation bin uses it.\n\nSave your edits as a custom meta of your own instead?",
                    "Save meta", ["Save as custom meta", $"Override {whose} file", "Cancel"]);
                if (choice == 0 && editor.SaveAsCustom != null)
                    return editor.SaveAsCustom();
                if (choice == 0)
                {
                    var custom = CustomMeta.Ask(_packFileDialogs, _packFileService, _settings, path, CustomMeta.Offered(path, CustomMeta.Prefix(_settings)));
                    if (custom == null)
                        return false;
                    path = custom;
                }
                else if (choice != 1)
                {
                    return false;
                }
            }
            _logger.Here().Information("Creating metadata file. TagCount=" + editor.Tags.Count + " " + (path ?? editor.CurrentFile.Name));

            var bytes = _metaDataFileParser.GenerateBytes(editor.MetaDataFileVersion, editor.ParsedFile);
            _logger.Here().Information("Saving");
            var res = saveAs != null ? saveAs(bytes)
                : path == null ? _packFileSaveService.SaveOpenFile(editor.CurrentFile, ExtensionOf(editor.CurrentFile), bytes)
                : _packFileSaveService.Save(path, bytes, false);
            if (res == null)
                return false;

            editor.CurrentFile = res;
            editor.DisplayName = res.Name;
            editor.HasUnsavedChanges = false;

            _logger.Here().Information("Creating metadata file complete");
            var saveEvent = new ScopedFileSavedEvent()
            {
                FileOwner = editor,
                NewPath = _packFileService.GetFullPath(res),
            };
            _eventHub.Publish(saveEvent);

            return true;
        }

        // An animation's and a sound's META keep their kind: Path.GetExtension gives ".meta" for both
        static string ExtensionOf(PackFile file) =>
            new[] { ".anm.meta", ".snd.meta" }.FirstOrDefault(x => file.Name.EndsWith(x, StringComparison.OrdinalIgnoreCase)) ?? ".meta";
    }
}
