using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using GameWorld.Core.Animation;
using GameWorld.Core.SceneNodes;
using GameWorld.Core.Services;
using Shared.Core.Commands;
using Shared.Core.Events;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.Core.PackFiles.Utility;
using Shared.Core.Services;
using Shared.GameFormats.AnimationPack;
using Shared.Ui.Common;

namespace Editors.Shared.Core.Common.ReferenceModel
{
    public partial class BinAnimationViewModel : ObservableObject
    {
        private readonly SceneObject _sceneObject;
        private readonly SceneObjectEditor _sceneObjectEditor;
        private readonly IPackFileService _pfs;
        private readonly ISkeletonAnimationLookUpHelper _skeletonAnimationLookUpHelper;
        private readonly IUiCommandFactory _uiCommandFactory;
        private readonly IStandardDialogs _standardDialogs;
        private readonly LocalizationManager _localizationManager;

        [ObservableProperty] FilterCollection<IAnimationBinGenericFormat> _fragmentList;
        [ObservableProperty] FilterCollection<AnimationBinEntryGenericFormat> _fragmentSlotList;
        [ObservableProperty] FilterCollection<AnimationReference> _animationList;
        [ObservableProperty] string? _metaDataName;
        [ObservableProperty] string? _metaDataPersistName;
        [ObservableProperty] string? _soundMetaName;
        [ObservableProperty] string? _soundMetaPersistName;
        [ObservableProperty] string? _animationFileName;

        /// <summary>Whether what plays came from a slot. "Any animation" plays with no slot, even while a slot is still picked.</summary>
        public bool PlayingSlot { get; private set; }

        bool _isSettingAnimationFile;
        // Selections AE makes itself (skeleton change, reload) don't ask the scene object first
        bool _isReselecting;

        public BinAnimationViewModel(SceneObjectEditor sceneObjectEditor, IPackFileService pfs, ISkeletonAnimationLookUpHelper skeletonAnimationLookUpHelper, SceneObject sceneObject, IUiCommandFactory uiCommandFactory, IStandardDialogs standardDialogs, LocalizationManager localizationManager)
        {
            _standardDialogs = standardDialogs;
            _localizationManager = localizationManager;
            _sceneObjectEditor = sceneObjectEditor;
            _pfs = pfs;
            _skeletonAnimationLookUpHelper = skeletonAnimationLookUpHelper;
            _sceneObject = sceneObject;
            _uiCommandFactory = uiCommandFactory;

            FragmentList = new FilterCollection<IAnimationBinGenericFormat>(null, (value) => OnFragmentSelected(value, FragmentSlotList, _sceneObject.SkeletonName.Value), CanSelectFragment)
            {
                // Each box's text is the filter: typing to search shouldn't unload the animation
                SearchFilter = (value, rx) => { return rx.Match(value.FullPath).Success; },
                KeepSelectionWhileFiltering = true,
                ItemText = x => x.FullPath,
            };
            // The slot box's text is the filter: typing to search shouldn't unload the animation
            FragmentSlotList = new FilterCollection<AnimationBinEntryGenericFormat>(null, PlaySlot, CanSelectSlot)
            {
                SearchFilter = (value, rx) => { return rx.Match(value.SlotName).Success; },
                KeepSelectionWhileFiltering = true,
                ItemText = x => x.SlotName,
            };
            AnimationList = new FilterCollection<AnimationReference>(null, PlayAnimation, x => _isReselecting || x == null || ReferenceEquals(x, AnimationList.SelectedItem) || _sceneObject.CanReplaceAnimation())
            {
                IsPlainTextFilter = true,
                SearchFilter = (value, rx) => rx.Match(value.AnimationFile).Success
            };

            OnSkeletonChange(_sceneObject.Skeleton);
            _sceneObject.SkeletonChanged += OnSkeletonChange;
        }

        public void PreviewSelectedSlot()
        {
            if (FragmentList.SelectedItem != null)
                _uiCommandFactory.Create<OpenEditorCommand>().Execute(FragmentList.SelectedItem.PackFileReference?.FileName ?? FragmentList.SelectedItem.FullPath);
        }


        // Re-setting the same item (UpdatePossibleValues does) isn't a new pick
        bool CanSelectFragment(IAnimationBinGenericFormat value) =>
            _isReselecting || ReferenceEquals(value, FragmentList.SelectedItem) || _sceneObject.CanReplaceAnimation();

        bool CanSelectSlot(AnimationBinEntryGenericFormat value)
        {
            if (_isReselecting || _isSettingAnimationFile || ReferenceEquals(value, FragmentSlotList.SelectedItem))
                return true;
            var (meta, persistMeta, _, _) = FindMetaFiles(value);
            return _sceneObject.CanReplaceAnimation(meta, persistMeta);
        }

        private void OnSkeletonChange(GameSkeleton newValue)
        {
            _isReselecting = true;
            FragmentList.SelectedItem = null;
            FragmentSlotList.SelectedItem = null;
            AnimationList.SelectedItem = null;
            _isReselecting = false;

            if (newValue == null)
            {
                FragmentList.UpdatePossibleValues(null);
                FragmentSlotList.UpdatePossibleValues(null);
                AnimationList.UpdatePossibleValues(null);
                return;
            }

            var skeletonName = Path.GetFileNameWithoutExtension(_sceneObject.SkeletonName.Value);
            var allPossibleFragments = LoadFragmentsForSkeleton(skeletonName);
            FragmentList.UpdatePossibleValues(allPossibleFragments);
            AnimationList.UpdatePossibleValues(_skeletonAnimationLookUpHelper.CopyAnimationsForSkeleton(skeletonName).OrderBy(x => x.AnimationFile));
        }

        List<IAnimationBinGenericFormat> LoadFragmentsForSkeleton(string skeletonName) => AnimationSets.ForSkeleton(_pfs, skeletonName);

        /// <summary>Reloads the bin list, keeping the selected bin and <paramref name="slot"/> where they're still there.</summary>
        public void ReloadFragments(AnimationBinEntryGenericFormat? slot)
        {
            var selectedBin = FragmentList.SelectedItem?.FullPath;
            if (_sceneObject.Skeleton == null)
                return;

            _isReselecting = true;
            try
            {
                FragmentList.UpdatePossibleValues(LoadFragmentsForSkeleton(Path.GetFileNameWithoutExtension(_sceneObject.SkeletonName.Value)));
                if (selectedBin == null)
                    return;

                FragmentList.SelectedItem = FragmentList.PossibleValues.FirstOrDefault(x => x.FullPath == selectedBin);
                if (FragmentList.SelectedItem != null && slot != null)
                    FragmentSlotList.SelectedItem = FragmentSlotList.PossibleValues.FirstOrDefault(x => x.SlotName == slot.SlotName && x.AnimationFile == slot.AnimationFile);
            }
            finally
            {
                _isReselecting = false;
            }
        }

        void OnFragmentSelected(IAnimationBinGenericFormat value, FilterCollection<AnimationBinEntryGenericFormat> animationSlotsCollection, string skeletonName)
        {
            if (value == null)
            {
                animationSlotsCollection.UpdatePossibleValues(null);
                return;
            }

            var newSkeletonName = value.SkeletonName;
            var existingSkeletonName = Path.GetFileNameWithoutExtension(skeletonName);
            if (newSkeletonName != existingSkeletonName)
            {
                _standardDialogs.ShowDialogBox(string.Format(_localizationManager.Get("AnimationSets.WrongSkeleton"), value.Name, newSkeletonName, existingSkeletonName), _localizationManager.Get("Dialog.ErrorTitle"));
                return;
            }

            // The slot box drops its slot when its list changes, which picking the bin already asked about
            var wasReselecting = _isReselecting;
            _isReselecting = true;
            animationSlotsCollection.UpdatePossibleValues(value.Entries);
            _isReselecting = wasReselecting;
        }

        // An animation picked from the packs, not a slot: clears the slot and its metas, keeps the fragment's persistent ones
        public void SetAnimationFile(PackFile file)
        {
            if (_sceneObject.CanReplaceAnimation(null, _sceneObject.PersistMetaData) == false)
                return;

            _isSettingAnimationFile = true;
            FragmentSlotList.SelectedItem = null;
            _isSettingAnimationFile = false;
            PlayingSlot = false;

            var fullPath = _pfs.GetFullPath(file);
            _sceneObjectEditor.SetAnimation(_sceneObject, file, fullPath);
            SoundMetaName = null;
            _sceneObject.SoundMetaData = null;
            _sceneObjectEditor.SetMetaFile(_sceneObject, null, _sceneObject.PersistMetaData);

            MetaDataName = null;
            ShowAnimationFile(file);
        }

        public void ShowAnimationFile(PackFile file) => AnimationFileName = "[" + _pfs.GetPackFileContainer(file)?.Name + "] " + _pfs.GetFullPath(file);

        // A META picked from the packs, or none, in place of the one the slot names. The animation and slot stay.
        public void SetMetaFile(PackFile? file)
        {
            if (_sceneObject.CanReplaceAnimation(file, _sceneObject.PersistMetaData) == false)
                return;

            _sceneObjectEditor.SetMetaFile(_sceneObject, file, _sceneObject.PersistMetaData);
            MetaDataName = file == null ? null : _pfs.GetFullPath(file);
        }

        // A persistent META picked from the packs, or none, in place of the bin's
        public void SetPersistMetaFile(PackFile? file)
        {
            if (_sceneObject.CanReplaceAnimation(_sceneObject.MetaData, file) == false)
                return;

            _sceneObjectEditor.SetMetaFile(_sceneObject, _sceneObject.MetaData, file);
            MetaDataPersistName = file == null ? null : _pfs.GetFullPath(file);
        }

        /// <summary>Plays any animation made for the model's skeleton, with the .anm.meta beside it when there is one, without picking
        /// a set and a slot first (upstream #263). A set that is picked still gives it its persistent meta.</summary>
        public void PlayAnimation(AnimationReference? animation)
        {
            if (animation == null)
                return;
            var meta = Path.ChangeExtension(animation.AnimationFile, ".anm.meta");
            PlaySlot(new AnimationBinEntryGenericFormat { SlotName = "", AnimationFile = animation.AnimationFile, MetaFile = _pfs.FindFile(meta) != null ? meta : "" });
        }

        /// <summary>Plays a slot's animation and metas on the scene object. Picking a slot calls it; SuperView's Preview calls it with
        /// a copy of the picked slot naming other files, which plays them without writing the set.</summary>
        public void PlaySlot(AnimationBinEntryGenericFormat? value)
        {
            if (_isSettingAnimationFile)
                return;

            PlayingSlot = !string.IsNullOrEmpty(value?.SlotName);
            AnimationReference? animationReference = null;
            if (string.IsNullOrWhiteSpace(value?.AnimationFile) == false)
            {
                // A table can name an .anim no loaded pack has (a mod's, not loaded); the part then plays nothing.
                var file = _pfs.FindFile(value.AnimationFile);
                if (file != null)
                    animationReference = _skeletonAnimationLookUpHelper.FindAnimationRefFromPackFile(file);
            }

            var (meta, persistMeta, persistFullpath, persistRow) = FindMetaFiles(value);

            // The slot's .snd.meta, and the one on the row the persistent meta came from. Set before SetMetaFile, so its one update
            // carries them, and with their names, so a file in no loaded pack can be named.
            SoundMetaName = value?.SoundFile;
            SoundMetaPersistName = persistRow?.SoundFile;
            _sceneObject.SoundMetaData = string.IsNullOrWhiteSpace(SoundMetaName) ? null : _pfs.FindFile(SoundMetaName);
            _sceneObject.PersistSoundMetaData = string.IsNullOrWhiteSpace(SoundMetaPersistName) ? null : _pfs.FindFile(SoundMetaPersistName);

            // The slot shows only the weapon bones it flags (bit N, be_prop_N), as in game: STAND_NO_WEAPON none, a Doomseeker's
            // STAND_IDLE_1 his left flail, the right one replaced by the flail his animated prop swings.
            var weaponBones = value?.WeaponBools ?? 0b111111;
            if (_sceneObject.ModelNode != null)
            {
                foreach (var weapon in SceneNodeHelper.GetChildrenOfType<SlotNode>(_sceneObject.ModelNode))
                {
                    if (weapon.AttachmentBoneName?.StartsWith("be_prop_") == true && int.TryParse(weapon.AttachmentBoneName["be_prop_".Length..], out var bone))
                        weapon.IsVisible = (weaponBones >> bone & 1) == 1;
                }
            }

            _sceneObjectEditor.SetAnimation(_sceneObject, animationReference?.AnimationFile);
            _sceneObjectEditor.SetMetaFile(_sceneObject, meta, persistMeta);

            MetaDataName = value?.MetaFile;
            MetaDataPersistName = persistFullpath;
            if (animationReference != null)
                AnimationFileName = "[" + animationReference?.Container.Name + "] " + animationReference?.AnimationFile;
            else
                AnimationFileName = null;
        }

        // The META a slot names and the persistent one of its bin, with the path the bin gives for the latter
        (PackFile? Meta, PackFile? PersistMeta, string? PersistPath, AnimationBinEntryGenericFormat? PersistRow) FindMetaFiles(AnimationBinEntryGenericFormat? slot)
        {
            PackFile? meta = null;
            PackFile? persistMeta = null;
            string? persistFullpath = null;

            if (string.IsNullOrWhiteSpace(slot?.MetaFile) == false)
                meta = _pfs.FindFile(slot.MetaFile);

            AnimationBinEntryGenericFormat? persistRow = null;
            var persist = FragmentSlotList.PossibleValues.FirstOrDefault(x => x.SlotName == "PERSISTENT_METADATA_ALIVE");
            if (persist != null && string.IsNullOrWhiteSpace(persist.MetaFile) == false)
            {
                persistMeta = _pfs.FindFile(persist.MetaFile);
                persistFullpath = persist.MetaFile;
                persistRow = persist;
            }

            if (persistMeta == null)
            {
                var persistFlying = FragmentSlotList.PossibleValues.FirstOrDefault(x => x.SlotName == "PERSISTENT_METADATA_FLYING");
                if (persistFlying != null && string.IsNullOrWhiteSpace(persistFlying.MetaFile) == false)
                { 
                    persistMeta = _pfs.FindFile(persistFlying.MetaFile);
                    persistFullpath = persistFlying.MetaFile;
                    persistRow = persistFlying;
                }
            }

            return (meta, persistMeta, persistFullpath, persistRow);
        }
    }
}
