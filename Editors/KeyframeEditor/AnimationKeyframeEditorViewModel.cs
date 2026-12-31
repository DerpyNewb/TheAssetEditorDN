using System;
using System.Collections.Generic;
using System.Linq;
using AnimationEditor.AnimationKeyframeEditor;
using Editors.KeyframeEditor.Commands;
using Editors.Shared.Core.Common;
using Editors.Shared.Core.Common.BaseControl;
using Editors.Shared.Core.Common.ReferenceModel;
using GameWorld.Core.Animation;
using GameWorld.Core.Animation.Posing;
using GameWorld.Core.Components.Gizmo;
using GameWorld.Core.Components.Selection;
using GameWorld.Core.Services;
using Microsoft.Xna.Framework;
using Shared.Core.Editors;
using Shared.Core.Events;
using Shared.Core.Misc;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.Core.PackFiles.Utility;
using Shared.Core.Services;
using Shared.GameFormats.Animation;
using Shared.GameFormats.AnimationPack;
using Shared.Ui.Common;
using SkeletonBoneNode = Editors.Shared.Core.Common.ReferenceModel.SkeletonBoneNode;

namespace Editors.KeyframeEditor
{
    public static class KeyframeEditorIds
    {
        public static string Rider => "Rider";
        public static string Mount => "Mount";
    }

    public partial class AnimationKeyframeEditorViewModel : EditorHostBase, ISaveAsEditor, IMultiFileEditor, IUndoRedoEditor, ICopyPasteEditor, IDisposable
    {
        public override Type EditorViewModelType => typeof(EditorView);
        public override EditorId LayoutKey => EditorEnums.AnimationKeyFrame_Editor;
        public override IReadOnlyList<EditorPane> EditorPanes => [new("Keyframes", "AnimationKeyframeEditor.Sheet.Title", typeof(KeyframeSheetView), Sheet, UnderPlayer: true)];
        private readonly IPackFileService _pfs;
        private readonly ISkeletonAnimationLookUpHelper _skeletonAnimationLookUpHelper;
        private GizmoToolbox _gizmoToolbox;
        private InterpolateBetweenPose _interpolateBetweenPose;

        public SelectionComponent SelectionComponent { get => _selectionComponent; private set { _selectionComponent = value; } }
        private SelectionComponent _selectionComponent;

        public GizmoComponent GizmoComponent { get => _gizmoComponent; private set { _gizmoComponent = value; } }
        private GizmoComponent _gizmoComponent;

        public IUiCommandFactory CommandFactory { get => _commandFactory; private set { _commandFactory = value; } }
        private IUiCommandFactory _commandFactory;

        public SelectionManager SelectionManager { get => _selectionManager; private set { _selectionManager = value; } }
        private SelectionManager _selectionManager;

        public CommandManager CommandManager { get => _commandExecutor; private set { _commandExecutor = value; } }
        private CommandManager _commandExecutor;
        private readonly IFileSaveService _packFileSaveService;
        private readonly JointLimitStore _jointLimitStore;
        private SceneObject _newAnimation;
        private readonly IStandardDialogs _dialogs;
        private readonly UnsavedChangesGuard _unsavedChanges;

        public SceneObject Mount { get => _mount; private set { _mount = value; } }
        private SceneObject _mount;

        public SceneObject Rider { get => _rider; private set { _rider = value; } }
        private SceneObject _rider;

        private AnimationClip _originalClip;

        /// <summary>The clip as it was when it was loaded, before any edit.</summary>
        public AnimationClip LoadedClip => _originalClip;

        public GameSkeleton Skeleton { get => _skeleton; private set { _skeleton = value; } }
        private GameSkeleton _skeleton;

        public NotifyAttr<bool> AllowToSelectAnimRoot { get; set; } = new NotifyAttr<bool>(false);
        public NotifyAttr<bool> EnableInverseKinematics { get; set; } = new NotifyAttr<bool>(false);

        public NotifyAttr<bool> PastePosition { get; set; } = new(true);
        public NotifyAttr<bool> PasteRotation { get; set; } = new(true);
        public NotifyAttr<bool> PasteScale { get; set; } = new(true);

        public bool HasUnsavedChanges { get => _hasUnsavedChanges; private set => SetProperty(ref _hasUnsavedChanges, value); }
        private bool _hasUnsavedChanges;

        // The last change on the undo stack when the animation was loaded or saved
        private IAeUndoCommandCommand? _savedMutation;

        public NotifyAttr<bool> AutoSelectPreviousBonesOnFrameChange { get; set; } = new(false);

        public string FramesDurationInSeconds
        {
            get => _txtEditDurationInSeconds;
            set
            {
                SetProperty(ref _txtEditDurationInSeconds, value);
            }
        }
        private string _txtEditDurationInSeconds = "";

        public NotifyAttr<string> SelectedFrameAInterpolation { get; set; } = new("Not set");
        public NotifyAttr<string> SelectedFrameBInterpolation { get; set; } = new("Not set");

        public bool PreviewInterpolation
        {
            get => _previewInterpolation;
            set
            {
                SetProperty(ref _previewInterpolation, value);
            }
        }
        private bool _previewInterpolation;

        public bool InterpolationOnlyOnSelectedBones
        {
            get => _interpolationOnlyOnSelectedBones;
            set
            {
                SetProperty(ref _interpolationOnlyOnSelectedBones, value);
            }
        }
        private bool _interpolationOnlyOnSelectedBones;

        public float InterpolationValue
        {
            get => _interpolationValue;
            set
            {
                SetProperty(ref _interpolationValue, value);
                if (PreviewInterpolation) ApplyInterpolationOnCurrentFrame();
            }
        }
        private float _interpolationValue;


        public FilterCollection<SkeletonBoneNode> ModelBoneListForIKEndBone { get; set; } = new FilterCollection<SkeletonBoneNode>(null);
        public FilterCollection<SkeletonBoneNode> SelectedRiderBone { get; set; }
        public FilterCollection<IAnimationBinGenericFormat> ActiveOutputFragment { get; set; }

        public AnimationKeyframeEditorViewModel(IEditorHostParameters editorHostParameters,
            IPackFileService pfs,
            ISkeletonAnimationLookUpHelper skeletonAnimationLookUpHelper,
            SelectionComponent selectionComponent,
            IUiCommandFactory commandFactory,
            SelectionManager selectionManager,
            GizmoComponent gizmoComponent,
            CommandManager commandExecutor,
            IFileSaveService packFileSaveService,
            JointLimitStore jointLimitStore,
            IEventHub eventHub,
            LocalizationManager localizationManager,
            IStandardDialogs dialogs,
            UnsavedChangesGuard unsavedChanges)
            : base(editorHostParameters)
        {
            DisplayName = "Keyframe Editor";
            _pfs = pfs;
            _jointLimitStore = jointLimitStore;
            _localizationManager = localizationManager;


            _skeletonAnimationLookUpHelper = skeletonAnimationLookUpHelper;
            _selectionComponent = selectionComponent;
            _commandFactory = commandFactory;
            _selectionManager = selectionManager;

            _gizmoComponent = gizmoComponent;
            _commandExecutor = commandExecutor;
            _packFileSaveService = packFileSaveService;
            _dialogs = dialogs;
            _unsavedChanges = unsavedChanges;

            SelectedRiderBone = new FilterCollection<SkeletonBoneNode>(null, (x) => UpdateCanSaveAndPreviewStates());

            ActiveOutputFragment = new FilterCollection<IAnimationBinGenericFormat>(null, OutputAnimationSetSelected);
            ActiveOutputFragment.SearchFilter = (value, rx) => { return rx.Match(value.FullPath).Success; };

            ActiveFragmentSlot = new FilterCollection<AnimationBinEntryGenericFormat>(null, (x) => UpdateCanSaveAndPreviewStates());
            ActiveFragmentSlot.SearchFilter = (value, rx) => { return rx.Match(value.SlotName).Success; };

            Initialize();
            _eventHub = eventHub;
            // Every selection change, on whichever selection state is current: the gizmo toolbox hears only the first one.
            eventHub.Register<SelectionChangedEvent>(this, x => Sheet.BonesPicked(x.NewState));
            eventHub.Register<CommandStackChangedEvent>(this, OnCommandStackChanged);
            eventHub.Register<CommandStackUndoEvent>(this, OnCommandUndone);
        }

        readonly IEventHub _eventHub;
        readonly LocalizationManager _localizationManager;

        // Every edit to the frames is an undoable command. Selecting bones is one too, but not a mutation
        void OnCommandStackChanged(CommandStackChangedEvent e)
        {
            if (e.IsMutation)
                UpdateHasUnsavedChanges();
        }

        void OnCommandUndone(CommandStackUndoEvent e)
        {
            if (e.IsMutation)
                UpdateHasUnsavedChanges();
        }

        // Undoing a change that is in the saved file is a change too; undoing back to the save isn't
        internal void UpdateHasUnsavedChanges() => HasUnsavedChanges = _commandExecutor.LatestMutation != _savedMutation;

        private void MarkAsSaved()
        {
            _savedMutation = _commandExecutor.LatestMutation;
            HasUnsavedChanges = false;
        }

        private void OutputAnimationSetSelected(IAnimationBinGenericFormat newValue)
        {

        }

        public FilterCollection<AnimationBinEntryGenericFormat> ActiveFragmentSlot { get; private set; }

        private SceneObjectViewModel _riderItem;

        private void Initialize()
        {
            var riderItem = _riderItem = _sceneObjectViewModelBuilder.CreateAsset(KeyframeEditorIds.Rider, true, "Rider", Color.Black, null);
            var mountItem = _sceneObjectViewModelBuilder.CreateAsset(KeyframeEditorIds.Mount, true, "Mount", Color.Black, null);
            mountItem.Data.IsSelectable = true;

            var propAsset = SceneObjectEditor.CreateAsset("NewAnim", "New Anim", Color.Red);
            Player.RegisterAsset(propAsset);

            Create(riderItem.Data, mountItem.Data, propAsset);
            SceneObjects.Add(riderItem);
            SceneObjects.Add(mountItem);

            // GizmoToolbox subscribes to the rider's player, so these come after Create
            _gizmoToolbox = new(this);
            EnableInverseKinematics.PropertyChanged += (_, _) => _gizmoToolbox.InverseKinematicsSettingsChanged();
            ModelBoneListForIKEndBone.SelectedItemChanged += _ => _gizmoToolbox.InverseKinematicsSettingsChanged();
            _interpolateBetweenPose = new(this);
            InitializePosing();
        }

        internal void Create(SceneObject rider, SceneObject mount, SceneObject newAnimation)
        {
            _newAnimation = newAnimation;
            _mount = mount;
            _rider = rider;

            _rider.SkeletonChanged += RiderSkeletonChanges;
            _rider.AnimationChanged += TryReGenerateAnimation;
            // Loading another animation replaces the edited clip, so the edits would be lost
            _rider.ConfirmAnimationReplace = (_, _) => _unsavedChanges.MayReplace(this);

            RiderSkeletonChanges(_rider.Skeleton);
            _rider.Player.OnFrameChanged += RiderOnFrameChanged;
        }

        /// <summary>Loads another editor's rider and mount: the mesh (or the skeleton alone), the table, the slot, and the clip
        /// each part is playing. The clip is copied, not reloaded from the slot, because it may be one the other editor made, such
        /// as the Unit Simulator's baked rider.</summary>
        public void LoadRiderAndMount(SceneObjectViewModel rider, SceneObjectViewModel mount)
        {
            CopyPart(rider, SceneObjects.First(x => x.Data == Rider));
            CopyPart(mount, SceneObjects.First(x => x.Data == Mount));
        }

        void CopyPart(SceneObjectViewModel from, SceneObjectViewModel to)
        {
            if (from.Data.MeshFile != null)
                SceneObjectEditor.SetMesh(to.Data, from.Data.MeshFile);
            else if (_pfs.FindFile(from.Data.SkeletonName.Value) is { } skeleton)
                SceneObjectEditor.SetSkeleton(to.Data, skeleton);

            var tables = to.FragAndSlotSelection.FragmentList;
            tables.SelectedItem = tables.PossibleValues.FirstOrDefault(x => x.FullPath == from.FragAndSlotSelection.FragmentList.SelectedItem?.FullPath);
            var slots = to.FragAndSlotSelection.FragmentSlotList;
            slots.SelectedItem = slots.PossibleValues.FirstOrDefault(x => x.SlotName == from.FragAndSlotSelection.FragmentSlotList.SelectedItem?.SlotName);

            if (from.Data.AnimationClip != null)
                SceneObjectEditor.SetAnimationClip(to.Data, from.Data.AnimationClip.Clone(), from.Data.AnimationName.Value);
        }

        private void UpdateCanSaveAndPreviewStates()
        {

        }

        // The tab is named after the animation
        private void ShowOpenFile()
        {
            DisplayName = _rider.AnimationFile?.Name ?? "Keyframe Editor";
            _eventHub.PublishGlobalEvent(new EditorFilesOpenedEvent(this));
        }

        // Only the edited animation: the mesh and the mount are never saved
        public IEnumerable<PackFile> OpenFiles => _rider?.AnimationFile == null ? [] : [_rider.AnimationFile];

        public void ReloadFile(PackFile file, PackFile newFile) => _sceneObjectEditor.SetAnimation(_rider, newFile, _pfs.GetFullPath(newFile));

        private void RiderOnFrameChanged(int currentFrame)
        {
            _sheet?.Refresh();
            if (currentFrame != _bendFrame)
            {
                _bendFrame = currentFrame;
                ResetBend();
            }
        }

        internal void ShowMessage(string key, params object[] args) =>
            _dialogs.ShowDialogBox(string.Format(_localizationManager.Get(key), args), _localizationManager.Get("AnimationKeyframeEditor.Title"));

        internal bool Confirm(string key, params object[] args) =>
            _dialogs.ShowYesNoBox(string.Format(_localizationManager.Get(key), args), _localizationManager.Get("AnimationKeyframeEditor.Title")) == ShowMessageBoxResult.OK;

        // False if there's no animation to edit, after telling the user
        internal bool CheckAnimationLoaded()
        {
            if (_rider.AnimationClip != null)
                return true;
            ShowMessage("AnimationKeyframeEditor.Dialog.NoAnimation");
            return false;
        }

        // False if no bone is selected, after telling the user
        internal bool CheckBonesSelected()
        {
            if (GetSelectedBones() is { Count: > 0 })
                return true;
            ShowMessage("AnimationKeyframeEditor.Dialog.NoBonesSelected");
            return false;
        }

        private void TryReGenerateAnimation(AnimationClip newValue = null)
        {
            if (_newAnimation != null)
                SceneObjectEditor.SetAnimation(_newAnimation, null);

            if (newValue != null)
            {
                _originalClip = newValue.Clone();
                FramesDurationInSeconds = _originalClip.PlayTimeInSec.ToString();
            }

            MarkAsSaved();
            ShowOpenFile();
            _interpolateBetweenPose.Reset();
            _sheet?.ClearSelection();
        }

        private void RiderSkeletonChanges(GameSkeleton newValue)
        {
            if (newValue == null)
            {
                ModelBoneListForIKEndBone.UpdatePossibleValues(null);
            }
            else
            {
                ModelBoneListForIKEndBone.UpdatePossibleValues(SkeletonBoneNodeHelper.CreateFlatSkeletonList(newValue));
                ModelBoneListForIKEndBone.SelectedItem = ModelBoneListForIKEndBone.PossibleValues.FirstOrDefault(x => x.BoneName.ToLower() == "animroot");
            }

            if (newValue == null)
            {
                // ActiveOutputFragment.UpdatePossibleValues(null);
                SelectedRiderBone.UpdatePossibleValues(null);
            }
            else
            {
                SelectedRiderBone.UpdatePossibleValues(SkeletonBoneNodeHelper.CreateFlatSkeletonList(newValue));
            }

            // Try setting using root bone
            SelectedRiderBone.SelectedItem = SelectedRiderBone.PossibleValues.FirstOrDefault(x => string.Equals("root", x.BoneName, StringComparison.OrdinalIgnoreCase));

            // Try setting using hip bone
            if (SelectedRiderBone.SelectedItem == null)
                SelectedRiderBone.SelectedItem = SelectedRiderBone.PossibleValues.FirstOrDefault(x => string.Equals("bn_hips", x.BoneName, StringComparison.OrdinalIgnoreCase));

            _skeleton = newValue;

            // Pins name bones of the old skeleton, and limits are per skeleton.
            ClearPins();
            LoadJointLimits(newValue);
        }

        public List<int> GetSelectedBones() => _gizmoToolbox.PreviousSelectedBones;

        public List<int> GetModifiedBones() => _gizmoToolbox.ModifiedBones;

        public int GetModifiedFrameNr() => _gizmoToolbox.ModifiedFrameNr;

        public void DuplicateFrame()
        {
            if (!CheckAnimationLoaded())
                return;

            Pause();
            var currentFrame = _rider.Player.CurrentFrame;
            _commandFactory.CreateWithBuilder<DuplicateFrameBoneCommand>().Configure(x => x.Configure(_rider.AnimationClip, currentFrame)).BuildAndExecute();
            _selectionComponent.SetBoneSelectionMode();
            _rider.Player.CurrentFrame++;
        }

        public void RemoveFrame()
        {
            if (!CheckAnimationLoaded())
                return;

            Pause();
            var currentFrame = _rider.Player.CurrentFrame;

            if (!Confirm("AnimationKeyframeEditor.Dialog.RemoveFrame", currentFrame))
                return;

            _commandFactory.CreateWithBuilder<DeleteFrameBoneCommand>().Configure(x => x.Configure(_rider.AnimationClip, currentFrame)).BuildAndExecute();
            _selectionComponent.SetBoneSelectionMode();
            _rider.Player.CurrentFrame++;
        }

        public void Pause()
        {
            _rider.Player.Pause();
            _mount.Player.Pause();
        }

        public void EnterSelectMode()
        {
            _gizmoToolbox.SelectMode();
        }

        public void SelectPreviousBones()
        {
            _gizmoToolbox.SelectPreviousBones();
        }

        public void EnterMoveMode()
        {
            _gizmoToolbox.MoveMode();
        }

        public void EnterRotateMode()
        {
            _gizmoToolbox.RotateMode();
        }

        public void EnterScaleMode()
        {
            _gizmoToolbox.ScaleMode();
        }

        public bool CanUndo => _commandExecutor.CanUndo();
        public bool CanRedo => _commandExecutor.CanRedo;
        public string? UndoDescription => _commandExecutor.UndoDescription;
        public string? RedoDescription => _commandExecutor.RedoDescription;
        public void Undo() => UndoPose();
        public void Redo() => RedoPose();

        public bool CanCopy => _rider.AnimationClip != null;
        public bool CanPaste => _rider.AnimationClip != null;
        public void Copy() => Sheet.Copy();
        public void Paste() => Sheet.Paste();

        public void UndoPose() => Step(() => _commandExecutor.Undo());

        public void RedoPose() => Step(_commandExecutor.Redo);

        void Step(Action undoOrRedo)
        {
            Pause();
            var duration = _rider.AnimationClip?.PlayTimeInSec;
            undoOrRedo();
            if (_rider.AnimationClip?.PlayTimeInSec != duration)
                FramesDurationInSeconds = _rider.AnimationClip?.PlayTimeInSec.ToString() ?? "";
            ResetBend();
            _sheet?.Refresh();
        }

        public void ResetPose()
        {
            var currentFrame = _rider.Player.CurrentFrame;
            if (_rider.AnimationClip == null || _originalClip == null)
            {
                ShowMessage("AnimationKeyframeEditor.Dialog.NoAnimation");
                return;
            }
            var maximumFramesOriginal = _originalClip.DynamicFrames.Count;

            if (currentFrame > maximumFramesOriginal - 1)
            {
                ShowMessage("AnimationKeyframeEditor.Dialog.CannotResetNewFrame");
                return;
            }

            Pause();
            var command = _commandFactory.CreateWithBuilder<ResetTransformBoneCommand>().Configure(x => x.Configure(_rider.AnimationClip, _originalClip, currentFrame)).Build();
            _commandExecutor.ExecuteCommand(command);
        }

        public void ResetDuration()
        {
            FramesDurationInSeconds = _originalClip.PlayTimeInSec.ToString();
            SetDuration(_originalClip.PlayTimeInSec);
        }

        public void ApplyDuration()
        {
            var validSeconds = float.TryParse(FramesDurationInSeconds, out var seconds);
            if (!validSeconds)
            {
                ShowMessage("AnimationKeyframeEditor.Dialog.InvalidDuration");
                FramesDurationInSeconds = _rider.AnimationClip.PlayTimeInSec.ToString();
                return;
            }

            SetDuration(seconds);
        }

        private void SetDuration(float seconds)
        {
            if (seconds != _rider.AnimationClip.PlayTimeInSec)
                _commandFactory.CreateWithBuilder<SetDurationCommand>().Configure(x => x.Configure(_rider.AnimationClip, seconds)).BuildAndExecute();
        }

        /// <summary>Pauses on <paramref name="frame"/>, kept inside the clip, with the mount on the same frame.</summary>
        public void GoToFrame(int frame)
        {
            if (_rider.AnimationClip == null)
                return;

            Pause();
            _rider.Player.CurrentFrame = Math.Clamp(frame, 0, _rider.AnimationClip.DynamicFrames.Count - 1);
            if (_mount.AnimationClip != null)
                _mount.Player.CurrentFrame = Math.Clamp(frame, 0, _mount.AnimationClip.DynamicFrames.Count - 1);
            if (AutoSelectPreviousBonesOnFrameChange.Value)
                SelectPreviousBones();
            EnableInterpolationSliderWithinRange();
        }
        /// <summary>Frames A and B, from the Keyframes strip's selection; nulls for none.</summary>
        internal void SetFrameRange(int? first, int? last)
        {
            if (first is not int a || last is not int b || _rider.AnimationClip == null)
            {
                _interpolateBetweenPose.Reset();
                return;
            }
            SelectedFrameAInterpolation.Value = a.ToString();
            _interpolateBetweenPose.SelectFrameA(a);
            SelectedFrameBInterpolation.Value = b.ToString();
            _interpolateBetweenPose.SelectFrameB(b);
        }

        private void EnableInterpolationSliderWithinRange()
        {
            if (!(_rider.Player.CurrentFrame > _interpolateBetweenPose.KeyFrameNrA && _rider.Player.CurrentFrame < _interpolateBetweenPose.KeyFrameNrB))
                ResetInterpolationSlider();
            else
                PreviewInterpolation = true;
        }

        public void ResetInterpolationTool()
        {
            ResetInterpolationSlider();
            InterpolationOnlyOnSelectedBones = false;
            _interpolateBetweenPose.Reset();
        }

        public void ResetInterpolationSlider()
        {
            PreviewInterpolation = false;
            InterpolationValue = 0;
        }

        // The slider interpolates the frame on every step it moves; the step before, from the same drag on the same frame, comes off
        // first, so the frame interpolates from where it started and the drag undoes as one step.
        readonly EditCoalescer _interpolationEdits = new();

        public void ApplyInterpolationOnCurrentFrame()
        {
            if (_interpolationEdits.Continues((_interpolateBetweenPose, _rider.Player.CurrentFrame))
                && _commandExecutor.Peek() is InterpolateFramesBoneCommand or InterpolateFramesSelectedBonesBoneCommand)
                _commandExecutor.Undo(keepForRedo: false);
            _interpolateBetweenPose.ApplySingleFrame();
        }

        public void ApplyInterpolationAcrossFrames()
        {
            _interpolateBetweenPose.ApplyMultipleFrame();
            UpdateHasUnsavedChanges();
        }

        public bool Save() => Save(bytes => _packFileSaveService.SaveOpenFile(_rider.AnimationFile, ".anim", bytes));

        public bool CanSaveAs => _rider.AnimationClip != null;

        public bool SaveAs() => Save(bytes => _packFileSaveService.SaveAs(".anim", bytes));

        private bool Save(Func<byte[], PackFile?> save)
        {
            if (!CheckAnimationLoaded())
                return false;

            var savedFile = save(AnimationFile.ConvertToBytes(_rider.AnimationClip.ConvertToFileFormat(_rider.Skeleton)));
            // Null when the save window is cancelled; the edits are still unsaved
            if (savedFile == null)
                return false;

            _riderItem.OnAnimationSaved(savedFile);
            Player.RefreshAsset(_rider);
            MarkAsSaved();
            ShowOpenFile();
            return true;
        }

        public void Dispose()
        {
            _eventHub.UnRegister(this);
            CancelMeasuring();
            _limitsGeneration++;   // a measure finishing after the editor closes changes nothing

            if (_rider != null)
            {
                _rider.SkeletonChanged -= RiderSkeletonChanges;
                _rider.AnimationChanged -= TryReGenerateAnimation;
                _rider.ConfirmAnimationReplace = null;
                _rider.Player.OnFrameChanged -= RiderOnFrameChanged;
            }
        }
    }
}
