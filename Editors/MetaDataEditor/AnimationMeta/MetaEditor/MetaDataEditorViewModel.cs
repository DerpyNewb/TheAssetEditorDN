using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Editors.AnimationMeta.MetaEditor.Check;
using Editors.AnimationMeta.MetaEditor.Commands;
using Editors.AnimationMeta.MetaEditor.Examples;
using Shared.Core.Editors;
using Shared.Core.Events;
using Shared.Core.PackFiles.Models;
using Shared.GameFormats.AnimationMeta.Parsing;
using Shared.Ui.Common;

namespace Editors.AnimationMeta.Presentation
{
    public partial class MetaDataEditorViewModel : ObservableObject, ISaveAsEditor, IFileEditor, IUndoRedoEditor, ICopyPasteEditor, IDeleteEditor
    {
        private readonly IUiCommandFactory _uiCommandFactory;
        private readonly MetaDataFileParser _metaDataFileParser;
        private readonly IEventHub _eventHub;
        public ParsedMetadataFile? ParsedFile { get; private set; }
        public ParsedMetadataAttribute? SelectedAttribute { get; private set; }

        [ObservableProperty] string _displayName = "Metadata Editor";
        [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SetStartToNowCommand), nameof(SetEndToNowCommand))] MetaDataEntry? _selectedTag;
        [ObservableProperty] ObservableCollection<MetaDataEntry> _tags = [];
        [ObservableProperty] int _metaDataFileVersion;

        // A field marks only its own row, and every add, delete, move and paste rebuilds the rows from the file, so a change made
        // before the last rebuild is kept here. Loading and saving clear it.
        bool _changedBeforeRebuild;

        /// <summary>Tags was rebuilt (load, new, delete, move, paste). Raised once per rebuild; Tags' own
        /// CollectionChanged fires once per tag.</summary>
        public event Action<MetaDataEditorViewModel>? TagsRebuilt;

        /// <summary>False where a host has its own Undo/Redo and picks the file itself (SuperView)</summary>
        [ObservableProperty] bool _isStandalone = true;

        public bool HasUnsavedChanges
        {
            get => _changedBeforeRebuild || Tags.Any(tag => tag.Variables.Any(x => x.IsModified));
            set
            {
                _changedBeforeRebuild = value;
                if (!value)
                    _saved = Snapshot();
                foreach (var tag in Tags)
                {
                    foreach (var variable in tag.Variables)
                        variable.IsModified = false;
                }
                OnPropertyChanged();
            }
        }
        public PackFile CurrentFile { get; set; }

        /// <summary>The clip and skeleton Check meta checks against, which SuperView knows and the standalone editor does not.</summary>
        public Func<MetaCheckScene>? CheckScene { get; set; }

        /// <summary>Save as custom meta, when a save would override someone else's file: SuperView points the slot at the copy. Unset,
        /// the copy is saved where the save dialog says and opened here, as there is no bin to point at it.</summary>
        public Func<bool>? SaveAsCustom { get; set; }

        public MetaDataEditorViewModel(IUiCommandFactory uiCommandFactory, MetaDataFileParser metaDataFileParser, IEventHub eventHub)
        {
            _uiCommandFactory = uiCommandFactory;
            _metaDataFileParser = metaDataFileParser;
            _eventHub = eventHub;
            // An edited field says so on the hub; the tab that shows red while there are unsaved changes hears it from here.
            _eventHub.Register<MetaDataAttributeChangedEvent>(this, _ =>
            {
                Record(("field", SelectedTag == null ? -1 : Tags.IndexOf(SelectedTag)));
                OnPropertyChanged(nameof(HasUnsavedChanges));
            });
        }

        partial void OnSelectedTagChanged(MetaDataEntry? value)
        {
            if(value == null)
            
                SelectedAttribute = null;
            else
                SelectedAttribute = value._input;

            _eventHub.Publish(new SelecteMetaDataAttributeChangedEvent());
        }

        public bool Save() => _uiCommandFactory.Create<SaveCommand>().Save(this);
        public bool CanSaveAs => CurrentFile != null;
        public bool SaveAs() => _uiCommandFactory.Create<SaveCommand>().SaveAs(this);
        public void Close() => _eventHub.UnRegister(this);

        public void LoadFile(PackFile? file)
        {
            if (file == CurrentFile)
                return;

            // Throws before anything changes if it can't be read, so a save can't write the open file's tags over it
            var parsedFile = file == null ? null : _metaDataFileParser.ParseFile(file.DataSource.ReadData());

            CurrentFile = file;
            DisplayName = file == null ? "Metadata Editor" : file.Name;

            ParsedFile = parsedFile;
            if (parsedFile == null)
            {
                SelectedAttribute = null;
                Tags.Clear();
                SelectedTag = null;
            }
            else
            {
                MetaDataFileVersion = parsedFile.Version;
            }

            Tags.Clear();
            UpdateView();
            HasUnsavedChanges = false;
            _undo.Clear();
            _redo.Clear();
            _current = Snapshot();
            _edits.Break();
            NotifyUndoRedo();
            NewActionCommand.NotifyCanExecuteChanged();
            CheckActionCommand.NotifyCanExecuteChanged();
            ExamplesActionCommand.NotifyCanExecuteChanged();
            PasteActionCommand.NotifyCanExecuteChanged();
        }

        /// <summary>Rebuilds the rows from the file, which every caller but LoadFile has just changed: an entry added, deleted, moved
        /// or pasted.</summary>
        public void UpdateView()
        {
            _changedBeforeRebuild = true;
            BuildTags();
            TagsRebuilt?.Invoke(this);
        }

        void BuildTags()
        {
            Tags.Clear();
            if (ParsedFile != null)
            {
                // Descriptions are keyed by the bare tag name; DisplayName carries the version ("EFFECT_11").
                foreach (var metadataEntry in ParsedFile.Attributes)
                {
                    var desc = _metaDataFileParser.GetDatabase().GetDescriptionSafe(metadataEntry.Name);
                    Tags.Add(new MetaDataEntry(metadataEntry, desc, _eventHub, metadataEntry is not ParsedUnknownMetadataAttribute));
                }
            }
            // An add, delete, move or paste: a step of its own.
            Record(new object());
            OnPropertyChanged(nameof(HasUnsavedChanges));
        }

        // Undo and redo hold the file as Save would write it, from before each change. Edits to one tag in one scrub drag, or under
        // a second apart, are one step (EditCoalescer); an add, delete, move or paste is one. SuperView keeps two of these editors
        // on one event hub, so each hears the other's edits: its own file is unchanged by them and records nothing.
        readonly Stack<byte[]> _undo = new();
        readonly Stack<byte[]> _redo = new();
        readonly EditCoalescer _edits = new();
        byte[]? _current;
        byte[]? _saved;
        bool _restoring;

        byte[]? Snapshot()
        {
            if (ParsedFile == null)
                return null;
            try
            {
                return _metaDataFileParser.GenerateBytes(MetaDataFileVersion, ParsedFile);
            }
            catch (Exception)
            {
                return null;
            }
        }

        void Record(object key)
        {
            if (_restoring || _current == null)
                return;
            var now = Snapshot();
            if (now == null || now.AsSpan().SequenceEqual(_current))
                return;
            if (!_edits.Continues(key))
                _undo.Push(_current);
            _redo.Clear();
            _current = now;
            NotifyUndoRedo();
        }

        public bool CanUndo => _undo.Count != 0;
        public bool CanRedo => _redo.Count != 0;

        [RelayCommand(CanExecute = nameof(CanUndo))]
        public void Undo()
        {
            if (_undo.Count == 0 || _current == null)
                return;
            _redo.Push(_current);
            Restore(_undo.Pop());
        }

        [RelayCommand(CanExecute = nameof(CanRedo))]
        public void Redo()
        {
            if (_redo.Count == 0 || _current == null)
                return;
            _undo.Push(_current);
            Restore(_redo.Pop());
        }

        void Restore(byte[] bytes)
        {
            var selected = SelectedTag == null ? -1 : Tags.IndexOf(SelectedTag);
            _restoring = true;
            try
            {
                ParsedFile = _metaDataFileParser.ParseFile(bytes);
                MetaDataFileVersion = ParsedFile.Version;
                UpdateView();
                SelectedTag = selected >= 0 && selected < Tags.Count ? Tags[selected] : null;
                // SuperView draws the tags; it redraws when one changes.
                _eventHub.Publish(new MetaDataAttributeChangedEvent());
            }
            finally
            {
                _restoring = false;
            }
            _current = bytes;
            _edits.Break();
            if (_saved != null && bytes.AsSpan().SequenceEqual(_saved))
                HasUnsavedChanges = false;
            NotifyUndoRedo();
        }

        void NotifyUndoRedo()
        {
            UndoCommand.NotifyCanExecuteChanged();
            RedoCommand.NotifyCanExecuteChanged();
        }

        // After the 3D view moved or turned a tag: its fields show the new values, and, unless the change was
        // cancelled, its position and orientation count as unsaved edits. A drag is one undo step in this editor's own
        // history, recorded when it ends, so Ctrl+Z and the toolbar's undo take back gizmo drags and typed edits in order.
        public void RefreshAttributeValues(ParsedMetadataAttribute source, bool countAsEdit)
        {
            var tag = Tags.FirstOrDefault(x => ReferenceEquals(x._input, source));
            if (tag == null)
                return;

            foreach (var variable in tag.Variables)
            {
                var changed = variable.RefreshFromTarget();
                if (countAsEdit && (changed || variable is VectorAttributeViewModel or OrientationAttributeViewModel))
                    variable.IsModified = true;
            }
            if (countAsEdit)
            {
                Record(new object());
                OnPropertyChanged(nameof(HasUnsavedChanges));
            }
        }

        [RelayCommand] void MoveUpAction() => _uiCommandFactory.Create<MoveEntryCommand>().ExecuteUp(this);
        [RelayCommand] void MoveDownAction() => _uiCommandFactory.Create<MoveEntryCommand>().ExecuteDown(this);
        [RelayCommand] void DeleteAction() => Delete();
        [RelayCommand(CanExecute = nameof(HasFile))] void NewAction() => _uiCommandFactory.Create<NewEntryCommand>(x => x.Configure(this)).Execute();
        [RelayCommand(CanExecute = nameof(HasFile))] void PasteAction() => Paste();
        [RelayCommand] void CopyAction() => Copy();
        bool HasFile() => ParsedFile != null;
        [RelayCommand(CanExecute = nameof(HasFile))] void CheckAction() => _uiCommandFactory.Create<CheckMetaCommand>(x => x.Configure(this)).Execute();
        [RelayCommand(CanExecute = nameof(HasFile))] void ExamplesAction() => _uiCommandFactory.Create<OpenVanillaExamplesCommand>(x => x.Configure(this)).Execute();

        public bool CanCopy => Tags.Any(x => x.IsSelected);
        public bool CanPaste => _uiCommandFactory.Create<CopyPastCommand>().CanPaste(this);
        public bool CanDelete => Tags.Any(x => x.IsSelected);
        public void Copy() => _uiCommandFactory.Create<CopyPastCommand>().ExecuteCopy(this);
        public void Paste() => _uiCommandFactory.Create<CopyPastCommand>().ExecutePaste(this);
        public void Delete() => _uiCommandFactory.Create<DeleteEntryCommand>(x => x.Configure(this)).Execute();
    }
}

