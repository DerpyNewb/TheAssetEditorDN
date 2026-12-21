using System.ComponentModel;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using Editors.AnimationFragmentEditor.AnimationPack.BinGrid;
using Editors.AnimationFragmentEditor.AnimationPack.Commands;
using Editors.AnimationFragmentEditor.AnimationPack.Converters.AnimationBinConverter;
using Editors.AnimationFragmentEditor.AnimationPack.Converters.AnimationBinWh3Converter;
using Editors.AnimationFragmentEditor.AnimationPack.Converters.AnimationFragmentConverter;
using Editors.Shared.Core.Editors.TextEditor;
using GameWorld.Core.Services;
using Shared.ByteParsing;
using Shared.Core.Editors;
using Shared.Core.ErrorHandling;
using Shared.Core.Events;
using Shared.Core.Misc;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Events;
using Shared.Core.PackFiles.Models;
using Shared.Core.PackFiles.Utility;
using Shared.Core.Services;
using Shared.GameFormats.AnimationMeta.Parsing;
using Shared.GameFormats.AnimationPack;
using Shared.GameFormats.AnimationPack.AnimPackFileTypes;
using Shared.GameFormats.AnimationPack.AnimPackFileTypes.Wh3;
using Shared.Ui.Common;

namespace Editors.AnimationFragmentEditor.AnimationPack
{
    public partial class AnimPackViewModel : NotifyPropertyChangedImpl, ISaveAsEditor, IFileEditor, IUndoRedoEditor, ICopyPasteEditor
    {
        private readonly ILogger _logger = Logging.Create<AnimPackViewModel>();
        private readonly IUiCommandFactory _uiCommandFactory;
        private readonly IPackFileService _pfs;
        private readonly ISkeletonAnimationLookUpHelper _skeletonAnimationLookUpHelper;
        private ITextConverter? _activeConverter;
        private readonly IFileSaveService _packFileSaveService;
        private readonly MetaDataFileParser _metaDataFileParser;
        private readonly IPackFileDialogs _packFileDialogs;
        private readonly LocalizationManager _localizationManager;

        string _displayName = "Animation Pack Editor";
        public string DisplayName { get => _displayName; set => SetAndNotify(ref _displayName, value); }

        PackFile _packFile;
        private bool HasOpenAnimPack => _packFile != null;

        public FilterCollection<IAnimationPackFile> AnimationPackItems { get; set; }

        SimpleTextEditorViewModel _selectedItemViewModel;
        public SimpleTextEditorViewModel SelectedItemViewModel
        {
            get => _selectedItemViewModel;
            set
            {
                if (_selectedItemViewModel != null)
                    _selectedItemViewModel.PropertyChanged -= OnTextChanged;
                SetAndNotify(ref _selectedItemViewModel, value);
                value.PropertyChanged += OnTextChanged;
                NotifyPropertyChanged(nameof(HasUnsavedChanges));
            }
        }

        void OnTextChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SimpleTextEditorViewModel.HasUnsavedChanges))
                NotifyPropertyChanged(nameof(HasUnsavedChanges));
        }

        // A WH3 battle table also gets the grid, shown instead of the text unless ShowAsXml. The text editor is still built for it, so
        // the XML view is one toggle away and shows the same bytes.
        BinGridViewModel? _binGrid;
        public BinGridViewModel? BinGrid
        {
            get => _binGrid;
            private set
            {
                SetAndNotify(ref _binGrid, value);
                NotifyPropertyChanged(nameof(ShowGrid));
            }
        }

        /// <summary>The grid in the right pane, rather than the text editor.</summary>
        public bool ShowGrid => BinGrid != null && !ShowAsXml;

        /// <summary>The grid's slot picker: the slot names the table has, in; the one picked, or null, out. The view sets the window.</summary>
        public Func<IReadOnlyCollection<string>, string?> PickSlot { get; set; } = _ => null;

        readonly IStandardDialogs _dialogs;
        readonly IEventHub _eventHub;

        public AnimPackViewModel(IUiCommandFactory uiCommandFactory,
            IPackFileService pfs,
            ISkeletonAnimationLookUpHelper skeletonAnimationLookUpHelper,
            IFileSaveService packFileSaveService,
            MetaDataFileParser metaDataFileParser,
            IStandardDialogs dialogs,
            IPackFileDialogs packFileDialogs,
            IEventHub eventHub,
            LocalizationManager localizationManager)
        {
            _packFileDialogs = packFileDialogs;
            _localizationManager = localizationManager;
            _eventHub = eventHub;
            eventHub.Register<PackFileContainerFilesUpdatedEvent>(this, x => OnSavedElsewhere(x.Container, x.ChangedFiles));
            eventHub.Register<PackFileContainerFilesAddedEvent>(this, x => OnSavedElsewhere(x.Container, x.AddedFiles));
            _uiCommandFactory = uiCommandFactory;
            _pfs = pfs;
            _skeletonAnimationLookUpHelper = skeletonAnimationLookUpHelper;
            _packFileSaveService = packFileSaveService;
            _metaDataFileParser = metaDataFileParser;
            _dialogs = dialogs;
            AnimationPackItems = new FilterCollection<IAnimationPackFile>(new List<IAnimationPackFile>(), OnItemSelected, BeforeItemSelected)
            {
                SearchFilter = (value, rx) => { return rx.Match(value.FileName).Success; }
            };
            OnItemSelected(null);
        }

        [RelayCommand] private void RenameAction() => _uiCommandFactory.Create<RenameSelectedFileCommand>(x => x.Configure(this)).Execute();
        [RelayCommand] private void RemoveAction() => _uiCommandFactory.Create<RemoveSelectedFileCommand>(x => x.Configure(this)).Execute();
        private bool HasSelectedFile => AnimationPackItems.SelectedItem != null;
        [RelayCommand(CanExecute = nameof(HasSelectedFile))] private void CopyFullPathAction() => Clipboard.SetText(AnimationPackItems.SelectedItem.FileName);
        [RelayCommand(CanExecute = nameof(HasOpenAnimPack))] private void CreateEmptyWarhammer3AnimSetFileAction() => _uiCommandFactory.Create<CreateEmptyWarhammer3AnimSetFileCommand>(x => x.Configure(this)).Execute();
        [RelayCommand] private void ExportAnimationSlotsWh3Action() => _uiCommandFactory.Create<ExportAnimationSlotCommand>().Warhammer3();
        [RelayCommand] private void ExportAnimationSlotsWh2Action() => _uiCommandFactory.Create<ExportAnimationSlotCommand>().Warhammer2();

        public void UndoAction() => Step(_undo, _redo, x => x.Undo);
        public void RedoAction() => Step(_redo, _undo, x => x.Redo);

        // Each change to the pack's list or an entry, as its own inverse: the pack can hold thousands of tables, too many to copy
        // for every step. A change to the text not yet applied has the text editor's own undo.
        readonly Stack<(Action Undo, Action Redo)> _undo = new();
        readonly Stack<(Action Undo, Action Redo)> _redo = new();

        // The Edit menu's Undo and Redo. As Ctrl+Z in the text box does, the typing in the text shown goes first.
        public bool CanUndo => CanUndoTyping || _undo.Count != 0;
        public bool CanRedo => CanRedoTyping || _redo.Count != 0;
        private bool CanUndoTyping => !ShowGrid && SelectedItemViewModel.TextEditor?.CanUndo == true;
        private bool CanRedoTyping => !ShowGrid && SelectedItemViewModel.TextEditor?.CanRedo == true;

        public void Undo()
        {
            if (CanUndoTyping)
                SelectedItemViewModel.TextEditor.Undo();
            else
                UndoAction();
        }

        public void Redo()
        {
            if (CanRedoTyping)
                SelectedItemViewModel.TextEditor.Redo();
            else
                RedoAction();
        }

        private bool IsShowingText => !ShowGrid && SelectedItemViewModel.TextEditor != null && !SelectedItemViewModel.IsReadOnly;
        public bool CanCopy => IsShowingText;
        public bool CanPaste => IsShowingText;

        public void Copy() => SelectedItemViewModel.TextEditor.Copy();

        public void Paste() => SelectedItemViewModel.TextEditor.Paste();

        /// <summary>A change made to the pack, recorded for undo. The pack has unsaved changes from here.</summary>
        public void Changed(Action undo, Action redo)
        {
            _undo.Push((undo, redo));
            _redo.Clear();
            HasUnsavedChanges = true;
        }

        void Step(Stack<(Action Undo, Action Redo)> from, Stack<(Action Undo, Action Redo)> to, Func<(Action Undo, Action Redo), Action> pick)
        {
            if (!from.TryPop(out var step))
                return;
            pick(step)();
            to.Push(step);
            HasUnsavedChanges = true;
            AnimationPackItems.RefreshFilter();
        }

        // The entry again, when it is the one shown, after an undo or redo changed it under the editor. A grid is reloaded rather
        // than built anew, so it keeps its place.
        void ShowAgain(IAnimationPackFile file)
        {
            if (AnimationPackItems.SelectedItem != file)
                return;
            if (BinGrid?.Table == file)
            {
                ShowText(file);
                BinGrid.Reload();
            }
            else
            {
                OnItemSelected(file);
            }
        }

        void ShowText(IAnimationPackFile file)
        {
            SelectedItemViewModel.Text = _activeConverter!.GetText(file.ToByteArray());
            SelectedItemViewModel.ResetChangeLog();
        }

        /// <summary>One edit to a table, from the grid: one undo step, and none at all when the table's bytes did not change.</summary>
        public void EditTable(AnimationBinWh3 table, Action<AnimationBinWh3> change)
        {
            var before = table.ToByteArray();
            change(table);
            var after = table.ToByteArray();
            if (before.AsSpan().SequenceEqual(after))
                return;
            table.IsChanged.Value = true;
            Changed(() => { table.CreateFromBytes(before); ShowAgain(table); }, () => { table.CreateFromBytes(after); ShowAgain(table); });
        }

        bool _showAsXml;
        /// <summary>A WH3 table shown as its XML instead of the grid. Back to the grid with text edits not yet applied asks to apply
        /// them; a refused apply stays in the text.</summary>
        public bool ShowAsXml
        {
            get => _showAsXml;
            set
            {
                if (value == _showAsXml)
                    return;
                if (BinGrid != null)
                {
                    if (value)
                    {
                        ShowText(BinGrid.Table);
                    }
                    else if (SelectedItemViewModel.HasUnsavedChanges)
                    {
                        if (_dialogs.ShowYesNoBox("Apply the text edits to the table first?", "Show grid") != ShowMessageBoxResult.OK)
                            ShowText(BinGrid.Table);
                        else if (!SaveActiveFile())
                        {
                            NotifyPropertyChanged();
                            return;
                        }
                    }
                }
                SetAndNotify(ref _showAsXml, value);
                NotifyPropertyChanged(nameof(ShowGrid));
                if (!value)
                    BinGrid?.Reload();
            }
        }

        // Text typed in the file being left goes into it, as one undo step. Text that can't go in stays, unless the user drops it.
        bool BeforeItemSelected(IAnimationPackFile item) =>
            !SelectedItemViewModel.HasUnsavedChanges || SaveActiveFile() ||
            _dialogs.ShowYesNoBox(_localizationManager.Get("AnimPackEditor.LoseTypedText"), _localizationManager.Get("EditorManager.UnsavedChangesTitle")) == ShowMessageBoxResult.OK;

        // Null when the file can't be shown, as saving a blank text would lose what is in it
        string? GetText(ITextConverter converter, IAnimationPackFile file)
        {
            try
            {
                return converter.GetText(file.ToByteArray());
            }
            catch (Exception e)
            {
                _logger.Here().Error(e, $"Unable to show {file.FileName} as text");
                _dialogs.ShowDialogBox(string.Format(_localizationManager.Get("Dialog.UnableToOpenFile"), e.Message), _localizationManager.Get("Dialog.ErrorTitle"));
                return null;
            }
        }

        ITextConverter? CreateConverter(IAnimationPackFile? file, ErrorList problems) => file switch
        {
            AnimationFragmentFile fragment => new AnimationFragmentFileToXmlConverter(_skeletonAnimationLookUpHelper, fragment.Game, problems),
            AnimationBin => new AnimationBinFileToXmlConverter(),
            AnimationBinWh3 => new AnimationBinWh3FileToXmlConverter(_skeletonAnimationLookUpHelper, _metaDataFileParser, CurrentFile, problems),
            _ => null,
        };

        void OnItemSelected(IAnimationPackFile? seletedFile)
        {
            _activeConverter = CreateConverter(seletedFile, new ErrorList());
            var text = _activeConverter == null || seletedFile.IsUnknownFile ? null : GetText(_activeConverter, seletedFile);

            SelectedItemViewModel = new SimpleTextEditorViewModel { IsReadOnly = text == null, Text = text ?? "" };
            SelectedItemViewModel.ResetChangeLog();
            SelectedItemViewModel.TextEditor?.ShowLineNumbers(true);
            SelectedItemViewModel.TextEditor?.SetSyntaxHighlighting(text == null ? "XML" : _activeConverter.GetSyntaxType());
            CopyFullPathActionCommand.NotifyCanExecuteChanged();

            BinGrid = seletedFile is AnimationBinWh3 { TableVersion: 4, IsUnknownFile: false } table ? CreateGrid(table) : null;
        }

        BinGridViewModel CreateGrid(AnimationBinWh3 table)
        {
            var otherBins = AnimationPackItems.PossibleValues.OfType<AnimationBinWh3>().Where(x => x != table && x.TableVersion == 4).Select(x => x.Name).ToList();
            var grid = new BinGridViewModel(table, EditTable, Checks(), _dialogs, _packFileDialogs, _uiCommandFactory, _pfs, _skeletonAnimationLookUpHelper, otherBins, slots => PickSlot(slots));
            grid.StartDeepChecks();
            return grid;
        }

        BinTableChecks Checks() => new(_pfs, _skeletonAnimationLookUpHelper, _metaDataFileParser, _packFile);
        public void Close() => _eventHub.UnRegister(this);
        // Text typed in the selected file but not yet applied counts too, so closing or reloading asks first
        private bool _hasUnsavedPackChanges;
        public bool HasUnsavedChanges
        {
            get => _hasUnsavedPackChanges || SelectedItemViewModel.HasUnsavedChanges;
            set
            {
                _hasUnsavedPackChanges = value;
                NotifyPropertyChanged();
            }
        }

        // The editor writes its whole copy of the animpack back on save, so a table another editor saved into the same file since,
        // SuperView's slot grid say, would be undone. Unedited, the editor reads the file again; edited, its save asks first. Its own
        // save raises the event too, while it still has the edits, so the flag is set and the save clears it.
        bool _savedElsewhere;

        void OnSavedElsewhere(IPackFileContainer container, List<PackFile> files)
        {
            if (_packFile == null)
                return;
            static string Key(string path) => path.Replace('\\', '/').ToLowerInvariant();
            var path = Key(_pfs.GetFullPath(_packFile));
            var file = files.FirstOrDefault(x => Key(_pfs.GetFullPath(x, container)) == path);
            if (file == null)
                return;
            if (HasUnsavedChanges)
            {
                _savedElsewhere = true;
                return;
            }
            var shown = AnimationPackItems.SelectedItem?.FileName;
            LoadFile(file);
            if (shown != null)
                AnimationPackItems.SelectedItem = AnimationPackItems.PossibleValues.FirstOrDefault(x => x.FileName == shown);
        }

        public PackFile CurrentFile => _packFile;

        /// <summary>The text typed in the selected file, into the file itself, as one undo step. False when the text has an error,
        /// which is shown.</summary>
        public bool SaveActiveFile()
        {
            var seletedFile = AnimationPackItems.SelectedItem;
            var problems = new ErrorList();
            var converter = CreateConverter(seletedFile, problems);
            if (!HasOpenAnimPack || converter == null)
                return false;

            var bytes = converter.ToBytes(SelectedItemViewModel.Text, seletedFile.FileName, _pfs, out var error);
            if (problems.HasData)
                _dialogs.ShowErrorViewDialog("Errors", problems, false);

            if (bytes == null || error != null)
            {
                SelectedItemViewModel.TextEditor?.HightLightText(error.ErrorLineNumber, error.ErrorPosition, error.ErrorLength);
                _dialogs.ShowDialogBox(string.Format(_localizationManager.Get("AnimPackEditor.TextError"), seletedFile.FileName, error.Text), _localizationManager.Get("Dialog.ErrorTitle"));
                return false;
            }

            var before = seletedFile.ToByteArray();
            seletedFile.CreateFromBytes(bytes);
            seletedFile.IsChanged.Value = true;

            SelectedItemViewModel.ResetChangeLog();
            Changed(() => { seletedFile.CreateFromBytes(before); ShowAgain(seletedFile); }, () => { seletedFile.CreateFromBytes(bytes); ShowAgain(seletedFile); });

            return true;
        }

        public bool Save() => Save(bytes => _packFileSaveService.SaveOpenFile(_packFile, ".animpack", bytes), true);

        public bool CanSaveAs => HasOpenAnimPack;

        public bool SaveAs() => Save(bytes => _packFileSaveService.SaveAs(".animpack", bytes), false);

        bool Save(Func<byte[], PackFile?> save, bool writesOverOpenFile)
        {
            if (!HasOpenAnimPack)
                return false;

            if (SelectedItemViewModel.HasUnsavedChanges && !SaveActiveFile())
                return false;

            // The grid writes every edit, so a hard error is caught here rather than on an Apply. Only the tables edited since the
            // last save are checked: one that already failed, a skeleton from a pack not loaded say, does not hold up the rest.
            var checks = Checks();
            var problems = AnimationPackItems.PossibleValues.OfType<AnimationBinWh3>().Where(x => x.IsChanged.Value && x.TableVersion == 4)
                .SelectMany(table => checks.Header(table, table.FileName).Where(x => x.IsError).Select(x => $"{table.FileName}: {x.Message}"))
                .ToList();
            if (problems.Count != 0 && _dialogs.ShowYesNoBox(string.Join("\n", problems) + "\n\nSave anyway?", "Save") != ShowMessageBoxResult.OK)
                return false;
            if (writesOverOpenFile && _savedElsewhere && _dialogs.ShowYesNoBox($"Another editor saved {DisplayName} after it was opened here, SuperView's slot grid perhaps. " +
                    "Saving writes this editor's copy over that change.\n\nSave anyway?", "Save") != ShowMessageBoxResult.OK)
                return false;

            var newAnimPack = new AnimationPackFileDatabase(_pfs.TryGetFullPath(_packFile) ?? _packFile.Name);

            foreach (var file in AnimationPackItems.PossibleValues)
                newAnimPack.AddFile(file);

            var result = save(AnimationPackSerializer.ConvertToBytes(newAnimPack));
            if (result == null)
                return false;

            _packFile = result;
            DisplayName = result.Name;
            HasUnsavedChanges = false;
            _savedElsewhere = false;
            foreach (var file in AnimationPackItems.PossibleValues)
                file.IsChanged.Value = false;
            return true;
        }


        public void LoadFile(PackFile file)
        {
            // Throws before anything changes if it can't be read, so a save can't write the open AnimPack over it
            var animPack = AnimationPackSerializer.Load(file, _pfs);
            var itemNames = animPack.Files.ToList();

            SelectedItemViewModel.ResetChangeLog();
            AnimationPackItems.SelectedItem = null;
            _packFile = file;
            AnimationPackItems.UpdatePossibleValues(itemNames);
            DisplayName = file.Name;
            HasUnsavedChanges = false;
            _undo.Clear();
            _redo.Clear();
            CreateEmptyWarhammer3AnimSetFileActionCommand.NotifyCanExecuteChanged();
        }
    }
}
