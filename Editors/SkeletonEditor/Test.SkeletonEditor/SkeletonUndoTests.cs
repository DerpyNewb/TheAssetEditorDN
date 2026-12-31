using Editor.VisualSkeletonEditor;
using Editor.VisualSkeletonEditor.SkeletonEditor;
using GameWorld.Core.Animation;
using Shared.Core.Commands;
using Shared.Core.Editors;
using Test.TestingUtility.Shared;
using Test.TestingUtility.TestUtility;

namespace Test.SkeletonEditor
{
    // The skeleton editor had no undo: a rename, a move or a deleted bone could only be taken back by reloading the file.
    internal class SkeletonUndoTests
    {
        static string State(GameSkeleton skeleton) => string.Join("\n", Enumerable.Range(0, skeleton.BoneCount).Select(i =>
            $"{skeleton.BoneNames[i]} {skeleton.GetParentBoneIndex(i)} {skeleton.Translation[i]} {skeleton.Rotation[i]} {skeleton.Scale[i]}"));

        static int Count(IEnumerable<Editors.Shared.Core.Common.ReferenceModel.SkeletonBoneNode> bones) => bones.Sum(x => 1 + Count(x.Children));

        [Test]
        public void EachEdit_IsUndoneAndRedoneInTurn()
        {
            var runner = new AssetEditorTestRunner([new SkeletonEditorPlugin()], forceValidateServiceScopes: false);
            runner.CreateCaContainer();
            runner.LoadPackFile(PathHelper.GetDataFile("Karl_and_celestialgeneral.pack"), true);
            runner.CommandFactory.Create<OpenEditorCommand>().Execute(runner.PackFileService.FindFile("animations\\skeletons\\humanoid01.anim"), EditorEnums.VisualSkeletonEditor);
            var editor = runner.GetRequiredServiceInCurrentEditorScope<SkeletonEditorViewModel>();
            var skeleton = editor.SceneObjects.First().Data.Skeleton;
            var loaded = State(skeleton);

            editor.SelectedBone = SkeletonToolHelpers.GetSkeletonNodeFromName("upperleg_left", editor.Bones);
            editor.SelectedBoneName = "renamed";
            var renamed = State(skeleton);
            editor.SelectedBoneTranslationOffset.Z.Value = 10;
            editor.SelectedBoneTranslationOffset.Z.Value = 11;
            var moved = State(skeleton);
            editor.SelectedBone = SkeletonToolHelpers.GetSkeletonNodeFromName("clav_right", editor.Bones);
            editor.Delete();
            var deleted = State(skeleton);

            editor.UndoAction();
            Assert.That(State(skeleton), Is.EqualTo(moved), "the delete");
            Assert.That(Count(editor.Bones), Is.EqualTo(skeleton.BoneCount), "the bone list follows");
            editor.UndoAction();
            Assert.That(State(skeleton), Is.EqualTo(renamed), "both moves, typed one after the other, as one step");
            editor.UndoAction();
            Assert.That(State(skeleton), Is.EqualTo(loaded), "the rename");
            editor.UndoAction();
            Assert.That(State(skeleton), Is.EqualTo(loaded), "nothing left to undo");

            editor.RedoAction();
            editor.RedoAction();
            editor.RedoAction();
            Assert.That(State(skeleton), Is.EqualTo(deleted));
            Assert.That(editor.SceneObjects.First().Data.Skeleton, Is.SameAs(skeleton), "restored in place, so the scene still draws this skeleton");
        }

        // Picking another bone sets the name box; that is no edit and leaves nothing to undo.
        [Test]
        public void PickingABone_IsNoStep()
        {
            var runner = new AssetEditorTestRunner([new SkeletonEditorPlugin()], forceValidateServiceScopes: false);
            runner.CreateCaContainer();
            runner.LoadPackFile(PathHelper.GetDataFile("Karl_and_celestialgeneral.pack"), true);
            runner.CommandFactory.Create<OpenEditorCommand>().Execute(runner.PackFileService.FindFile("animations\\skeletons\\humanoid01.anim"), EditorEnums.VisualSkeletonEditor);
            var editor = runner.GetRequiredServiceInCurrentEditorScope<SkeletonEditorViewModel>();
            var skeleton = editor.SceneObjects.First().Data.Skeleton;

            editor.SelectedBone = SkeletonToolHelpers.GetSkeletonNodeFromName("upperleg_left", editor.Bones);
            editor.SelectedBoneName = "renamed";
            var renamed = State(skeleton);
            editor.SelectedBone = SkeletonToolHelpers.GetSkeletonNodeFromName("clav_right", editor.Bones);
            editor.SelectedBone = SkeletonToolHelpers.GetSkeletonNodeFromName("renamed", editor.Bones);

            editor.UndoAction();

            Assert.That(State(skeleton), Is.Not.EqualTo(renamed), "the one undo went to the rename, not to a bone pick");
        }

        static SkeletonEditorViewModel Open()
        {
            var runner = new AssetEditorTestRunner([new SkeletonEditorPlugin()], forceValidateServiceScopes: false);
            runner.CreateCaContainer();
            runner.LoadPackFile(PathHelper.GetDataFile("Karl_and_celestialgeneral.pack"), true);
            runner.CommandFactory.Create<OpenEditorCommand>().Execute(runner.PackFileService.FindFile("animations\\skeletons\\humanoid01.anim"), EditorEnums.VisualSkeletonEditor);
            return runner.GetRequiredServiceInCurrentEditorScope<SkeletonEditorViewModel>();
        }

        [Test]
        public void A_bone_deleted_after_an_undo_is_no_longer_selected()
        {
            var editor = Open();
            editor.SelectedBone = SkeletonToolHelpers.GetSkeletonNodeFromName("upperleg_left", editor.Bones);
            editor.SelectedBoneName = "renamed";
            editor.Undo();
            Assert.That(editor.SelectedBone?.BoneName, Is.EqualTo("upperleg_left"), "precondition: the undo selected it");

            editor.Delete();
            Assert.That(editor.SelectedBone, Is.Null);

            var boneCount = Count(editor.Bones);
            editor.Delete();
            Assert.That(Count(editor.Bones), Is.EqualTo(boneCount));
            editor.Undo();
            Assert.That(SkeletonToolHelpers.GetSkeletonNodeFromName("upperleg_left", editor.Bones), Is.Not.Null, "a delete with no bone picked is no undo step");
        }

        [Test]
        public void A_bone_whose_delete_is_redone_is_no_longer_selected()
        {
            var editor = Open();
            editor.SelectedBone = SkeletonToolHelpers.GetSkeletonNodeFromName("upperleg_left", editor.Bones);
            editor.Delete();
            editor.Undo();
            Assert.That(editor.SelectedBone?.BoneName, Is.EqualTo("upperleg_left"), "precondition: the undo selected it");

            editor.Redo();
            Assert.That(editor.SelectedBone, Is.Null);
        }

        [Test]
        public void Copying_a_bone_leaves_the_list_as_it_was()
        {
            var editor = Open();
            var bone = SkeletonToolHelpers.GetSkeletonNodeFromName("upperleg_left", editor.Bones);
            editor.SelectedBone = bone;

            editor.Copy();

            Assert.That(SkeletonToolHelpers.GetSkeletonNodeFromName("upperleg_left", editor.Bones), Is.SameAs(bone));
            Assert.That(editor.SelectedBone, Is.SameAs(bone));
        }

        [Test]
        public void Copy_and_Delete_need_a_selected_bone_and_Paste_a_copied_one_too()
        {
            var editor = Open();
            Assert.That((editor.CanCopy, editor.CanPaste, editor.CanDelete), Is.EqualTo((false, false, false)));

            editor.SelectedBone = SkeletonToolHelpers.GetSkeletonNodeFromName("upperleg_left", editor.Bones);
            Assert.That((editor.CanCopy, editor.CanPaste, editor.CanDelete), Is.EqualTo((true, false, true)));

            editor.Copy();
            Assert.That(editor.CanPaste, Is.True);
            editor.SelectedBone = null;
            Assert.That(editor.CanPaste, Is.False);
        }

        [Test]
        public void Paste_adds_the_copied_bone_and_those_under_it_to_the_selected_one()
        {
            var editor = Open();
            var boneCount = Count(editor.Bones);
            var copied = SkeletonToolHelpers.GetSkeletonNodeFromName("upperleg_left", editor.Bones);
            var copiedCount = SkeletonToolHelpers.CountWithDescendants(copied);
            editor.SelectedBone = copied;
            editor.Copy();
            editor.SelectedBone = SkeletonToolHelpers.GetSkeletonNodeFromName("upperleg_right", editor.Bones);

            editor.Paste();

            Assert.That(Count(editor.Bones), Is.EqualTo(boneCount + copiedCount));
            var target = SkeletonToolHelpers.GetSkeletonNodeFromName("upperleg_right", editor.Bones);
            var pasted = SkeletonToolHelpers.GetSkeletonNodeFromName("upperleg_left", target.Children);
            Assert.That(SkeletonToolHelpers.CountWithDescendants(pasted), Is.EqualTo(copiedCount));

            // The two legs are 0.2 m apart: the pasted one stays where the copied one is, in place of landing on its new parent
            var skeleton = editor.SceneObjects.First().Data.Skeleton;
            foreach (var (from, to) in new[] { (copied, pasted), (copied.Children[0], pasted.Children[0]) })
            {
                var (was, now) = (skeleton.GetWorldTransform(from.BoneIndex), skeleton.GetWorldTransform(to.BoneIndex));
                Assert.That(Microsoft.Xna.Framework.Vector3.Distance(was.Translation, now.Translation), Is.LessThan(1e-4), from.BoneName);
                Assert.That(Microsoft.Xna.Framework.Vector3.Distance(was.Up, now.Up), Is.LessThan(1e-4), from.BoneName);
            }

            editor.Undo();
            Assert.That(Count(editor.Bones), Is.EqualTo(boneCount));
        }
    }
}
