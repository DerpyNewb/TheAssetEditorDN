using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Editors.Shared.Core.Common.BaseControl;
using Editors.Shared.Core.Common.ReferenceModel;
using GameWorld.Core.Components.Selection;
using GameWorld.Core.SceneNodes;
using Serilog;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.Core.PackFiles.Utility;
using Shared.Core.Services;
using Shared.Core.ToolCreation;
using Shared.CoreLog;

namespace Editors.PortraitSettingsEditor
{
    public partial class PortraitSettingsViewModel : EditorHostBase, IFileEditor, ISaveableEditor
    {
        readonly IPackFileService _packFileService;
        readonly IFileSaveService _fileSaveService;
        readonly IStandardDialogs _dialogs;
        readonly LocalizationManager _localization;
        readonly ILogger _logger = Logging.Create<PortraitSettingsViewModel>();
        readonly SceneObjectViewModel _preview;
        bool _isUnitsFile;
        string? _modelNote;

        [ObservableProperty] PortraitSettingsFile? _document;
        [ObservableProperty] string _filter = "";
        [ObservableProperty] PortraitEntry? _selectedEntry;
        [ObservableProperty] PortraitVariant? _selectedVariant;
        [ObservableProperty] ImageSource? _portraitImage;
        [ObservableProperty] ImageSource? _mask1Image;
        [ObservableProperty] ImageSource? _mask2Image;
        [ObservableProperty] ImageSource? _mask3Image;
        [ObservableProperty] string _previewStatus = "";
        [ObservableProperty] string _checkFilesResult = "";
        [ObservableProperty] bool _hasUnsavedChanges;

        public ObservableCollection<string> Problems { get; } = [];

        public ObservableCollection<PortraitEntry> FilteredEntries { get; } = [];
        public PackFile? CurrentFile { get; private set; }

        public bool HasHeadCamera
        {
            get => SelectedEntry?.Head != null;
            set
            {
                if (SelectedEntry == null || value == HasHeadCamera)
                    return;
                SelectedEntry.Head = value ? SelectedEntry.Body.Clone() : null;
            }
        }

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
            _localization = localization;
            DisplayName = localization.Get(EditorNames.LanguageKey(PortraitSettingsEditorPlugin.PortraitSettingsEditor));

            _preview = _sceneObjectViewModelBuilder.CreateAsset("PortraitPreview", true, "Model", Microsoft.Xna.Framework.Color.Black, null);
            SceneObjects.Add(_preview);
        }

        public void LoadFile(PackFile file)
        {
            PortraitSettingsFile document;
            try
            {
                document = PortraitSettingsFile.Parse(file.DataSource.ReadData());
            }
            catch (Exception e)
            {
                _dialogs.ShowExceptionWindow(e, $"Failed to load '{file.Name}' as a portrait settings file.");
                return;
            }

            Document = document;
            Watch(document);
            CurrentFile = file;
            _isUnitsFile = IsUnitsFile(file);
            Problems.Clear();
            CheckFilesResult = "";
            DisplayName = file.Name;
            HasUnsavedChanges = false;
            RefreshEntries();
        }

        public bool CloneEntry(string newArtSetId)
        {
            if (Document == null || SelectedEntry == null)
                return false;

            var id = newArtSetId.Trim();
            if (id.Length == 0)
            {
                _dialogs.ShowDialogBox("The copy needs an art set id, and the one given is empty.", "Clone art set");
                return false;
            }

            if (Document.Entries.Any(x => x.ArtSetId == id))
            {
                _dialogs.ShowDialogBox($"An art set with the id '{id}' already exists.", "Clone art set");
                return false;
            }

            var copy = SelectedEntry.Clone(id);
            Document.Entries.Insert(Document.Entries.IndexOf(SelectedEntry) + 1, copy);
            if (!FilteredEntries.Contains(copy))
                Filter = "";
            SelectedEntry = copy;
            return true;
        }

        [RelayCommand]
        public void DeleteEntry()
        {
            if (Document == null || SelectedEntry == null)
                return;

            Document.Entries.Remove(SelectedEntry);
        }

        [RelayCommand]
        public void AddVariant()
        {
            if (SelectedEntry == null)
                return;

            var variant = new PortraitVariant();
            SelectedEntry.Variants.Add(variant);
            SelectedVariant = variant;
        }

        [RelayCommand]
        public void RemoveVariant()
        {
            if (SelectedEntry == null || SelectedVariant == null)
                return;

            var index = SelectedEntry.Variants.IndexOf(SelectedVariant);
            SelectedEntry.Variants.RemoveAt(index);
            SelectedVariant = SelectedEntry.Variants.Count == 0 ? null : SelectedEntry.Variants[Math.Min(index, SelectedEntry.Variants.Count - 1)];
        }

        public bool Save()
        {
            if (Document == null || CurrentFile == null)
                return false;

            var problem = FindIdProblem(Document);
            if (problem != null)
            {
                _dialogs.ShowDialogBox(problem, "Cannot save");
                return false;
            }

            byte[] bytes;
            try
            {
                bytes = Document.ToBytes();
            }
            catch (InvalidDataException e)
            {
                _dialogs.ShowDialogBox(e.Message, "Cannot save");
                return false;
            }

            try
            {
                var saved = _fileSaveService.Save(_packFileService.GetFullPath(CurrentFile), bytes, prompOnConflict: false);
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

        [RelayCommand]
        void Clone()
        {
            if (SelectedEntry == null)
                return;

            var answer = _dialogs.ShowTextInputDialog(_localization.Get("PortraitSettings.CloneTitle"), SelectedEntry.ArtSetId);
            if (answer != null && answer.Result)
                CloneEntry(answer.Text);
        }

        [RelayCommand]
        public void CheckFiles()
        {
            Problems.Clear();
            foreach (var entry in Document?.Entries ?? [])
            {
                foreach (var variant in entry.Variants)
                {
                    foreach (var path in MissingFiles(variant))
                        Problems.Add($"{entry.ArtSetId} / {variant.Name}: {path} not found");
                }
            }

            CheckFilesResult = Problems.Count == 0 ? "Every model and picture was found." : Problems.Count == 1 ? "1 file was not found." : $"{Problems.Count} files were not found.";
        }

        static string ModelPath(PortraitVariant variant) => $"variantmeshes/variantmeshdefinitions/{variant.Name}.variantmeshdefinition";

        string PicturePath(string path)
        {
            const string portholes = "ui/portraits/portholes/";
            var forward = path.Replace('\\', '/');
            return _isUnitsFile && forward.StartsWith(portholes, StringComparison.OrdinalIgnoreCase) ? "ui/portraits/units/" + forward[portholes.Length..] : forward;
        }

        IEnumerable<string> MissingFiles(PortraitVariant variant)
        {
            if (_packFileService.FindFile(ModelPath(variant)) == null)
                yield return ModelPath(variant);
            foreach (var path in new[] { variant.Png, variant.Mask1, variant.Mask2, variant.Mask3 })
            {
                if (path.Length > 0 && _packFileService.FindFile(PicturePath(path)) == null)
                    yield return PicturePath(path);
            }
        }

        bool IsUnitsFile(PackFile file)
        {
            try
            {
                return _packFileService.GetFullPath(file).Replace('\\', '/').StartsWith("ui/portraits/units/", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }

        void ShowPreview(PortraitVariant? variant, bool reloadModel = true)
        {
            var notes = new List<string>();
            PortraitImage = LoadPackImage(variant?.Png, notes);
            Mask1Image = LoadPackImage(variant?.Mask1, notes);
            Mask2Image = LoadPackImage(variant?.Mask2, notes);
            Mask3Image = LoadPackImage(variant?.Mask3, notes);
            if (reloadModel)
                _modelNote = ShowModel(variant);

            if (variant == null)
            {
                PreviewStatus = "";
                return;
            }

            var lines = MissingFiles(variant).Select(x => $"{x} not found").ToList();
            if (_modelNote != null)
                lines.Insert(0, _modelNote);
            lines.AddRange(notes);
            PreviewStatus = string.Join(Environment.NewLine, lines);
        }

        string? ShowModel(PortraitVariant? variant)
        {
            SceneObjectEditor.RemoveMesh(_preview.Data);
            if (variant == null)
                return null;

            var definition = _packFileService.FindFile(ModelPath(variant));
            if (definition == null)
                return null;

            try
            {
                SceneObjectEditor.SetMesh(_preview.Data, definition);
                var meshes = _preview.Data.ModelNode == null ? [] : SceneNodeHelper.GetChildrenOfType<Rmv2MeshNode>(_preview.Data.ModelNode);
                if (meshes.Count == 0)
                    return $"{ModelPath(variant)} loaded, but no meshes were drawn. Its .wsmodel or .rigid_model_v2 files may be missing from the loaded packs.";

                FocusService.FocusObjects(meshes.Cast<ISelectable>().ToList());
                return null;
            }
            catch (Exception e)
            {
                _logger.Warning(e, "Failed to load the portrait preview model {Path}", ModelPath(variant));
                SceneObjectEditor.RemoveMesh(_preview.Data);
                return $"{ModelPath(variant)} could not be loaded: {e.Message}";
            }
        }

        ImageSource? LoadPackImage(string? path, List<string> notes)
        {
            if (string.IsNullOrEmpty(path))
                return null;

            path = PicturePath(path);
            try
            {
                var file = _packFileService.FindFile(path);
                if (file == null)
                    return null;

                using var stream = new MemoryStream(file.DataSource.ReadData());
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Failed to load portrait picture {Path}", path);
                notes.Add($"{path} could not be decoded as a picture");
                return null;
            }
        }

        static string? FindIdProblem(PortraitSettingsFile document)
        {
            var seen = new HashSet<string>();
            for (var i = 0; i < document.Entries.Count; i++)
            {
                var id = document.Entries[i].ArtSetId;
                if (string.IsNullOrWhiteSpace(id))
                {
                    var after = i == 0 ? "the first one" : $"the one after '{document.Entries[i - 1].ArtSetId}'";
                    return $"Entry {i + 1} ({after}) has an empty art set id, so nothing was saved.";
                }

                if (id != id.Trim())
                    return $"The art set id '{id}' starts or ends with a blank character, such as a space, so nothing was saved.";

                if (!seen.Add(id))
                    return $"More than one entry has the art set id '{id}', so nothing was saved.";
            }

            return null;
        }

        partial void OnFilterChanged(string value) => RefreshEntries();

        partial void OnSelectedVariantChanged(PortraitVariant? value) => ShowPreview(value);

        partial void OnSelectedEntryChanged(PortraitEntry? value)
        {
            SelectedVariant = value?.Variants.FirstOrDefault();
            OnPropertyChanged(nameof(HasHeadCamera));
        }

        void RefreshEntries()
        {
            var filter = Filter.Trim();
            var wanted = (Document?.Entries ?? Enumerable.Empty<PortraitEntry>())
                .Where(x => filter.Length == 0 || x.ArtSetId.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .ToList();
            var kept = wanted.ToHashSet();

            for (var i = FilteredEntries.Count - 1; i >= 0; i--)
            {
                if (!kept.Contains(FilteredEntries[i]))
                    FilteredEntries.RemoveAt(i);
            }

            for (var i = 0; i < wanted.Count; i++)
            {
                if (i >= FilteredEntries.Count || !ReferenceEquals(FilteredEntries[i], wanted[i]))
                    FilteredEntries.Insert(i, wanted[i]);
            }

            if (SelectedEntry != null && !FilteredEntries.Contains(SelectedEntry))
                SelectedEntry = null;
        }

        void Watch(PortraitSettingsFile document)
        {
            document.Entries.CollectionChanged += OnEntriesChanged;
            foreach (var entry in document.Entries)
                Watch(entry);
        }

        void Watch(PortraitEntry entry)
        {
            entry.PropertyChanged += OnEntryChanged;
            entry.Variants.CollectionChanged += OnVariantsChanged;
            entry.Body.PropertyChanged += OnEdited;
            if (entry.Head != null)
                entry.Head.PropertyChanged += OnEdited;
            foreach (var variant in entry.Variants)
                variant.PropertyChanged += OnEdited;
        }

        void OnEdited(object? sender, PropertyChangedEventArgs e)
        {
            HasUnsavedChanges = true;
            if (sender is PortraitVariant variant && ReferenceEquals(variant, SelectedVariant))
                ShowPreview(variant, e.PropertyName == nameof(PortraitVariant.Name));
        }

        void OnEntryChanged(object? sender, PropertyChangedEventArgs e)
        {
            var entry = (PortraitEntry)sender!;
            if (e.PropertyName == nameof(PortraitEntry.Body))
                entry.Body.PropertyChanged += OnEdited;
            else if (e.PropertyName == nameof(PortraitEntry.Head))
            {
                if (entry.Head != null)
                    entry.Head.PropertyChanged += OnEdited;
                if (entry == SelectedEntry)
                    OnPropertyChanged(nameof(HasHeadCamera));
            }

            HasUnsavedChanges = true;
        }

        void OnVariantsChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            foreach (var variant in e.NewItems?.Cast<PortraitVariant>() ?? [])
                variant.PropertyChanged += OnEdited;
            HasUnsavedChanges = true;
        }

        void OnEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            foreach (var entry in e.NewItems?.Cast<PortraitEntry>() ?? [])
                Watch(entry);
            HasUnsavedChanges = true;
            RefreshEntries();
        }
    }
}
