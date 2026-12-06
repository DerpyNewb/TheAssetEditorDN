using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Editors.Shared.Core.Common.BaseControl;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.Core.PackFiles.Utility;
using Shared.Core.Services;
using Shared.Core.ToolCreation;

namespace Editors.PortraitSettingsEditor
{
    public partial class PortraitSettingsViewModel : EditorHostBase, IFileEditor, ISaveableEditor
    {
        readonly IPackFileService _packFileService;
        readonly IFileSaveService _fileSaveService;
        readonly IStandardDialogs _dialogs;

        [ObservableProperty] PortraitSettingsFile? _document;
        [ObservableProperty] string _filter = "";
        [ObservableProperty] PortraitEntry? _selectedEntry;
        [ObservableProperty] PortraitVariant? _selectedVariant;

        public ObservableCollection<PortraitEntry> FilteredEntries { get; } = [];
        public PackFile? CurrentFile { get; private set; }
        public bool HasUnsavedChanges { get; set; }

        public override Type EditorViewModelType => typeof(PortraitSettingsView);
        public override EditorId LayoutKey => PortraitSettingsEditorPlugin.PortraitSettingsEditor;

        public PortraitSettingsViewModel(
            IEditorHostParameters hostParameters,
            IPackFileService packFileService,
            IFileSaveService fileSaveService,
            IStandardDialogs dialogs,
            LocalizationManager localization) : base(hostParameters)
        {
            _packFileService = packFileService;
            _fileSaveService = fileSaveService;
            _dialogs = dialogs;
            DisplayName = localization.Get(EditorNames.LanguageKey(PortraitSettingsEditorPlugin.PortraitSettingsEditor));
        }

        public void LoadFile(PackFile file)
        {
            try
            {
                Document = PortraitSettingsFile.Parse(file.DataSource.ReadData());
            }
            catch (Exception e)
            {
                _dialogs.ShowExceptionWindow(e, $"Failed to load '{file.Name}' as a portrait settings file.");
                return;
            }

            CurrentFile = file;
            DisplayName = file.Name;
            HasUnsavedChanges = false;
            RefreshEntries();
        }

        public bool Save()
        {
            if (Document == null || CurrentFile == null)
                return false;

            try
            {
                var saved = _fileSaveService.Save(_packFileService.GetFullPath(CurrentFile), Document.ToBytes(), false);
                if (saved == null)
                    return false;

                CurrentFile = saved;
                HasUnsavedChanges = false;
                return true;
            }
            catch (Exception e)
            {
                _dialogs.ShowExceptionWindow(e, "Failed to save the portrait settings file. The file on disk is unchanged.");
                return false;
            }
        }

        partial void OnFilterChanged(string value) => RefreshEntries();

        partial void OnSelectedEntryChanged(PortraitEntry? value) => SelectedVariant = value?.Variants.FirstOrDefault();

        void RefreshEntries()
        {
            var selected = SelectedEntry;
            var filter = Filter.Trim();

            FilteredEntries.Clear();
            foreach (var entry in Document?.Entries ?? Enumerable.Empty<PortraitEntry>())
            {
                if (filter.Length == 0 || entry.ArtSetId.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    FilteredEntries.Add(entry);
            }

            SelectedEntry = selected != null && FilteredEntries.Contains(selected) ? selected : null;
        }
    }
}
