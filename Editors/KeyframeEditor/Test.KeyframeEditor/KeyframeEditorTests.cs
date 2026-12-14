using Editors.KeyframeEditor;
using Editors.Shared.Core.Common;
using Editors.Shared.Core.Common.AnimationPlayer;
using GameWorld.Core.Rendering;
using Test.TestingUtility.Shared;
using GameWorld.Core.Components.Rendering;
using GameWorld.Core.Commands.Bone;
using GameWorld.Core.Components.Gizmo;
using GameWorld.Core.Components.Selection;
using GameWorld.Core.SceneNodes;
using Microsoft.Xna.Framework;
using Moq;
using Shared.Core.Commands;
using Shared.Core.ToolCreation;
using static Test.TestingUtility.Shared.VanillaRiders;

namespace Test.KeyframeEditor
{
    public class KeyframeEditorTests
    {
        const string RiderAnimation = @"animations\battle\humanoid01\rider\horse01\spear_and_shield\stand\hu1_hr1_sps_rider1_stand_01.anim";

        // The runners this test started, disposed once it ends
        readonly List<AssetEditorTestRunner> _runners = [];

        [TearDown]
        public void DisposeRunners()
        {
            foreach (var runner in _runners)
                runner.Dispose();
            _runners.Clear();
        }

        // The Keyframe Editor on the vanilla rider mesh, playing the rider animation unless withAnimation is false
        (AssetEditorTestRunner Runner, AnimationKeyframeEditorViewModel Editor, SceneObjectEditor SceneObjectEditor) OpenOnRider(bool withAnimation = true)
        {
            var runner = VanillaRiders.Load(new KeyframeEditorPlugin());
            _runners.Add(runner);
            var editor = (AnimationKeyframeEditorViewModel)runner.CommandFactory.Create<OpenEditorCommand>().Execute(KeyframeEditorPlugin.KeyframeEditor);
            var sceneObjectEditor = runner.GetRequiredServiceInCurrentEditorScope<SceneObjectEditor>();
            sceneObjectEditor.SetMesh(editor.Rider, runner.PackFileService.FindFile(RiderMesh)!);
            if (withAnimation)
                sceneObjectEditor.SetAnimation(editor.Rider, RiderAnimation);
            return (runner, editor, sceneObjectEditor);
        }

        // As OpenOnRider, with the controls under the viewport turned on
        (AnimationKeyframeEditorViewModel Editor, SceneObject Rider, AnimationPlayerViewModel Controls) Open()
        {
            var (runner, editor, _) = OpenOnRider();
            var controls = runner.GetRequiredServiceInCurrentEditorScope<AnimationPlayerViewModel>();
            controls.IsEnabled.Value = true;
            return (editor, editor.Rider, controls);
        }

        [Test]
        public void UndoingAfterASaveIsAnUnsavedChange()
        {
            var (editor, _, _) = Open();
            editor.DuplicateFrame();
            editor.IsDirty.Value = false;   // as a save leaves it

            editor.UndoPose();

            Assert.That(editor.IsDirty.Value, Is.True);
        }

        [Test]
        public void SelectingBonesIsNotAnUnsavedChange()
        {
            var (editor, _, _) = Open();
            Assert.That(editor, Is.InstanceOf<ISaveableEditor>(), "closing only asks about unsaved changes in an ISaveableEditor");

            editor.EnterSelectMode();
            editor.CommandFactory.CreateWithBuilder<BoneSelectionCommand>().Configure(x => x.Configure([7], false, false)).BuildAndExecute();
            Assert.That(((ISaveableEditor)editor).HasUnsavedChanges, Is.False);
        }

        [Test]
        public void EditingFramesIsAnUnsavedChange()
        {
            var edits = new Dictionary<string, Action<AnimationKeyframeEditorViewModel>>
            {
                ["Duplicate frame"] = x =>
                {
                    x.Rider.Player.CurrentFrame = 2;
                    x.DuplicateFrame();
                },
                ["Apply to current frame"] = x =>
                {
                    x.SetFrameRange(0, 10);
                    x.Rider.Player.CurrentFrame = 5;
                    x.InterpolationValue = 0.5f;
                    x.ApplyInterpolationOnCurrentFrame();
                },
            };

            foreach (var (name, edit) in edits)
            {
                var (editor, _, _) = Open();
                edit(editor);
                Assert.That(((ISaveableEditor)editor).HasUnsavedChanges, Is.True, name);
            }
        }

        [Test]
        public void BrowsingToAMeshWithAnotherSkeletonAsksBeforeDroppingTheEdits()
        {
            var (runner, editor, sceneObjectEditor) = OpenOnRider();
            var rider = editor.Rider;
            rider.Player.CurrentFrame = 2;
            editor.DuplicateFrame();
            var clip = rider.AnimationClip;
            var skeleton = rider.SkeletonName.Value;

            // The editor's own hook asks with a message box; answer it here instead
            var asked = 0;
            var answer = false;
            rider.ConfirmAnimationReplace = (_, _) => { asked++; return answer; };

            sceneObjectEditor.SetMesh(rider, runner.PackFileService.FindFile(MountMesh)!, askBeforeDroppingAnimation: true);
            Assert.That(asked, Is.EqualTo(1), "the horse has another skeleton, so it asks");
            Assert.That(rider.AnimationClip, Is.SameAs(clip), "No keeps the edited clip");
            Assert.That(rider.SkeletonName.Value, Is.EqualTo(skeleton));
            Assert.That(rider.MeshName.Value, Is.EqualTo(System.IO.Path.GetFileName(RiderMesh)), "No keeps the mesh too");
            Assert.That(editor.IsDirty.Value, Is.True);

            sceneObjectEditor.SetMesh(rider, runner.PackFileService.FindFile(RiderMesh)!, askBeforeDroppingAnimation: true);
            Assert.That(asked, Is.EqualTo(1), "the same skeleton keeps the clip, so there's nothing to ask");
            Assert.That(rider.AnimationClip, Is.SameAs(clip));

            answer = true;
            sceneObjectEditor.SetMesh(rider, runner.PackFileService.FindFile(MountMesh)!, askBeforeDroppingAnimation: true);
            Assert.That(asked, Is.EqualTo(2));
            Assert.That(rider.AnimationClip, Is.Null, "Yes loads the mesh and drops the clip");
            Assert.That(rider.SkeletonName.Value, Is.Not.EqualTo(skeleton));
        }

        [Test]
        public void MovingABoneWorksAfterSelectBonesIsClickedAgain()
        {
            var (_, editor, sceneObjectEditor) = OpenOnRider();

            // The first Select bones, then back out of bone mode, then a second one: a new selection state
            editor.EnterSelectMode();
            var first = editor.SelectionManager.GetState<BoneSelectionState>();
            editor.UndoPose();
            editor.UndoPose();
            Assert.That(editor.SelectionManager.GetState().Mode, Is.EqualTo(GeometrySelectionMode.Object), "precondition: undo left bone mode");
            editor.EnterSelectMode();
            var state = editor.SelectionManager.GetState<BoneSelectionState>()!;
            Assert.That(state, Is.Not.SameAs(first), "precondition: a new bone selection state");

            const int bone = 7;
            editor.CommandFactory.CreateWithBuilder<BoneSelectionCommand>().Configure(x => x.Configure([bone], false, false)).BuildAndExecute();
            var before = editor.Rider.AnimationClip.DynamicFrames[state.CurrentFrame].Rotation[bone];
            ((Rmv2MeshNode)state.RenderObject).AnimationPlayer.Refresh(); // the game loop does this every tick

            // What the gizmo does on a rotate and a move
            foreach (var (mode, transform) in new[] { (GizmoMode.Rotate, Microsoft.Xna.Framework.Matrix.CreateRotationY(0.3f)), (GizmoMode.Translate, Microsoft.Xna.Framework.Matrix.CreateTranslation(0.1f, 0, 0)) })
            {
                var command = editor.CommandFactory.CreateWithBuilder<TransformBoneCommand>().Configure(x => x.Configure(state.SelectedBones, state)).Build();
                // The gizmo sends a stream of transforms; the first only sets where the drag starts
                Assert.DoesNotThrow(() => command.ApplyTransformation(Microsoft.Xna.Framework.Matrix.CreateTranslation(0.001f, 0, 0), mode), mode.ToString());
                Assert.DoesNotThrow(() => command.ApplyTransformation(transform, mode), mode.ToString());
            }

            Assert.That(editor.Rider.AnimationClip.DynamicFrames[state.CurrentFrame].Rotation[bone], Is.Not.EqualTo(before));
            Assert.That(editor.GetModifiedBones(), Does.Contain(bone), "the editor heard about the edit");
        }

        // Needs no game files
        [Test]
        public void EditingWithoutAnAnimationSaysSo()
        {
            var runner = new AssetEditorTestRunner([new KeyframeEditorPlugin()]);
            _runners.Add(runner);
            var editor = (AnimationKeyframeEditorViewModel)runner.CommandFactory.Create<OpenEditorCommand>().Execute(KeyframeEditorPlugin.KeyframeEditor);

            Action[] actions = [editor.DuplicateFrame, editor.RemoveFrame, editor.ResetPose, editor.Save, editor.SaveAs];
            foreach (var action in actions)
            {
                runner.Dialogs.Invocations.Clear();
                action();
                runner.Dialogs.Verify(x => x.ShowDialogBox(It.IsAny<string>(), It.IsAny<string>()), Times.Once, action.Method.Name);
            }
        }
    }
}
