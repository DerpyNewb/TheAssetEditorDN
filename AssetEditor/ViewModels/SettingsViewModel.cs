using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Input;
using AssetEditor.Hosting.Plugins;
using AssetEditor.Services;
using AssetEditor.Themes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Xna.Framework;
using Shared.Core.Games;
using Shared.Core.Misc;
using Shared.Core.Plugins;
using Shared.Core.Services;
using Shared.Core.Settings;
using Shared.Ui.BaseDialogs.ColourPickerButton;
using Game = Shared.Core.Games.Game;
using Shared.Ui.Common.MenuSystem;

namespace AssetEditor.ViewModels
{
    public partial class SettingsViewModel : ObservableObject
    {
        private readonly ApplicationSettingsService _settingsService;
        private readonly LocalizationManager _localizationManager;
        private readonly HotkeyService _hotkeys;
        private readonly IStandardDialogs _standardDialogs;

        public ObservableCollection<string> AvailableLangauges { get; set; } = [];
        public ObservableCollection<ThemeType> AvailableThemes { get; set; } = [];
        public ObservableCollection<BackgroundColour> RenderEngineBackgroundColours { get; set; } = [];
        public ObservableCollection<Game> Games { get; set; } = [];
        public ObservableCollection<GamePathItem> GameDirectores { get; set; } = [];
        public List<HotkeyGroup> HotkeyGroups { get; }

        [ObservableProperty] private string _selectedLanguage;
        [ObservableProperty] private ThemeType _currentTheme;
        [ObservableProperty] private BackgroundColour _currentRenderEngineBackgroundColour;
        [ObservableProperty] private BackgroundColour _currentTextEditorBackgroundColour;
        [ObservableProperty] private int _visualEditorsGridSize;
        [ObservableProperty] private ColourPickerViewModel _vertexSelectionColour;
        [ObservableProperty] private bool _startMaximised;
        [ObservableProperty] private bool _showStartPanel;
        [ObservableProperty] private Game _currentGame;
        [ObservableProperty] private bool _loadCaPacksByDefault;
        [ObservableProperty] private bool _showCAWemFiles;
        [ObservableProperty] private bool _onlyLoadLod0ForReferenceMeshes;
        [ObservableProperty] private bool _previewTintCapability;
        [ObservableProperty] private int _autosaveMinutes;
        [ObservableProperty] private bool _backupBeforeSave;
        [ObservableProperty] private int _backupsKept;
        [ObservableProperty] private string _backupFolder;

        public PluginChangesViewModel PluginChanges { get; }
        public PluginListViewModel PluginList { get; }
        public PluginBrowserViewModel PluginBrowser { get; }

        public string DefaultBackupFolder => DirectoryHelper.BackupDirectory;

        /// <summary>The plugins' own pages in Settings > Plugin settings, by plugin name.</summary>
        public ObservableCollection<PluginSettingsPageViewModel> PluginSettingsPages { get; } = [];
        public bool HasPluginSettingsPages => PluginSettingsPages.Count != 0;
        [ObservableProperty] private PluginSettingsPageViewModel? _selectedPluginSettingsPage;

        public SettingsViewModel(ApplicationSettingsService settingsService, LocalizationManager localizationManager, HotkeyService hotkeys, PluginInstaller pluginInstaller,
            PluginListService pluginListService, IStandardDialogs standardDialogs, PluginCatalog? pluginCatalog = null,
            IEnumerable<PluginSettingsPageRegistration>? pluginSettingsPages = null)
        {
            _settingsService = settingsService;
            _localizationManager = localizationManager;
            _hotkeys = hotkeys;
            _standardDialogs = standardDialogs;
            PluginChanges = new PluginChangesViewModel(pluginInstaller, pluginCatalog, settingsService, standardDialogs, localizationManager);
            PluginList = new PluginListViewModel(pluginCatalog, settingsService.CurrentSettings, localizationManager, PluginChanges);
            PluginBrowser = new PluginBrowserViewModel(pluginListService, pluginInstaller, PluginChanges, standardDialogs, localizationManager, new Version(AssetEditorHost.Version));

            AvailableLangauges = new ObservableCollection<string>(_localizationManager.GetPossibleLanguages());
            SelectedLanguage = _localizationManager.SelectedLangauge;

            AvailableThemes = new ObservableCollection<ThemeType>((ThemeType[])Enum.GetValues(typeof(ThemeType)));
            CurrentTheme = _settingsService.CurrentSettings.Theme;
            RenderEngineBackgroundColours = new ObservableCollection<BackgroundColour>((BackgroundColour[])Enum.GetValues(typeof(BackgroundColour)));
            CurrentRenderEngineBackgroundColour = _settingsService.CurrentSettings.RenderEngineBackgroundColour;
            CurrentTextEditorBackgroundColour = _settingsService.CurrentSettings.TextEditorBackgroundColour;
            VisualEditorsGridSize = _settingsService.CurrentSettings.VisualEditorsGridSize;
            VertexSelectionColour = new ColourPickerViewModel(_settingsService.CurrentSettings.VertexSelectionColour);

            StartMaximised = _settingsService.CurrentSettings.StartMaximised;
            ShowStartPanel = _settingsService.CurrentSettings.ShowStartPanel;
            var selectableGames = GameInformationDatabase.GetSelectableGames(Debugger.IsAttached).OrderBy(game => game.DisplayName).ToList();
            Games = new ObservableCollection<Game>(selectableGames.Select(game => game.Game));
            CurrentGame = _settingsService.CurrentSettings.CurrentGame;
            LoadCaPacksByDefault = _settingsService.CurrentSettings.LoadCaPacksByDefault;
            ShowCAWemFiles = _settingsService.CurrentSettings.ShowCAWemFiles;
            OnlyLoadLod0ForReferenceMeshes = _settingsService.CurrentSettings.OnlyLoadLod0ForReferenceMeshes;
            PreviewTintCapability = _settingsService.CurrentSettings.PreviewTintCapability;
            AutosaveMinutes = _settingsService.CurrentSettings.AutosaveMinutes;
            BackupBeforeSave = _settingsService.CurrentSettings.BackupBeforeSave;
            BackupsKept = _settingsService.CurrentSettings.BackupsKept;
            BackupFolder = _settingsService.CurrentSettings.BackupFolder;
            HotkeyGroups = hotkeys.Definitions.GroupBy(x => x.Group)
                .Select(group => new HotkeyGroup(localizationManager.Get(group.Key),
                    group.Select(x => new HotkeyRow(x, localizationManager.Get(x.Name), hotkeys.Get(x.Id))).OrderBy(x => x.Name).ToList(),
                    localizationManager.Get("SettingsWindow.HotkeyClash")))
                .OrderBy(x => x.Name).ToList();

            foreach (var gameInformation in selectableGames)
            {
                GameDirectores.Add(
                    new GamePathItem(standardDialogs, localizationManager)
                    {
                        GameName = $"{gameInformation.DisplayName}",
                        Game = gameInformation.Game,
                        Path = _settingsService.CurrentSettings.GameDirectories.FirstOrDefault(x => x.Game == gameInformation.Game)?.Path
                    });
            }

            var pages = (pluginSettingsPages ?? [])
                .Select(x => new PluginSettingsPageViewModel(x, pluginCatalog?.Plugins.FirstOrDefault(p => p.Id == x.PluginId)?.Name ?? x.PluginId, _settingsService))
                .OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase);
            foreach (var page in pages)
                PluginSettingsPages.Add(page);
            SelectedPluginSettingsPage = PluginSettingsPages.FirstOrDefault();

        }


        [RelayCommand]
        private void Save()
        {
            // The game's packs and every window's text load once, at startup; the rest of these settings is read as it is used.
            var settings = _settingsService.CurrentSettings;
            var gamePath = settings.GameDirectories.FirstOrDefault(x => x.Game == CurrentGame)?.Path ?? "";
            var restart = settings.CurrentGame != CurrentGame
                || settings.SelectedLangauge != SelectedLanguage
                || gamePath != (GameDirectores.FirstOrDefault(x => x.Game == CurrentGame)?.Path ?? "");
            if (settings.Theme != CurrentTheme)
                ThemesController.SetTheme(CurrentTheme);

            _settingsService.CurrentSettings.Theme = CurrentTheme;
            _settingsService.CurrentSettings.RenderEngineBackgroundColour = CurrentRenderEngineBackgroundColour;
            _settingsService.CurrentSettings.TextEditorBackgroundColour = CurrentTextEditorBackgroundColour;
            global::Editors.Shared.Core.Editors.TextEditor.TextEditorTheme.Apply(CurrentTextEditorBackgroundColour);
            _settingsService.CurrentSettings.VisualEditorsGridSize = VisualEditorsGridSize;
            _settingsService.CurrentSettings.VertexSelectionColour = VertexSelectionColour.SelectedColour;
            _settingsService.CurrentSettings.StartMaximised = StartMaximised;
            _settingsService.CurrentSettings.ShowStartPanel = ShowStartPanel;
            _settingsService.CurrentSettings.CurrentGame = CurrentGame;
            _settingsService.CurrentSettings.LoadCaPacksByDefault = LoadCaPacksByDefault;
            _settingsService.CurrentSettings.ShowCAWemFiles = ShowCAWemFiles;
            _settingsService.CurrentSettings.SelectedLangauge = SelectedLanguage;
            _settingsService.CurrentSettings.OnlyLoadLod0ForReferenceMeshes = OnlyLoadLod0ForReferenceMeshes;
            _settingsService.CurrentSettings.PreviewTintCapability = PreviewTintCapability;
            // A game that isn't listed here keeps its folder
            _settingsService.CurrentSettings.GameDirectories.RemoveAll(x => GameDirectores.Any(item => item.Game == x.Game));
            _settingsService.CurrentSettings.AutosaveMinutes = Math.Max(0, AutosaveMinutes);
            _settingsService.CurrentSettings.BackupBeforeSave = BackupBeforeSave;
            _settingsService.CurrentSettings.BackupsKept = Math.Max(1, BackupsKept);
            _settingsService.CurrentSettings.BackupFolder = BackupFolder?.Trim() ?? "";
            PluginList.ApplyTo(_settingsService.CurrentSettings);
            foreach (var page in PluginSettingsPages)
                page.Apply(_settingsService);

            foreach (var item in GameDirectores)
                _settingsService.CurrentSettings.GameDirectories.Add(new ApplicationSettings.GamePathPair(item.Game, item.Path));
           
            _hotkeys.Set(HotkeyGroups.SelectMany(x => x.Rows).ToDictionary(x => x.Definition.Id, x => x.Hotkey));
            _localizationManager.LoadLanguage(SelectedLanguage);
            _settingsService.Save();
            if (restart)
                _standardDialogs.ShowDialogBox(_localizationManager.Get("SettingsWindow.RestartNeeded"), _localizationManager.Get("SettingsWindow.SavedTitle"));
        }

        [RelayCommand]
        private void BrowseBackupFolder()
        {
            var dialog = new System.Windows.Forms.FolderBrowserDialog() { SelectedPath = string.IsNullOrWhiteSpace(BackupFolder) ? DefaultBackupFolder : BackupFolder };
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                BackupFolder = dialog.SelectedPath;
        }
    }

    public class GamePathItem : NotifyPropertyChangedImpl
    {
        public Game Game { get; set; }

        string _gameName;
        public string GameName { get => _gameName; set => SetAndNotify(ref _gameName, value); }

        string _path;
        public string Path { get => _path; set => SetAndNotify(ref _path, value); }

        public ICommand BrowseCommand { get; set; }

        private readonly IStandardDialogs _standardDialogs;
        private readonly LocalizationManager _localizationManager;

        public GamePathItem(IStandardDialogs standardDialogs, LocalizationManager localizationManager)
        {
            _standardDialogs = standardDialogs;
            _localizationManager = localizationManager;
            BrowseCommand = new RelayCommand(OnBrowse);
        }

        void OnBrowse()
        {
            var dialog = _standardDialogs.ShowSystemFolderBrowserDialog();
            if (dialog.Result)
            {
                Path = dialog.FolderPath;
                var files = Directory.GetFiles(Path);
                var packFiles = files.Count(x => System.IO.Path.GetExtension(x) == ".pack");
                var manifest = files.Count(x => x.Contains("manifest.txt"));

                if (packFiles == 0 && manifest == 0)
                    _standardDialogs.ShowDialogBox(_localizationManager.Get("SettingsWindow.NotAGameFolder"), _localizationManager.Get("SettingsWindow.NotAGameFolderTitle"));
            }
        }
    }
}
