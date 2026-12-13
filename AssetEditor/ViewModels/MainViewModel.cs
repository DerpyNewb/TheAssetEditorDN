using System.Collections.ObjectModel;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using AssetEditor.Services;
using AssetEditor.UiCommands;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Shared.Core.Commands;
using Shared.Core.Events;
using Shared.Core.Games;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Events;
using Shared.Core.PackFiles.Models;
using Shared.Core.Plugins;
using Shared.Core.Services;
using Shared.Core.Settings;
using Shared.Core.ToolCreation;
using Shared.Ui.BaseDialogs.PackFileTree;
using Shared.Ui.BaseDialogs.PackFileTree.ContextMenu;
using Shared.Ui.Common;
using Shared.Ui.Common.MenuSystem;

namespace AssetEditor.ViewModels
{
    public partial class MainViewModel : ObservableObject, IDropTarget<IEditorInterface, bool>
    {
        private readonly IUiCommandFactory _uiCommandFactory;
        private readonly HotkeyService _hotkeys;
        private readonly ApplicationSettingsService _settingsService;
        private readonly LocalizationManager _localizationManager;
        private readonly IMessageDialogs _messageDialogs;
        private readonly IPackFileService _packFileService;

        public PackFileBrowserViewModel FileTree { get; private set; }
        public MenuBarViewModel MenuBar { get; set; }
        public IEditorDatabase ToolsFactory { get; set; }

        [ObservableProperty] public partial IEditorManager EditorManager { get; set; }
        [ObservableProperty] public partial bool IsClosingWithoutPrompt { get; set; }
        [ObservableProperty] public partial string ApplicationTitle { get; set; }
        [ObservableProperty] public partial string CurrentGame { get; set; }
        /// <summary>Says that AssetEditor was started without the user's plugins (Shift held, or --no-plugins), so that
        /// it doesn't look broken. Null when it wasn't, or there were none to leave out.</summary>
        public string? SafeModeText { get; }
        public string? SafeModeToolTip { get; }
        public bool IsSafeMode => SafeModeText != null;
        [ObservableProperty] public partial string EditablePackFile { get; set; }
        [ObservableProperty] public partial bool IsPackFileExplorerVisible { get; set; } = true;
        [ObservableProperty] public partial GridLength FileTreeColumnWidth { get; set; } = new GridLength(0.28, GridUnitType.Star);

        /// <summary>Every plugin side panel, in registration order, shown or not: the View menu lists them all.</summary>
        public IReadOnlyList<PluginPanelViewModel> Panels { get; }
        /// <summary>The panels shown below the pack tree, one tab each.</summary>
        public ObservableCollection<PluginPanelViewModel> VisiblePanels { get; } = [];
        [ObservableProperty] public partial bool HasVisiblePanels { get; set; }
        /// <summary>The height of the panels below the pack tree. The splitter above them sets it too, so it comes back
        /// at the user's size after they hide and show the panels.</summary>
        [ObservableProperty] public partial GridLength PanelAreaHeight { get; set; } = new GridLength(0, GridUnitType.Pixel);
        [ObservableProperty] public partial PluginPanelViewModel? SelectedPanel { get; set; }
        private GridLength _shownPanelAreaHeight = new(0.6, GridUnitType.Star);


        public MainViewModel(
                IEditorManager editorManager,
                PackFileTreeViewFactory packFileBrowserBuilder,
                MenuBarViewModel menuViewModel, 
                IPackFileService packfileService, 
                IEditorDatabase toolFactory, 
                IUiCommandFactory uiCommandFactory, 
                IEventHub eventHub,
                ApplicationSettingsService applicationSettingsService,
                HotkeyService hotkeys,
                LocalizationManager localizationManager,
                IMessageDialogs messageDialogs,
                PanelRegistry panelRegistry,
                IServiceProvider serviceProvider)
        {
            _hotkeys = hotkeys;
            MenuBar = menuViewModel;
            _settingsService = applicationSettingsService;
            _localizationManager = localizationManager;
            _messageDialogs = messageDialogs;
            _packFileService = packfileService;

            EditorManager = editorManager;
            _uiCommandFactory = uiCommandFactory;

            eventHub.Register<PackFileContainerSetAsMainEditableEvent>(this, SetStatusBarEditablePackFile);

            FileTree = packFileBrowserBuilder.Create(ContextMenuType.MainApplication, showCaFiles: true, showFoldersOnly: false);
            FileTree.FileOpen += OpenFile;

            ToolsFactory = toolFactory;

            var hidden = applicationSettingsService.CurrentSettings.HiddenPanels;
            Panels = panelRegistry.Panels
                .Select(x => new PluginPanelViewModel(x, localizationManager.Get(x.LanguageKey), hidden.Contains(x.Id) == false, serviceProvider, OnPanelVisibilityChanged))
                .ToList();
            UpdateVisiblePanels();

            // "DN v1.1" marks this fork's build and its own version apart from the main repo's; the upstream number stays numeric for the updater's comparison.
            ApplicationTitle = $"AssetEditor v{ApplicationVersion.GetCurrent()} - DN v{ForkRelease.Current}";
            if (serviceProvider.GetService<PluginCatalog>()?.Plugins.Any(x => x.Message == SafeStart.NotLoadedReason) == true)
            {
                SafeModeText = localizationManager.Get("MainWindow.SafeMode");
                SafeModeToolTip = localizationManager.Get("MainWindow.SafeMode.ToolTip");
            }
            CurrentGame = $"Current game: {GameInformationDatabase.GetGameById(applicationSettingsService.CurrentSettings.CurrentGame).DisplayName}";
        }

        /// <summary>Ctrl+S by default; the Hotkeys tab in Settings changes it.</summary>
        public const string SaveHotkey = "General.Save";

        /// <summary>Saves the open tab when the key is the save hotkey and the tab is an editor that saves, after beforeSave. False
        /// leaves the key alone.</summary>
        public bool OnKeyPressed(Key key, ModifierKeys modifiers, Action? beforeSave = null)
        {
            if (_hotkeys.Get(SaveHotkey)?.Matches(key, modifiers) != true)
                return false;
            var editors = EditorManager.GetAllEditors();
            var current = EditorManager.GetCurrentEditor();
            if (current < 0 || current >= editors.Count || editors[current] is not ISaveableEditor editor)
                return false;
            beforeSave?.Invoke();
            editor.Save();
            return true;
        }

        public void OpenPack(string path) => _uiCommandFactory.Create<OpenPackForEditingCommand>().Open(path);
        [RelayCommand] private void TogglePackFileExplorer()
        {
            IsPackFileExplorerVisible = !IsPackFileExplorerVisible;
            FileTreeColumnWidth = IsPackFileExplorerVisible ? new GridLength(0.28, GridUnitType.Star) : new GridLength(0, GridUnitType.Pixel);
        }

        void OnPanelVisibilityChanged(PluginPanelViewModel panel)
        {
            var hidden = _settingsService.CurrentSettings.HiddenPanels;
            hidden.Remove(panel.Id);
            if (panel.IsVisible == false)
                hidden.Add(panel.Id);
            _settingsService.Save();

            UpdateVisiblePanels();
            if (panel.IsVisible)
                SelectedPanel = panel;
        }

        void UpdateVisiblePanels()
        {
            var selected = SelectedPanel;
            VisiblePanels.Clear();
            foreach (var panel in Panels.Where(x => x.IsVisible))
                VisiblePanels.Add(panel);
            SelectedPanel = selected != null && VisiblePanels.Contains(selected) ? selected : VisiblePanels.FirstOrDefault();

            var hadPanels = HasVisiblePanels;
            HasVisiblePanels = VisiblePanels.Count != 0;
            if (hadPanels && HasVisiblePanels == false && PanelAreaHeight.Value > 0)
                _shownPanelAreaHeight = PanelAreaHeight;
            PanelAreaHeight = HasVisiblePanels ? (hadPanels ? PanelAreaHeight : _shownPanelAreaHeight) : new GridLength(0, GridUnitType.Pixel);
        }

        public void OpenFile(PackFile file)
        {
            var path = _packFileService.GetFullPath(file);
            if (ToolsFactory.HasEditorFor(path))
                _uiCommandFactory.Create<OpenEditorCommand>().Execute(file);
            else
                _messageDialogs.ShowDialogBox(string.Format(_localizationManager.Get("MainWindow.NoEditorForFile"), path), _localizationManager.Get("MainWindow.NoEditorForFileTitle"));
        }

        [RelayCommand] private void Closing()
        {
            // The packs themselves, and the tree's marks: a project's are for what its .pack doesn't have yet
            var hasUnsavedPackFiles = _packFileService.GetAllPackfileContainers().Any(x => !x.IsReadOnly && _packFileService.HasUnsavedChanges(x))
                || FileTree.Files.Any(node => node.UnsavedChanges.HasChanges);
            if (!hasUnsavedPackFiles && !EditorManager.HasUnsavedChanges())
            {
                IsClosingWithoutPrompt = true;
                return;
            }

            IsClosingWithoutPrompt = _messageDialogs.ShowYesNoBox(
                _localizationManager.Get("MainWindow.QuitWithoutSaving"),
                _localizationManager.Get("MainWindow.QuitWithoutSavingTitle")) == ShowMessageBoxResult.OK;
        }

        [RelayCommand] void CloseTool(IEditorInterface tool) => EditorManager.CloseTool(tool);
      
        [RelayCommand] void CloseOtherTools(IEditorInterface tool) => EditorManager.CloseOtherTools(tool);
        [RelayCommand] void CloseAllTools(IEditorInterface tool) => EditorManager.CloseAllTools(tool);
        [RelayCommand] void CloseToolsToLeft(IEditorInterface tool) => EditorManager.CloseToolsToLeft(tool);
        [RelayCommand] void CloseToolsToRight(IEditorInterface tool) => EditorManager.CloseToolsToRight(tool);

        public bool AllowDrop(IEditorInterface node, IEditorInterface targetNode = default, bool insertAfterTargetNode = default) => true;
        public bool Drop(IEditorInterface node, IEditorInterface targetNode = default, bool insertAfterTargetNode = default) => EditorManager.Drop(node, targetNode, insertAfterTargetNode);

        private void SetStatusBarEditablePackFile(PackFileContainerSetAsMainEditableEvent e)
        {
            var container = e.Container;
            if (container == null || container.ContainerType != PackFileContainerType.Normal)
            {
                EditablePackFile = container != null ? $"Active project: {container.Name}" : "Active project: None set";
                return;
            }

            // Editing a .pack in place: say so, which game's rules a save follows, and when there is no backup
            var gameName = GameInformationDatabase.GetGameById(container.PackFileSettings.Game).DisplayName;
            var text = string.Format(_localizationManager.Get("MainWindow.StatusBar.DirectPack"), container.Name, gameName);
            // Either backup counts: the fork's copy to the backup folder or upstream's .pack1
            var settings = _settingsService.CurrentSettings;
            if (settings.BackupBeforeSave == false && settings.BackupPacksOnFirstSave == false)
                text += _localizationManager.Get("MainWindow.StatusBar.NoBackup");
            EditablePackFile = text;
        }
    }
}
