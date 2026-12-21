using Editors.KeyframeEditor;
using Editors.KeyframeEditor.Commands;
using Editors.Shared.Core.Common;
using Editors.Shared.Core.Common.AnimationPlayer;
using GameWorld.Core.Commands.Bone;
using GameWorld.Core.Commands.Bone.Clipboard;
using GameWorld.Core.Components.Gizmo;
using GameWorld.Core.Components.Rendering;
using GameWorld.Core.Components.Selection;
using GameWorld.Core.Rendering;
using GameWorld.Core.SceneNodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Xna.Framework;
using Moq;
using Shared.Core.Commands;
using Shared.Core.Editors;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.Core.PackFiles.Models.FileSources;
using Shared.Core.Services;
using Test.TestingUtility.Shared;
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
            var clipboard = "";
            editor.Sheet.ReadClipboard = () => clipboard;
            editor.Sheet.WriteClipboard = x => { clipboard = x; return true; };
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
        public void ADuplicatedOrRemovedFrameCanBeRedoneAndUndoneAgain()
        {
            var (runner, editor, _) = OpenOnRider();
            runner.Dialogs.Setup(x => x.ShowYesNoBox(It.IsAny<string>(), It.IsAny<string>())).Returns(ShowMessageBoxResult.OK);
            var frames = editor.Rider.AnimationClip.DynamicFrames.Count;
            foreach (var (change, changed) in new (Action, int)[] { (editor.DuplicateFrame, frames + 1), (editor.RemoveFrame, frames - 1) })
            {
                change();
                editor.Undo();
                editor.Redo();
                Assert.That(editor.Rider.AnimationClip.DynamicFrames.Count, Is.EqualTo(changed));
                editor.Undo();
                Assert.That(editor.Rider.AnimationClip.DynamicFrames.Count, Is.EqualTo(frames));
            }
        }

        [Test]
        public void UndoingAfterASaveIsAnUnsavedChange()
        {
            var (runner, editor, _) = OpenOnRider();
            runner.CreateOutputPack();
            editor.DuplicateFrame();
            Assert.That(editor.Save(), Is.True);
            Assert.That(editor.HasUnsavedChanges, Is.False);

            editor.Undo();

            Assert.That(editor.HasUnsavedChanges, Is.True);
        }

        [Test]
        public void UndoingBackToTheSaveIsNotAnUnsavedChange()
        {
            var (runner, editor, _) = OpenOnRider();
            runner.CreateOutputPack();
            editor.DuplicateFrame();
            editor.Undo();
            Assert.That(editor.HasUnsavedChanges, Is.False, "as it was loaded");

            editor.DuplicateFrame();
            Assert.That(editor.Save(), Is.True);
            editor.DuplicateFrame();
            Assert.That(editor.HasUnsavedChanges, Is.True);
            editor.Undo();
            Assert.That(editor.HasUnsavedChanges, Is.False, "as it was saved");
        }

        [Test]
        public void ChangingTheDurationCanBeUndone()
        {
            var (_, editor, _) = OpenOnRider();
            var loaded = editor.Rider.AnimationClip.PlayTimeInSec;
            var loadedText = editor.FramesDurationInSeconds;

            editor.ResetDuration();
            Assert.That(editor.HasUnsavedChanges, Is.False, "it has that duration already");

            editor.FramesDurationInSeconds = "2";
            editor.ApplyDuration();
            Assert.That(editor.Rider.AnimationClip.PlayTimeInSec, Is.EqualTo(2).Within(0.001f));
            editor.ResetDuration();
            Assert.That(editor.Rider.AnimationClip.PlayTimeInSec, Is.EqualTo(loaded).Within(0.001f));
            Assert.That(editor.HasUnsavedChanges, Is.True);

            editor.Undo();
            Assert.That(editor.Rider.AnimationClip.PlayTimeInSec, Is.EqualTo(2).Within(0.001f));
            Assert.That(float.Parse(editor.FramesDurationInSeconds), Is.EqualTo(2).Within(0.001f));
            editor.Undo();
            Assert.That(editor.Rider.AnimationClip.PlayTimeInSec, Is.EqualTo(loaded).Within(0.001f));
            Assert.That(float.Parse(editor.FramesDurationInSeconds), Is.EqualTo(float.Parse(loadedText)).Within(0.001f));
            Assert.That(editor.HasUnsavedChanges, Is.False);
        }

        [Test]
        public void SavingGoesToTheAnimationsPathWithoutAsking()
        {
            var (runner, editor, _) = OpenOnRider();
            var project = runner.CreateOutputPack();
            Assert.That(editor.DisplayName, Is.EqualTo("hu1_hr1_sps_rider1_stand_01.anim"));

            foreach (var save in new[] { "first", "second" })
            {
                editor.DuplicateFrame();
                Assert.That(editor.Save(), Is.True, save);
                Assert.That(editor.OpenFiles, Is.EqualTo(new[] { runner.PackFileService.FindFile(RiderAnimation, project) }), save);
            }

            runner.PackFileDialogs.Verify(x => x.DisplaySaveDialog(It.IsAny<IPackFileService>(), It.IsAny<List<string>>()), Times.Never);
            runner.Dialogs.Verify(x => x.ShowDialogBox(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Test]
        public void TheTabFollowsSaveAsAndARename()
        {
            var (runner, editor, _) = OpenOnRider();
            var project = runner.CreateOutputPack();
            runner.PackFileDialogs.Setup(x => x.DisplaySaveDialog(It.IsAny<IPackFileService>(), It.IsAny<List<string>>())).Returns(new SaveDialogResult(true, null, @"animations\mine.anim"));

            editor.DuplicateFrame();
            Assert.That(editor.CanSaveAs, Is.True);
            Assert.That(editor.SaveAs(), Is.True);
            var copy = runner.PackFileService.FindFile(@"animations\mine.anim", project)!;
            Assert.That(editor.DisplayName, Is.EqualTo("mine.anim"));
            Assert.That(editor.SceneObjects[0].FragAndSlotSelection.AnimationFileName, Does.EndWith(@"animations\mine.anim"));
            Assert.That(editor.SceneObjects[0].SubHeaderName, Does.EndWith(@"animations\mine.anim"));

            runner.PackFileService.RenameFile(project, copy, "renamed.anim");
            Assert.That(editor.DisplayName, Is.EqualTo("renamed.anim"));

            var savedBytes = copy.DataSource.ReadData();
            editor.DuplicateFrame();
            Assert.That(editor.Save(), Is.True);
            Assert.That(copy.DataSource.ReadData(), Is.Not.EqualTo(savedBytes), "Save writes the new file");
            Assert.That(runner.PackFileService.FindFile(@"animations\mine.anim", project), Is.Null);
            Assert.That(runner.PackFileService.FindFile(RiderAnimation, project), Is.Null, "and not the one it was made from");
        }

        [Test]
        public void SavingReloadsAnotherTabWithTheAnimation()
        {
            var (runner, first, _) = OpenOnRider();
            runner.CreateOutputPack();
            first.DuplicateFrame();
            Assert.That(first.Save(), Is.True);
            var frames = first.Rider.AnimationClip.DynamicFrames.Count;

            var second = (AnimationKeyframeEditorViewModel)runner.CommandFactory.Create<OpenEditorCommand>().Execute(KeyframeEditorPlugin.KeyframeEditor);
            var sceneObjectEditor = runner.ServiceProvider.GetRequiredService<IScopeRepository>().GetRequiredService<SceneObjectEditor>(second);
            sceneObjectEditor.SetMesh(second.Rider, runner.PackFileService.FindFile(RiderMesh)!);
            sceneObjectEditor.SetAnimation(second.Rider, RiderAnimation);
            second.DuplicateFrame();
            Assert.That(runner.ServiceProvider.CreateScope().ServiceProvider.GetRequiredService<EditorSaveService>().Save(second), Is.True);

            Assert.That(first.Rider.AnimationClip.DynamicFrames, Has.Count.EqualTo(frames + 1));
            Assert.That(first.HasUnsavedChanges, Is.False);
            Assert.That(first.Rider.ModelNode, Is.Not.Null, "it keeps its model");
        }

        [Test]
        public void SavingTheGamesVersionAsksBeforeItOverwritesTheProjects()
        {
            var (runner, editor, _) = OpenOnRider();
            var project = runner.CreateOutputPack();
            var game = editor.Rider.AnimationFile!;
            var projectsCopy = new PackFile(game.Name, new MemorySource(game.DataSource.ReadData()));
            runner.PackFileService.AddFilesToPack(project, [new NewPackFileEntry(System.IO.Path.GetDirectoryName(RiderAnimation)!, projectsCopy)]);
            var bytes = projectsCopy.DataSource.ReadData();
            runner.Dialogs.Setup(x => x.ShowYesNoBox(It.IsAny<string>(), It.IsAny<string>())).Returns(ShowMessageBoxResult.Cancel);

            editor.DuplicateFrame();
            runner.Dialogs.Invocations.Clear();
            Assert.That(runner.ServiceProvider.CreateScope().ServiceProvider.GetRequiredService<EditorSaveService>().Save(editor), Is.False);

            runner.Dialogs.Verify(x => x.ShowYesNoBox(It.IsAny<string>(), It.IsAny<string>()), Times.Once);
            Assert.That(projectsCopy.DataSource.ReadData(), Is.EqualTo(bytes));
            Assert.That(editor.HasUnsavedChanges, Is.True);
        }

        // The tab's name turns red through this
        [Test]
        public void TheTabHearsAboutUnsavedChanges()
        {
            var (runner, editor, _) = OpenOnRider();
            runner.CreateOutputPack();
            var heard = new List<bool>();
            editor.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ISaveEditor.HasUnsavedChanges))
                    heard.Add(editor.HasUnsavedChanges);
            };

            editor.DuplicateFrame();
            Assert.That(heard, Is.EqualTo(new[] { true }));

            Assert.That(editor.Save(), Is.True);
            Assert.That(heard, Is.EqualTo(new[] { true, false }));
        }

        [Test]
        public void SelectingBonesIsNotAnUnsavedChange()
        {
            var (editor, _, _) = Open();
            Assert.That(editor, Is.InstanceOf<ISaveEditor>(), "closing only asks about unsaved changes in an ISaveEditor");

            editor.EnterSelectMode();
            editor.CommandFactory.CreateWithBuilder<BoneSelectionCommand>().Configure(x => x.Configure([7], false, false)).BuildAndExecute();
            Assert.That(((ISaveEditor)editor).HasUnsavedChanges, Is.False);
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
                Assert.That(((ISaveEditor)editor).HasUnsavedChanges, Is.True, name);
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
            Assert.That(editor.HasUnsavedChanges, Is.True);

            sceneObjectEditor.SetMesh(rider, runner.PackFileService.FindFile(RiderMesh)!, askBeforeDroppingAnimation: true);
            Assert.That(asked, Is.EqualTo(1), "the same skeleton keeps the clip, so there's nothing to ask");
            Assert.That(rider.AnimationClip, Is.SameAs(clip));

            answer = true;
            sceneObjectEditor.SetMesh(rider, runner.PackFileService.FindFile(MountMesh)!, askBeforeDroppingAnimation: true);
            Assert.That(asked, Is.EqualTo(2));
            Assert.That(rider.AnimationClip, Is.Null, "Yes loads the mesh and drops the clip");
            Assert.That(rider.SkeletonName.Value, Is.Not.EqualTo(skeleton));
            Assert.That(editor.HasUnsavedChanges, Is.False, "nothing is left to save");
            Assert.That(editor.CanSaveAs, Is.False);
            Assert.That(editor.DisplayName, Is.EqualTo("Keyframe Editor"));
        }

        [Test]
        public void MovingABoneWorksAfterSelectBonesIsClickedAgain()
        {
            var (_, editor, sceneObjectEditor) = OpenOnRider();

            // The first Select bones, then back out of bone mode, then a second one: a new selection state
            editor.EnterSelectMode();
            var first = editor.SelectionManager.GetState<BoneSelectionState>();
            editor.Undo();
            editor.Undo();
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

            Action[] actions = [editor.DuplicateFrame, editor.RemoveFrame, editor.ResetPose, () => editor.Save(), () => editor.SaveAs()];
            foreach (var action in actions)
            {
                runner.Dialogs.Invocations.Clear();
                action();
                runner.Dialogs.Verify(x => x.ShowDialogBox(It.IsAny<string>(), It.IsAny<string>()), Times.Once, action.Method.Name);
            }

            runner.Dialogs.Invocations.Clear();
            Assert.That(editor.Save(), Is.False, "nothing was saved");
            runner.Dialogs.Verify(x => x.ShowDialogBox(It.IsAny<string>(), It.IsAny<string>()), Times.Once, nameof(editor.Save));
        }
    }
}
