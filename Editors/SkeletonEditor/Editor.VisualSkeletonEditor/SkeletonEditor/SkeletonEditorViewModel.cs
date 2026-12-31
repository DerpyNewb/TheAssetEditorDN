using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using Editors.Shared.Core.Common;
using Editors.Shared.Core.Common.BaseControl;
using Editors.Shared.Core.Common.ReferenceModel;
using GameWorld.Core.Animation;
using GameWorld.Core.Components.Selection;
using Microsoft.Xna.Framework;
using Shared.Core.Editors;
using Shared.Core.Misc;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.Core.PackFiles.Utility;
using Shared.Core.Services;
using Shared.GameFormats.Animation;
using Shared.Ui.BaseDialogs.MathViews;
using Shared.Ui.Common;

namespace Editor.VisualSkeletonEditor.SkeletonEditor
{
    public partial class SkeletonEditorViewModel : EditorHostBase, IFileEditor, ISaveAsEditor, IUndoRedoEditor, ICopyPasteEditor, IDeleteEditor
    {
        SceneObject _techSkeletonNode;

        private readonly IPackFileService _packFileService;
        private readonly CopyPasteManager _copyPasteManager;
        private readonly IStandardDialogs _packFileUiProvider;
        private readonly IPackFileDialogs _packFileDialogs;
        private readonly IFileSaveService _packFileSaveService;

        [ObservableProperty] string _skeletonName = "";
        [ObservableProperty] string _refMeshName = "";
        [ObservableProperty] string _sourceSkeletonName = "";
        [ObservableProperty] bool _showBonesAsWorldTransform  = true;
        [ObservableProperty] ObservableCollection<SkeletonBoneNode> _bones = new();
        [ObservableProperty] SkeletonBoneNode? _selectedBone = null;
        [ObservableProperty] bool _isTechSkeleton = false;
        [ObservableProperty] float _boneVisualScale = 1.5f;
        [ObservableProperty] float _boneScale = 1;
        [ObservableProperty] Vector3ViewModel _selectedBoneRotationOffset;
        [ObservableProperty] Vector3ViewModel _selectedBoneTranslationOffset;
        [ObservableProperty] string _selectedBoneName;
        [ObservableProperty] bool _showSkeleton = true;
        [ObservableProperty] bool _showRefMesh = true;
        /// <summary>The bones the selected one can move under: none, or any bone listed before it.</summary>
        [ObservableProperty] ObservableCollection<ParentChoice> _parentChoices = new();
        [ObservableProperty] ParentChoice? _selectedBoneParent;
        bool _showingParent;
        [ObservableProperty] bool _showSelectedBoneAxes = true;

        // Set by every edit of the skeleton and cleared by loading or saving it, so the tab, closing it, and a reload
        // after another program changed the file know whether there are edits that would be lost
        [ObservableProperty] bool _hasUnsavedChanges;

        public record ParentChoice(int Index, string Name)
        {
            public override string ToString() => Index < 0 ? "(no parent)" : $"{Index}: {Name}";
        }

        // The skeleton as it was before each edit, and after each undo for redo. A run of edits to one value of one bone (a drag, a
        // name typed) is one step.
        readonly Stack<(GameSkeleton Skeleton, int Bone)> _undo = new();
        readonly Stack<(GameSkeleton Skeleton, int Bone)> _redo = new();
        readonly EditCoalescer _coalescer = new();
        bool _restoring;
        private readonly LocalizationManager _localizationManager;

        public override Type EditorViewModelType => typeof(EditorView);
        public override global::Shared.Core.Editors.EditorId LayoutKey => global::Shared.Core.Editors.EditorEnums.VisualSkeletonEditor;

        public SkeletonEditorViewModel(
            IPackFileService pfs,
            CopyPasteManager copyPasteManager,
            IEditorHostParameters editorHostParameters,
            IStandardDialogs packFileUiProvider,
            IPackFileDialogs packFileDialogs,
            IFileSaveService packFileSaveService,
            LocalizationManager localizationManager,
            SkeletonBoneHandle handle,
            SelectionComponent selection)
            : base(editorHostParameters)
        {
            _localizationManager = localizationManager;
            DisplayName = "Skeleton Editor";

            _packFileService = pfs;
            _copyPasteManager = copyPasteManager;
            _packFileUiProvider = packFileUiProvider;
            _packFileDialogs = packFileDialogs;
            _packFileSaveService = packFileSaveService;
            Handle = handle;
            _selection = selection;
            _selectedBoneRotationOffset = new Vector3ViewModel(0, 0, 0, x=> HandleTranslationChanged());
            _selectedBoneTranslationOffset = new Vector3ViewModel(0, 0, 0, x => HandleTranslationChanged());

            Initialize();
        }

        void Initialize()
        {
            var assetNode = _sceneObjectViewModelBuilder.CreateAsset("Skeleton", false, "SkeletonNode", Color.Black, null);
            assetNode.IsControlVisible = false;
            _techSkeletonNode = assetNode.Data;

            SceneObjects.Add(assetNode);

            _techSkeletonNode.SkeletonSceneNode.ShowSelectedBoneAxes = ShowSelectedBoneAxes;

            // The view: a click on a bone picks it, and a drag of the handle moves or turns the selected bone, as one undo step.
            GameWorld.AddComponent(Handle);
            Handle.Follow(() => _techSkeletonNode, () => SelectedBone?.BoneIndex ?? -1);
            Handle.Changing += () => BeforeEdit(null);
            Handle.Changed += () => RefreshBoneInformation(SelectedBone);
            _selection.ClickHandler = PickBone;
        }

        /// <summary>The move or rotate handle on the selected bone, and the click that picks a bone in the view.</summary>
        public SkeletonBoneHandle Handle { get; }
        readonly SelectionComponent _selection;

        // Every click is the editor's: nothing else in this view is selectable. One near no bone keeps the selection.
        bool PickBone(Vector2 click)
        {
            var bone = Handle.BoneAt(click);
            if (bone >= 0)
                SelectedBone = Find(Bones, bone);
            return true;
        }

        partial void OnShowBonesAsWorldTransformChanged(bool value) => RefreshBoneInformation(SelectedBone);
        partial void OnSelectedBoneChanged(SkeletonBoneNode? value)
        {
            RefreshBoneInformation(value);
            if (value != null)
                value.IsSelected = true;   // the tree shows a bone picked in the view, or by an undo
        }
        partial void OnShowSelectedBoneAxesChanged(bool value) => _techSkeletonNode.SkeletonSceneNode.ShowSelectedBoneAxes = value;
        partial void OnIsTechSkeletonChanged(bool value) => SetTechSkeletonTransform(value);
        partial void OnBoneVisualScaleChanged(float value) => _techSkeletonNode?.SelectedBoneScale(value);
        partial void OnBoneScaleChanged(float value)
        {
            BeforeEdit(nameof(BoneScale));
            BoneTransformHandler.Scale(SelectedBone, _techSkeletonNode.Skeleton, (float)BoneScale);
        }
        partial void OnSelectedBoneNameChanged(string value) => UpdateSelectedBoneName(value);
        partial void OnSelectedBoneParentChanged(ParentChoice? value) => SetSelectedBoneParent(value);
        partial void OnShowSkeletonChanged(bool value) => _techSkeletonNode.ShowSkeleton.Value = value;
        partial void OnShowRefMeshChanged(bool value) => _techSkeletonNode.ShowMesh.Value = value;
        partial void OnSourceSkeletonNameChanged(string value) => HasUnsavedChanges = true;
        partial void OnSkeletonNameChanged(string value) => HasUnsavedChanges = true;


        public PackFile CurrentFile { get; private set; }

        // Loads the given file itself, not whatever a lookup of its path finds first, so a reload after another
        // program changed it shows that file
        public void LoadFile(PackFile file)
        {
            // Throws before anything changes if it can't be read, so a save can't write the open skeleton over it
            _ = new GameSkeleton(AnimationFile.Create(file), null);

            var skeletonPath = _packFileService.GetFullPath(file);
            CurrentFile = file;
            DisplayName = Path.GetFileName(skeletonPath);

            SelectedBone = null;
            SkeletonName = skeletonPath;
            _techSkeletonNode.SkeletonName.Value = ""; // SetSkeleton skips the path it has, and the file may be the open one again
            SceneObjectEditor.SetSkeleton(_techSkeletonNode, file);
            RefreshBoneList();
            _undo.Clear();
            _redo.Clear();
            IsTechSkeleton = skeletonPath.ToLower().Contains("tech");
            SourceSkeletonName = _techSkeletonNode.Skeleton.SkeletonName;
            HasUnsavedChanges = false;
        }

        void RefreshBoneList(int boneToSelect = -1)
        {
            Bones.Clear();
            if (_techSkeletonNode?.Skeleton == null)
                return;

            var bones = SkeletonBoneNodeHelper.CreateBoneOverview(_techSkeletonNode.Skeleton);
            foreach (var bone in bones)
                Bones.Add(bone);

            // The list is a tree, roots first, so a bone is found by its index rather than at it.
            SelectedBone = boneToSelect >= 0 ? Find(Bones, boneToSelect) : null;
        }

        static SkeletonBoneNode? Find(IEnumerable<SkeletonBoneNode> bones, int boneIndex) =>
            bones.Select(x => x.BoneIndex == boneIndex ? x : Find(x.Children, boneIndex)).FirstOrDefault(x => x != null);

        void RefreshBoneInformation(SkeletonBoneNode selectedBone)
        {
            SelectedBoneRotationOffset.DisableCallbacks = true;
            SelectedBoneTranslationOffset.DisableCallbacks = true;

            if (selectedBone == null)
            {
                SelectedBoneName = "";
                _techSkeletonNode?.SelectedBoneIndex(-1);
                SelectedBoneRotationOffset.Clear();
                SelectedBoneTranslationOffset.Clear();
            }
            else
            {
                var boneIndex = selectedBone.BoneIndex;
                var position = _techSkeletonNode.Skeleton.Translation[boneIndex];
                var rotation = _techSkeletonNode.Skeleton.Rotation[boneIndex];
                if (ShowBonesAsWorldTransform)
                {
                    var worldMatrix = _techSkeletonNode.Skeleton.GetWorldTransform(boneIndex);
                    worldMatrix.Decompose(out _, out rotation, out position);
                }

                var eulerRotation = MathUtil.QuaternionToEulerDegree(rotation);

                SelectedBoneName = SelectedBone.BoneName;
                _techSkeletonNode.SelectedBoneIndex(boneIndex);
                SelectedBoneRotationOffset.Set(eulerRotation);
                SelectedBoneTranslationOffset.Set(position);
            }

            SelectedBoneRotationOffset.DisableCallbacks = false;
            SelectedBoneTranslationOffset.DisableCallbacks = false;
            ShowParent(selectedBone);
        }

        void ShowParent(SkeletonBoneNode? selectedBone)
        {
            _showingParent = true;
            ParentChoices.Clear();
            var skeleton = _techSkeletonNode?.Skeleton;
            if (selectedBone != null && skeleton != null)
            {
                ParentChoices.Add(new ParentChoice(-1, ""));
                for (var i = 0; i < selectedBone.BoneIndex; i++)
                    ParentChoices.Add(new ParentChoice(i, skeleton.BoneNames[i]));
                SelectedBoneParent = ParentChoices.FirstOrDefault(x => x.Index == skeleton.GetParentBoneIndex(selectedBone.BoneIndex));
            }
            else
            {
                SelectedBoneParent = null;
            }
            _showingParent = false;
        }

        void SetSelectedBoneParent(ParentChoice? parent)
        {
            var skeleton = _techSkeletonNode?.Skeleton;
            if (_showingParent || parent == null || SelectedBone == null || skeleton == null || skeleton.GetParentBoneIndex(SelectedBone.BoneIndex) == parent.Index)
                return;

            BeforeEdit(null);
            var bone = SelectedBone.BoneIndex;
            skeleton.SetParentBone(bone, parent.Index);
            RefreshBoneList(bone);
        }

        void UpdateSelectedBoneName(string newName)
        {
            // Also set when another bone is picked, which is no edit.
            if (SelectedBone == null || SelectedBone.BoneName == newName)
                return;

            BeforeEdit(nameof(SelectedBoneName));
            SelectedBone.BoneName = newName;
            _techSkeletonNode.Skeleton.BoneNames[SelectedBone.BoneIndex] = newName;
        }

        private void SetTechSkeletonTransform(bool value)
        {
            if (value)
                _techSkeletonNode.Offset = Matrix.CreateScale(1, 1, -1);
            else
                _techSkeletonNode.Offset = Matrix.Identity;
        }

        private void HandleTranslationChanged()
        {
            BeforeEdit("transform");
            BoneTransformHandler.Translate(SelectedBone,
                _techSkeletonNode.Skeleton,
                SelectedBoneTranslationOffset.GetAsVector3(),
                SelectedBoneRotationOffset.GetAsVector3(),
                ShowBonesAsWorldTransform);
        }

        public void BakeSkeletonAction()
        {
            if (_techSkeletonNode.Skeleton == null)
                return;

            BeforeEdit(null);
            _techSkeletonNode.Skeleton.BakeScaleIntoSkeleton();
        }

        void BeforeEdit(string? value)
        {
            var skeleton = _techSkeletonNode?.Skeleton;
            if (_restoring || skeleton == null)
                return;
            HasUnsavedChanges = true;
            // A null value is a step of its own, as each button press is.
            if (value != null && _coalescer.Continues((value, SelectedBone?.BoneIndex)))
                return;
            if (value == null)
                _coalescer.Break();
            _undo.Push((skeleton.Clone(), SelectedBone?.BoneIndex ?? -1));
            _redo.Clear();
        }

        public void UndoAction() => Step(_undo, _redo);
        public void RedoAction() => Step(_redo, _undo);

        public bool CanUndo => _undo.Count != 0;
        public bool CanRedo => _redo.Count != 0;
        public void Undo() => UndoAction();
        public void Redo() => RedoAction();

        void Step(Stack<(GameSkeleton Skeleton, int Bone)> from, Stack<(GameSkeleton Skeleton, int Bone)> to)
        {
            var skeleton = _techSkeletonNode?.Skeleton;
            if (skeleton == null || !from.TryPop(out var step))
                return;

            to.Push((skeleton.Clone(), SelectedBone?.BoneIndex ?? -1));
            _restoring = true;
            try
            {
                skeleton.RestoreFrom(step.Skeleton);
                RefreshBoneList(step.Bone);
                RefreshBoneInformation(SelectedBone);
            }
            finally
            {
                _restoring = false;
            }
            _coalescer.Break();
            HasUnsavedChanges = true;
        }

        public void FocusSelectedBoneAction()
        {
            if (SelectedBone == null)
                return;

            var worldPos = _techSkeletonNode.Skeleton.GetWorldTransform(SelectedBone.BoneIndex).Translation;
            FocusService.LookAt(worldPos);
        }

        public void CreateBoneAction() => ChangeBones(() => _techSkeletonNode.Skeleton.CreateChildBone(SelectedBone.BoneIndex));

        public void DuplicateBoneAction() => ChangeBones(() => BoneManipulator.Duplicate(SelectedBone, _techSkeletonNode.Skeleton));

        void ChangeBones(Action change)
        {
            if (SelectedBone == null)
                return;

            BeforeEdit(null);
            change();
            // The tree only clears the selection itself when the bone was picked in it, and not by an undo
            SelectedBone = null;
            RefreshBoneList();
        }

        public bool CanCopy => SelectedBone != null;
        public bool CanPaste => SelectedBone != null && _copyPasteManager.GetPasteObject<BoneCopyPasteItem>() != null;
        public bool CanDelete => SelectedBone != null;

        public void Copy()
        {
            if (SelectedBone == null)
            {
                _packFileUiProvider.ShowDialogBox(_localizationManager.Get("SkeletonEditor.NoBoneSelected"), _localizationManager.Get("Dialog.ErrorTitle"));
                return;
            }

            BoneManipulator.Copy(_copyPasteManager, SelectedBone, _techSkeletonNode.Skeleton);
        }

        public void Paste()
        {
            if (_copyPasteManager.GetPasteObject<BoneCopyPasteItem>() == null)
            {
                _packFileUiProvider.ShowDialogBox(_localizationManager.Get("SkeletonEditor.NothingToPaste"), _localizationManager.Get("Dialog.ErrorTitle"));
                return;
            }

            ChangeBones(() => BoneManipulator.Paste(_copyPasteManager, SelectedBone, _techSkeletonNode.Skeleton));
        }

        public void Delete() => ChangeBones(() => BoneManipulator.Delete(SelectedBone, _techSkeletonNode.Skeleton));

        public bool Save() => SaveSkeleton(() => SkeletonName);

        public bool CanSaveAs => _techSkeletonNode.Skeleton != null;

        // A path picked in the editable pack. The .bone_inv_trans_mats goes beside it, and the editor goes on with the new file.
        public bool SaveAs() => SaveSkeleton(() => _packFileSaveService.AskForSavePath(".anim"));

        bool SaveSkeleton(Func<string?> pickPath)
        {
            if (_techSkeletonNode.Skeleton == null)
                return false;

            if (_techSkeletonNode.Skeleton.HasBoneScale())
            {
                _packFileUiProvider.ShowDialogBox("Skeleton has scale, this needs to be baked before the skeleton can be saved");
                return false;
            }

            if (pickPath() is not { } path)
                return false;

            // A skeleton of the game is found by its file's name and has the same name inside. One saved under another file name
            // takes that name, unless it has a name that was typed. The names of other .anim files are their own.
            var isGameSkeleton = PathNormalization.NormalizeDirectoryPath(path).StartsWith(@"animations\skeletons\", StringComparison.OrdinalIgnoreCase);
            var fileName = Path.GetFileNameWithoutExtension(path);
            var headerName = isGameSkeleton && SameName(SourceSkeletonName, Path.GetFileNameWithoutExtension(CurrentFile.Name)) ? fileName : SourceSkeletonName;
            if (MaySaveWithProblems(FindProblems(isGameSkeleton, headerName, fileName)) == false)
                return false;
            SourceSkeletonName = headerName;

            var skeletonClip = AnimationClip.CreateSkeletonAnimation(_techSkeletonNode.Skeleton);
            var animFile = skeletonClip.ConvertToFileFormat(_techSkeletonNode.Skeleton);
            animFile.Header.SkeletonName = SourceSkeletonName;
            var animationBytes = AnimationFile.ConvertToBytes(animFile);
            // Made before either file is written, so a skeleton it can't be made for doesn't save half of it
            var invMatrixBytes = _techSkeletonNode.Skeleton.CreateInvMatrixFile().GetBytes();

            var result = _packFileSaveService.Save(path, animationBytes, false);
            if (result == null)
                return false;
            CurrentFile = result;
            SkeletonName = _packFileService.GetFullPath(result);
            DisplayName = Path.GetFileName(SkeletonName);

            var invMatrixPath = Path.ChangeExtension(SkeletonName, ".bone_inv_trans_mats");
            if (_packFileSaveService.Save(invMatrixPath, invMatrixBytes, false) == null)
                return false;

            HasUnsavedChanges = false;
            return true;
        }

        static bool SameName(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        const int MaxBones = 256;   // the most in a skeleton of the game; a model's vertices name a bone by one byte

        List<string> FindProblems(bool isGameSkeleton, string headerName, string fileName)
        {
            var skeleton = _techSkeletonNode.Skeleton;
            var problems = new List<string>();
            var named = skeleton.BoneNames.Where(x => string.IsNullOrWhiteSpace(x) == false).ToList();
            if (named.Count != skeleton.BoneCount)
                problems.Add(Describe("NoName", skeleton.BoneCount - named.Count));
            var repeated = named.GroupBy(x => x, StringComparer.OrdinalIgnoreCase).Where(x => x.Count() > 1).Select(x => x.Key).ToList();
            if (repeated.Count != 0)
                problems.Add(Describe("RepeatedName", List(repeated)));
            if (skeleton.BoneCount > MaxBones)
                problems.Add(Describe("TooManyBones", skeleton.BoneCount, MaxBones));

            // CA's skeletons outside this folder, those of chariots and engines, do have other names and a second root
            if (isGameSkeleton == false)
                return problems;
            var roots = skeleton.BoneNames.Where((_, i) => skeleton.GetParentBoneIndex(i) == -1).ToList();
            if (roots.Count > 1)
                problems.Add(Describe("ManyRoots", List(roots)));
            if (SameName(headerName, fileName) == false)
                problems.Add(Describe("HeaderName", headerName, fileName));
            return problems;

            string Describe(string problem, params object[] values) => string.Format(_localizationManager.Get("SkeletonEditor.SaveCheck." + problem), values);
            static string List(List<string> bones) => string.Join(", ", bones.Take(10)) + (bones.Count > 10 ? $" (+{bones.Count - 10})" : "");
        }

        bool MaySaveWithProblems(List<string> problems) => problems.Count == 0
            || _packFileUiProvider.ShowYesNoBox(string.Format(_localizationManager.Get("SkeletonEditor.SaveCheck.Question"), string.Join("\n\n", problems)),
                _localizationManager.Get("SkeletonEditor.SaveCheck.Title")) == ShowMessageBoxResult.OK;

        public void LoadRefMeshAction()
        {
            var result = _packFileDialogs.DisplayBrowseDialog([".variantmeshdefinition", ".wsmodel", ".rigid_model_v2"]);
            if (result.Result && result.File != null)
            {
                var file = result.File;
                SceneObjectEditor.SetMesh(_techSkeletonNode, file, false);
                RefMeshName = _packFileService.GetFullPath(file);
            }
        }
    }
}
