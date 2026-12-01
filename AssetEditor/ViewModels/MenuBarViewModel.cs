using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using AssetEditor.Services;
using AssetEditor.UiCommands;
using CommunityToolkit.Mvvm.Input;
using Editors.AnimationFragmentEditor.AnimationPack.Commands;
using Editors.Reports.Animation;
using Editors.Reports.Audio;
using Editors.Reports.Bmd;
using Editors.Reports.DeepSearch;
using Editors.Reports.Files;
using Editors.Reports.Geometry;
using Editors.Shared.Core.Services;
using Shared.Core.Events;
using Shared.Core.Misc;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.Core.PackFiles.Utility;
using Shared.Core.Services;
using Shared.Core.Settings;
using Shared.Core.ToolCreation;
using Shared.Ui.BaseDialogs.PackFileTree.ContextMenu.Commands;

namespace AssetEditor.ViewModels
{
    public partial class MenuBarViewModel : IDisposable
    {
        private readonly IPackFileService _packfileService;
        private readonly ApplicationSettingsService _settingsService;
        private readonly IEditorDatabase _editorDatabase;
        private readonly IUiCommandFactory _uiCommandFactory;
        private readonly TouchedFilesRecorder _touchedFilesRecorder;
        private readonly IFileSaveService _packFileSaveService;
        private readonly IStandardDialogs _standardDialogs;
        private readonly LocalizationManager _localizationManager;

        public ObservableCollection<RecentPackFileItem> RecentPackFiles { get; set; } = [];
        /// <summary>File > Restore Backup: each pack opened lately that has backups, and under it the backups.</summary>
        public ObservableCollection<BackupMenuItem> RestorableBackups { get; } = [];
        /// <summary>Tools menu entries: <see cref="EditorShortcutViewModel"/>s, with a
        /// <see cref="ToolsMenuSectionHeaderViewModel"/> before each titled section.</summary>
        public ObservableCollection<object> Editors { get; set; } = [];

        public MenuBarViewModel(IPackFileService packfileService, 
            ApplicationSettingsService settingsService, 
            IEditorDatabase editorDatabase, 
            IUiCommandFactory uiCommandFactory,
            TouchedFilesRecorder touchedFilesRecorder, 
            IFileSaveService packFileSaveService,
            IStandardDialogs standardDialogs,
            LocalizationManager localizationManager)
        {
            _packfileService = packfileService;
            _settingsService = settingsService;
            _editorDatabase = editorDatabase;
            _uiCommandFactory = uiCommandFactory;
            _touchedFilesRecorder = touchedFilesRecorder;
            _packFileSaveService = packFileSaveService;
            _standardDialogs = standardDialogs;
            _localizationManager = localizationManager;
            var settings = settingsService.CurrentSettings;
            settings.RecentPackFiles.CollectionChanged += OnRecentPackFilePathsChanged;
            CreateRecentPackFilesItems();
            CreateTools();
        }

        /// <summary>Read again each time the File menu opens: a save or an autosave since the last look adds a backup. A pack need
        /// not be open, or even still on disk, to be put back.</summary>
        public void RefreshRestorableBackups()
        {
            RestorableBackups.Clear();
            var restore = _uiCommandFactory.Create<RestoreBackupCommand>();
            var packs = _settingsService.CurrentSettings.RecentPackFiles
                .Where(x => x.ContainerType == PackFileContainerType.Normal && !x.IsReadOnly)
                .Select(x => x.Path)
                .Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var pack in packs)
            {
                var backups = restore.Choices(pack).Select(x => new BackupMenuItem(x.Name, new RelayCommand(x.Choose), [])).ToList();
                if (backups.Count != 0)
                    RestorableBackups.Add(new BackupMenuItem(pack, null, backups));
            }
        }

        private void OnRecentPackFilePathsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            CreateRecentPackFilesItems();
        }

        public void Dispose()
        {
            _settingsService.CurrentSettings.RecentPackFiles.CollectionChanged -= OnRecentPackFilePathsChanged;
        }

        [RelayCommand] private void OpenSettingsWindow() => _uiCommandFactory.Create<OpenSettingsDialogCommand>().Execute();
        [RelayCommand] private void OpenProjectFolder() => _uiCommandFactory.Create<OpenProjectCommand>().Execute();
        [RelayCommand] private void ImportPackAsProject() => _uiCommandFactory.Create<ImportPackAsAsProjectCommand>().Execute();
        [RelayCommand] private void ImportReferencePack() => _uiCommandFactory.Create<ImportReferencePackCommand>().Execute();
        [RelayCommand] private void OpenPack() => _uiCommandFactory.Create<OpenPackForEditingCommand>().Execute();
        [RelayCommand] private void CreateNewProject() => _uiCommandFactory.Create<CreateNewProjectCommand>().Execute();

        /// <summary>File > Import 3D model: into the root of the editable pack, offering to create one when there is none.</summary>
        [RelayCommand]
        private void ImportModel()
        {
            var pack = _packfileService.GetEditablePack();
            if (pack == null)
            {
                if (_standardDialogs.ShowYesNoBox("There is no editable pack to import into. Create a new pack now?", "Import 3D model") != ShowMessageBoxResult.OK)
                    return;
                CreateNewPack();
                pack = _packfileService.GetEditablePack();
                if (pack == null)
                    return;
            }
            _uiCommandFactory.Create<Editors.ImportExport.Importing.DisplayImportFileToolCommand>(x => x.Configure(pack, "")).Execute();
        }

        [RelayCommand]
        private void CreateNewPack()
        {
            var dialog = _standardDialogs.ShowSystemSaveFileDialog("new.pack", "Pack files (*.pack)|*.pack", "pack");
            if (!dialog.Result || string.IsNullOrWhiteSpace(dialog.FilePath))
                return;

            IPackFileContainer? pack = null;
            var previous = _packfileService.GetEditablePack();
            try
            {
                var path = Path.ChangeExtension(dialog.FilePath, ".pack");
                if (File.Exists(path) || _packfileService.IsPackFileLoaded(path))
                {
                    _standardDialogs.ShowDialogBox("This packfile already exists. Choose another name or use Open Packfile.", "Create a new packfile");
                    return;
                }

                var game = GameInformationDatabase.GetGameById(_settingsService.CurrentSettings.CurrentGame);
                pack = _packfileService.CreateNewPackFileContainer(Path.GetFileName(path), game.PackFileVersion, PackFileCAType.MOD);
                pack.PackFileSettings.GameVersion = game.Type;
                _packfileService.SavePackContainer(pack, path, false, game);
                _packfileService.SetEditablePack(pack);
                _settingsService.AddRecentlyOpenedPackFile(path, pack.ContainerType, false);
                _settingsService.Save();
            }
            catch (Exception e)
            {
                if (pack != null)
                    _packfileService.UnloadPackContainer(pack);
                _packfileService.SetEditablePack(previous);
                _standardDialogs.ShowDialogBox("Unable to create packfile:\n\n" + e.Message, "Error");
            }
        }
        
        [RelayCommand] private void CreateAnimPackWarhammer3() => _uiCommandFactory.Create<CreateExampleAnimationDbCommand>().CreateAnimationDbWarhammer3();
        [RelayCommand] private void CreateAnimPack3k() => _uiCommandFactory.Create<CreateExampleAnimationDbCommand>().CreateAnimationDb3k();
        [RelayCommand] private void SaveActivePack() => _uiCommandFactory.Create<SavePackFileContainerCommand>().ExecuteForEditablePack();
        [RelayCommand] private void OpenWh2AnimpackUpdater() => new AnimPackUpdaterService(_packfileService).Process();
        [RelayCommand] private void GenerateRmv2Report() => _uiCommandFactory.Create<Rmv2ReportCommand>().Execute();
        [RelayCommand] private void GenerateBmdReport() => _uiCommandFactory.Create<BmdReportCommand>().Execute();
        [RelayCommand] private void GenerateMetaDataReport() => _uiCommandFactory.Create<GenerateMetaDataReportCommand>().Execute();
        [RelayCommand] private void GenerateFileListReport() => _uiCommandFactory.Create<FileListReportCommand>().Execute();
        [RelayCommand] private void GenerateMetaDataJsonsReport() => _uiCommandFactory.Create<GenerateMetaJsonDataReportCommand>().Execute();
        [RelayCommand] private void GenerateMaterialReport() => _uiCommandFactory.Create<MaterialReportCommand>().Execute();
        [RelayCommand] private void GenerateDialogueEventInfoPrinterReport() => _uiCommandFactory.Create<GenerateDialogueEventInfoPrinterReportCommand>().Execute();
        [RelayCommand] private void GenerateDialogueEventAndEventNamePrinterReport() => _uiCommandFactory.Create<GenerateDialogueEventAndEventNamePrinterReportCommand>().Execute();
        [RelayCommand] private void GenerateDatDumperReport() => _uiCommandFactory.Create<GenerateDatDumperReportCommand>().Execute();


        [RelayCommand] private void TouchedFileRecorderStart() => _touchedFilesRecorder.Start();
        [RelayCommand] private void TouchedFileRecorderPrint() => _touchedFilesRecorder.Print();
        [RelayCommand]
        private void TouchedFileRecorderExtract()
        {
            var dialog = _standardDialogs.ShowSystemSaveFileDialog("touched_files.pack", "Pack files (*.pack)|*.pack", "pack");
            if (!dialog.Result || string.IsNullOrWhiteSpace(dialog.FilePath))
                return;
            _touchedFilesRecorder.ExtractFilesToPack(Path.ChangeExtension(dialog.FilePath, ".pack"));
        }
        [RelayCommand] private void TouchedFileRecorderStop() => _touchedFilesRecorder.Stop();

        public bool IsDebuggerAttached => Debugger.IsAttached;

        [RelayCommand] private void ClearConsole() => Console.Clear();
        [RelayCommand] private void PrintScope() => _uiCommandFactory.Create<PrintScopesCommand>().Execute();
        [RelayCommand] private void PrintTrackedGraphicsResources() => _uiCommandFactory.Create<PrintTrackedGraphicsResourcesCommand>().Execute();
        [RelayCommand] private void Search() => _uiCommandFactory.Create<DeepSearchCommand>().Execute();
        [RelayCommand] private void OpenAttilaPacks() => _uiCommandFactory.Create<OpenGamePackCommand>(x => x.Configure(GameTypeEnum.Attila)).Execute();
        [RelayCommand] private void OpenRomeRemasteredPacks() => _uiCommandFactory.Create<OpenGamePackCommand>(x => x.Configure(GameTypeEnum.RomeRemastered)).Execute();
        [RelayCommand] private void OpenThreeKingdomsPacks() => _uiCommandFactory.Create<OpenGamePackCommand>(x => x.Configure(GameTypeEnum.ThreeKingdoms)).Execute();
        [RelayCommand] private void OpenWarhammer2Packs() => _uiCommandFactory.Create<OpenGamePackCommand>(x => x.Configure(GameTypeEnum.Warhammer2)).Execute();
        [RelayCommand] private void OpenWarhammer3Packs() => _uiCommandFactory.Create<OpenGamePackCommand>(x => x.Configure(GameTypeEnum.Warhammer3)).Execute();
        [RelayCommand] private void OpenTroyPacks() => _uiCommandFactory.Create<OpenGamePackCommand>(x => x.Configure(GameTypeEnum.Troy)).Execute();

        [RelayCommand] private void OpenAnimatedPropTutorial() => _uiCommandFactory.Create<OpenWebpageCommand>(x => x.Configure("https://www.youtube.com/watch?v=b68hSHZ5raY")).Execute();
        [RelayCommand] private void OpenAnimationBasicsTutorial() => _uiCommandFactory.Create<OpenWebpageCommand>(x => x.Configure("https://youtu.be/H10jDrHJ_Uo?si=XnePs_0X5CQjxLZZ")).Execute();
        [RelayCommand] private void OpenAssetEdBasic0Tutorial() => _uiCommandFactory.Create<OpenWebpageCommand>(x => x.Configure("https://www.youtube.com/watch?v=iVjAVEn8jYc")).Execute();
        [RelayCommand] private void OpenAssetEdBasic1Tutorial() => _uiCommandFactory.Create<OpenWebpageCommand>(x => x.Configure("https://www.youtube.com/watch?v=7HN4oA2LsFM")).Execute();
        [RelayCommand] private void OpenSkragTutorial() => _uiCommandFactory.Create<OpenWebpageCommand>(x => x.Configure("https://www.youtube.com/watch?v=MhvbZfNp8Qw")).Execute();
        [RelayCommand] private void OpenTzarGuardTutorial() => _uiCommandFactory.Create<OpenWebpageCommand>(x => x.Configure("https://www.youtube.com/watch?v=ONRAKJUmuiM")).Execute();
        [RelayCommand] private void OpenKostalynTutorial() => _uiCommandFactory.Create<OpenWebpageCommand>(x => x.Configure("https://www.youtube.com/watch?v=AXw99yc74CY")).Execute();
        [RelayCommand] private void OpenRecolouringModelsTutorial() => _uiCommandFactory.Create<OpenWebpageCommand>(x => x.Configure("https://youtu.be/azDq2IRnr1U?si=GammGsisnCzGKYiA")).Execute();

        // The build copies the repo's docs folder beside the exe as "docs" (AssetEditor.csproj); "Doc" never existed.
        public static string HelpPagePath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "docs", "index.html");

        [RelayCommand] private void OpenHelp() => _uiCommandFactory.Create<OpenWebpageCommand>(x => x.Configure(HelpPagePath)).Execute();

        // Closing the window, not shutting the app down, so the unsaved-changes prompt runs as it does for the X button.
        [RelayCommand] private static void Exit() => Application.Current?.MainWindow?.Close();
        [RelayCommand] private void OpenModdingWiki() => _uiCommandFactory.Create<OpenWebpageCommand>(x => x.Configure("https://tw-modding.com/index.php/Tutorial:AssetEditor")).Execute();
        
        [RelayCommand] private void OpenPatreon() => _uiCommandFactory.Create<OpenWebpageCommand>(x => x.Configure("https://www.patreon.com/TheAssetEditor")).Execute();
        [RelayCommand] private void OpenDiscord() => _uiCommandFactory.Create<OpenWebpageCommand>(x => x.Configure("https://discord.gg/6Djf2sCczC")).Execute();
        [RelayCommand] private void DownloadRme() => _uiCommandFactory.Create<OpenWebpageCommand>(x => x.Configure("https://github.com/mr-phazer/RME_Release/releases/latest")).Execute();

        [RelayCommand] private static void OpenAssetEditorFolder() => Process.Start("explorer.exe", DirectoryHelper.ApplicationDirectory);

        [RelayCommand] private static void ClearAssetEditorFolder()
        {
            try { Directory.Delete(DirectoryHelper.ApplicationDirectory, true); } catch { }
        }

        [RelayCommand] private void TogglePackFileExplorer() => _uiCommandFactory.Create<TogglePackFileExplorerCommand>().Execute();

        void CreateRecentPackFilesItems()
        {
            var settings = _settingsService.CurrentSettings;

            RecentPackFiles.Clear();
            var menuItemViewModels = settings.RecentPackFiles.Select(info => new RecentPackFileItem(
                info.Path,
                info.ContainerType,
                info.IsReadOnly,
                () => _uiCommandFactory.Create<OpenRecentPackCommand>(x => x.Configure(info)).Execute()));
            foreach (var menuItem in menuItemViewModels.Reverse())
            {
                RecentPackFiles.Add(menuItem);
            }
        }

        // MenuBar.Tools.<editor>, or the English name an editor registered if it has no key
        string ToolName(EditorInfo editor)
        {
            var key = $"MenuBar.Tools.{editor.EditorEnum}";
            var name = _localizationManager.Get(key);
            return name == key ? editor.ToolbarName : name;
        }

        void CreateTools()
        {
            var sections = _editorDatabase
                .GetEditorInfos()
                .Where(x => x.AddToolbarButton)
                .GroupBy(x => x.ToolsMenuSection)
                .OrderBy(x => x.Key);

            foreach (var section in sections)
            {
                if (section.Key != ToolsMenuSection.Top)
                    Editors.Add(new ToolsMenuSectionHeaderViewModel(_localizationManager.Get($"MenuBar.Tools.Section.{section.Key}")));

                foreach (var item in section.OrderBy(x => x.ToolbarName))
                    Editors.Add(new EditorShortcutViewModel(item, _uiCommandFactory) { DisplayName = ToolName(item) });
            }
        }
    }
}
