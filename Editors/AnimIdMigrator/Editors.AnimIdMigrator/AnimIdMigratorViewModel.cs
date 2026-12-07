using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Editors.Shared.Core.Common;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.Core.PackFiles.Utility;
using Shared.Core.Services;
using Shared.Core.ToolCreation;

namespace Editors.AnimIdMigrator
{
    public partial class AnimIdMigratorViewModel : ObservableObject, IEditorInterface
    {
        readonly IPackFileService _packFileService;
        readonly IFileSaveService _saveService;
        readonly ObservableCollection<SlotTable> _choices = new(SlotTables.OldTables);
        IPackFileContainer? _scannedPack;

        [ObservableProperty] string _displayName;
        [ObservableProperty] string _summary = "";
        [ObservableProperty] SlotTable? _oldTable;
        [ObservableProperty, NotifyPropertyChangedFor(nameof(CanApply))] bool _applied;

        public IReadOnlyList<SlotTable> Choices => _choices;
        public ObservableCollection<MovedRow> Moves { get; } = [];
        public ObservableCollection<string> Errors { get; } = [];
        public bool CanApply => !Applied && Errors.Count == 0 && Moves.Count > 0;
        public ICommand ScanCommand { get; }
        public ICommand ApplyCommand { get; }

        public AnimIdMigratorViewModel(IPackFileService packFileService, IFileSaveService saveService, LocalizationManager localization)
        {
            _packFileService = packFileService;
            _saveService = saveService;
            _displayName = localization.Get(EditorNames.LanguageKey(AnimIdMigratorPlugin.AnimIdMigrator));
            ScanCommand = new RelayCommand(Scan);
            ApplyCommand = new RelayCommand(() => Apply());
        }

        partial void OnOldTableChanged(SlotTable? value) => ClearScan();

        public void LoadTableFromFile(string path)
        {
            try
            {
                var table = SlotTables.Parse($"{Path.GetFileName(path)} (from file)", File.ReadAllText(path));
                var known = _choices.FirstOrDefault(x => x.DisplayName == table.DisplayName && x.Names.SequenceEqual(table.Names));
                if (known == null)
                    _choices.Add(table);
                ClearScan();
                OldTable = known ?? table;
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                ClearScan();
                Summary = $"{path} was not loaded: {e.Message}";
            }
        }

        public void Scan()
        {
            ClearScan();
            if (Applied)
            {
                Summary = "Apply has already run in this tab, so the files it wrote are already on the current slot ids. Do not run the migrator on them again.";
                return;
            }
            if (OldTable == null)
            {
                Summary = "Choose the old slot table first.";
                return;
            }
            var pack = _packFileService.GetEditablePack();
            if (pack == null)
            {
                Summary = "There is no editable pack. Create or open one, then scan again.";
                return;
            }

            var results = Migrate(pack, OldTable);
            if (results.Count == 0)
            {
                Summary = "No battle animation tables in the editable pack.";
                return;
            }
            foreach (var result in results)
            {
                foreach (var error in result.Errors)
                    Errors.Add(error);
                if (result.Errors.Count == 0)
                    foreach (var row in result.Moved)
                        Moves.Add(row);
            }
            _scannedPack = pack;
            var files = results.Count(x => x.Errors.Count == 0 && x.Moved.Count > 0);
            if (Errors.Count > 0)
                Summary = $"{Count(Errors.Count, "problem")} found. Nothing can be applied until every one is fixed.";
            else if (Moves.Count == 0)
                Summary = $"Nothing moves: every slot id in the {Count(results.Count, "file")} scanned is the same in both tables.";
            else
                Summary = $"{RowsMove(Moves.Count)} in {Count(files, "file")}.";
            OnPropertyChanged(nameof(CanApply));
        }

        public bool Apply()
        {
            if (!CanApply || OldTable == null)
                return false;
            var pack = _packFileService.GetEditablePack();
            if (pack == null || !ReferenceEquals(pack, _scannedPack))
            {
                Summary = "The editable pack is not the one that was scanned, so nothing was written. Scan again.";
                return false;
            }
            var results = Migrate(pack, OldTable);
            if (results.Any(x => x.Errors.Count > 0 || x.Data == null) || !results.SelectMany(x => x.Moved).SequenceEqual(Moves))
            {
                Summary = "The tables in the pack changed since the scan, so nothing was written. Scan again.";
                return false;
            }

            var changed = results.Where(x => x.Moved.Count > 0).ToList();
            var written = new List<string>();
            Applied = true;
            foreach (var file in changed)
            {
                try
                {
                    if (_saveService.Save(file.PackPath, file.Data!, prompOnConflict: false) == null)
                        throw new IOException("the save was cancelled");
                }
                catch (Exception e)
                {
                    var notWritten = changed.SkipWhile(x => x != file).Skip(1).Select(x => x.PackPath).ToList();
                    Summary = $"Saving stopped partway, so the pack is only partly migrated. Written: {List(written)}. Failed: {file.PackPath} ({e.Message}). Not written: {List(notWritten)}. Do not run the migrator again on the files already written. Close the pack without saving it to undo this.";
                    return false;
                }
                written.Add(file.PackPath);
            }
            Summary = $"Moved {Count(Moves.Count, "row")} in {Count(written.Count, "file")}. Save the pack to keep the change.";
            return true;
        }

        public void Close() { }

        void ClearScan()
        {
            Moves.Clear();
            Errors.Clear();
            _scannedPack = null;
            Summary = "";
            OnPropertyChanged(nameof(CanApply));
        }

        static List<FileResult> Migrate(IPackFileContainer pack, SlotTable oldTable)
        {
            var map = SlotMigration.Map(oldTable, SlotTables.Current);
            return pack.GetAllFiles()
                .Where(x => SlotMigration.IsBattleBin(x.Key) || x.Key.EndsWith(".animpack", StringComparison.OrdinalIgnoreCase))
                .OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => Migrate(x.Key, x.Value, map))
                .OfType<FileResult>()
                .ToList();
        }

        static FileResult? Migrate(string path, PackFile file, IReadOnlyDictionary<int, int> map)
        {
            byte[] data;
            try
            {
                data = file.DataSource.ReadData();
            }
            catch (Exception e)
            {
                return new FileResult(path, null, [], [$"{path} could not be read: {e.Message}"]);
            }
            if (!SlotMigration.IsBattleBin(path) && !HoldsBattleBins(data))
                return null;
            return SlotMigration.MigrateFile(path, data, map);
        }

        static bool HoldsBattleBins(byte[] animPack)
        {
            try
            {
                return AnimTableEdits.ReadEntries(animPack).Any(x => SlotMigration.IsBattleBin(x.Name));
            }
            catch (Exception)
            {
                return true;
            }
        }

        static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";
        static string RowsMove(int n) => n == 1 ? "1 row moves" : $"{n} rows move";
        static string List(IReadOnlyList<string> paths) => paths.Count == 0 ? "nothing" : string.Join(", ", paths);
    }
}
