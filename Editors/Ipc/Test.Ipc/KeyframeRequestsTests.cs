using Editors.AnimationMeta;
using Editors.Ipc;
using Editors.KeyframeEditor;
using GameWorld.Core.Animation;
using GameWorld.Core.Commands.Bone;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Xna.Framework;
using Moq;
using Shared.Core.PackFiles;
using Shared.GameFormats.Animation;
using Test.TestingUtility.Shared;
using Test.TestingUtility.TestUtility;

namespace Test.Ipc
{
    // The KeyFrame editor over the pipe: open it on Karl's idle, pick bones, select frames, read poses. Copy and paste
    // go through the Windows clipboard, so they are checked live rather than here.
    public class KeyframeRequestsTests
    {
        const string KarlRmv = @"variantmeshes\wh_variantmodels\hu1\emp\emp_karl_franz\emp_karl_franz.rigid_model_v2";
        const string Idle = @"animations\battle\humanoid01\2handed_hammer\stand\hu1_2hh_stand_idle_01.anim";

        AssetEditorTestRunner _runner = null!;
        IIpcRequestHandler _handler = null!;

        [SetUp]
        public void Load()
        {
            _runner = new AssetEditorTestRunner([new IpcPlugin(), new MetaEditorPlugin()], forceValidateServiceScopes: false);
            _runner.CreateCaContainer();
            _runner.LoadPackFile(PathHelper.GetDataFile("Karl_and_celestialgeneral.pack"), true);
            _handler = _runner.ServiceProvider.GetRequiredService<IIpcRequestHandler>();
        }

        [TearDown]
        public void DisposeRunner() => _runner.Dispose();

        IpcResponse Send(IpcRequest request) => _handler.HandleAsync(request, CancellationToken.None).GetAwaiter().GetResult();

        EditorRequests.KeyframeState Keyframe(string name, Action<IpcRequest>? set = null)
        {
            var request = new IpcRequest { Action = "keyframe", Name = name };
            set?.Invoke(request);
            var reply = Send(request);
            Assert.That(reply.Ok, Is.True, reply.Error);
            return (EditorRequests.KeyframeState)reply.Data!;
        }

        [Test]
        public void Open_LoadsTheMeshAndClip()
        {
            var state = Keyframe("open", x => (x.Path, x.Animation) = (KarlRmv, Idle));

            Assert.That(state.Frames, Is.GreaterThan(10));
            Assert.That(state.Rows, Is.EqualTo(new[] { "All bones" }));
        }

        [Test]
        public void BonesThenSelect_GiveARowAndAFrameRange()
        {
            Keyframe("open", x => (x.Path, x.Animation) = (KarlRmv, Idle));

            Keyframe("bones", x => x.Bones = ["hand_left"]);
            var state = Keyframe("select", x => (x.Rows, x.Frames) = ([1, 1], [2, 6]));

            Assert.That(state.Rows, Is.EqualTo(new[] { "All bones", "hand_left" }));
            Assert.That(state.Selection, Is.EqualTo(new[] { 1, 1, 2, 6 }));
            Assert.That((state.FrameA, state.FrameB), Is.EqualTo(("2", "6")));
        }

        [Test]
        public void Frame_MovesTheCurrentFrame_AndPoseReadsIt()
        {
            Keyframe("open", x => (x.Path, x.Animation) = (KarlRmv, Idle));

            var state = Keyframe("frame", x => x.Frame = 10);
            var pose = Send(new IpcRequest { Action = "keyframe", Name = "pose", Frame = 10, Bones = ["hand_left"] });

            Assert.That(state.Frame, Is.EqualTo(10));
            Assert.That(pose.Ok, Is.True, pose.Error);
            Assert.That(((Dictionary<string, float[]>)pose.Data!)["hand_left"], Has.Length.EqualTo(7));
        }

        // The editor on Karl's idle, with IK free: the limits measured from CA's clips are kept on disk per user.
        AnimationKeyframeEditorViewModel OpenIdle()
        {
            Keyframe("open", x => (x.Path, x.Animation) = (KarlRmv, Idle));
            var editor = _runner.GetRequiredServiceInCurrentEditorScope<AnimationKeyframeEditorViewModel>();
            editor.UseJointLimits.Value = false;
            return editor;
        }

        static Matrix World(AnimationKeyframeEditorViewModel editor, int frame, string bone, AnimationClip? clip = null) =>
            TransformBoneCommand.WorldTransform((clip ?? editor.Rider.AnimationClip!).DynamicFrames[frame], editor.Skeleton, editor.Skeleton.GetBoneIndexByName(bone));

        static float[] Turned(float angle) => [0, 0, MathF.Sin(angle / 2), MathF.Cos(angle / 2)];

        List<IpcPose> Poses(string space, int first, int last, params string[] bones) =>
            (List<IpcPose>)Ok(new IpcRequest { Action = "keyframe", Name = "pose", Space = space, Frames = [first, last], Bones = [.. bones] }).Data!;

        IpcResponse Ok(IpcRequest request)
        {
            var reply = Send(request);
            Assert.That(reply.Ok, Is.True, reply.Error);
            return reply;
        }

        [Test]
        public void Set_WritesBonesOverFrames_InEitherSpace_AsOneUndoStep()
        {
            var editor = OpenIdle();
            var clip = editor.Rider.AnimationClip!;
            var hand = editor.Skeleton.GetBoneIndexByName("hand_left");
            var loaded = editor.LoadedClip.DynamicFrames;

            // The hand is named before the arm it hangs from, which the place in model space has to allow for
            var reply = Ok(new IpcRequest
            {
                Action = "keyframe", Name = "set", Space = "model",
                Poses = [new() { Frames = [4, 6], Bones = new() { ["hand_left"] = [0.4f, 1.5f, 0.3f, .. Turned(0.5f)], ["upperarm_left"] = Turned(1) } }, new() { Frame = 9, Bones = new() { ["hand_left"] = [1, 2, 3] } }],
            });

            Assert.That(reply.Data, Is.EqualTo(new EditorRequests.EditResult(4, 0)));
            foreach (var frame in new[] { 4, 5, 6 })
            {
                Assert.That(Vector3.Distance(World(editor, frame, "hand_left").Translation, new Vector3(0.4f, 1.5f, 0.3f)), Is.LessThan(1e-4), $"frame {frame}");
                Assert.That(Vector3.Distance(Vector3.Normalize(World(editor, frame, "hand_left").Right), Matrix.CreateRotationZ(0.5f).Right), Is.LessThan(1e-3));
                Assert.That(Vector3.Distance(Vector3.Normalize(World(editor, frame, "upperarm_left").Right), Matrix.CreateRotationZ(1).Right), Is.LessThan(1e-3));
            }
            Assert.That(Vector3.Distance(World(editor, 9, "hand_left").Translation, new Vector3(1, 2, 3)), Is.LessThan(1e-4));
            Assert.That(clip.DynamicFrames[7].Position[hand], Is.EqualTo(loaded[7].Position[hand]));
            Assert.That(editor.HasUnsavedChanges, Is.True);

            Ok(new IpcRequest { Action = "keyframe", Name = "set", Poses = [new() { Frame = 7, Bones = new() { ["hand_left"] = [7, 8, 9] } }] });
            Assert.That(clip.DynamicFrames[7].Position[hand], Is.EqualTo(new Vector3(7, 8, 9)), "local, the default");

            Keyframe("undo");
            Keyframe("undo");
            Assert.That(Enumerable.Range(0, 12).Select(x => clip.DynamicFrames[x].Position[hand]), Is.EqualTo(Enumerable.Range(0, 12).Select(x => loaded[x].Position[hand])));
            Assert.That(editor.HasUnsavedChanges, Is.False, "two requests, two steps");
        }

        [Test]
        public void Set_WithAFade_EasesIntoTheFramesAroundIt()
        {
            var editor = OpenIdle();
            var hand = editor.Skeleton.GetBoneIndexByName("hand_left");
            float Moved(int frame) => editor.Rider.AnimationClip!.DynamicFrames[frame].Position[hand].X - editor.LoadedClip.DynamicFrames[frame].Position[hand].X;
            var at = editor.LoadedClip.DynamicFrames[10].Position[hand];

            var reply = Ok(new IpcRequest { Action = "keyframe", Name = "set", Fade = 3, Poses = [new() { Frame = 10, Bones = new() { ["hand_left"] = [at.X + 1, at.Y, at.Z] } }] });

            Assert.That(reply.Data, Is.EqualTo(new EditorRequests.EditResult(1, 6)));
            Assert.That(new[] { 6, 7, 8, 9, 10, 11, 12, 13, 14 }.Select(Moved), Is.EqualTo(new[] { 0, 0.15625f, 0.5f, 0.84375f, 1, 0.84375f, 0.5f, 0.15625f, 0 }).Within(1e-5));
        }

        [Test]
        public void PosesOfARange_AreWhatSetTakes()
        {
            var editor = OpenIdle();
            var bones = new[] { "hand_left", "lowerarm_left", "head" };
            var read = Poses("model", 5, 8, bones);
            Assert.That(read.Select(x => x.Frame), Is.EqualTo(new int?[] { 5, 6, 7, 8 }));
            Assert.That(read[0].Bones!["head"][1], Is.EqualTo(World(editor, 5, "head").Translation.Y).Within(1e-5));

            // The same motion again, 20 frames on
            read.ForEach(x => x.Frame += 20);
            Ok(new IpcRequest { Action = "keyframe", Name = "set", Space = "model", Poses = read });

            for (var i = 0; i < 4; i++)
                foreach (var bone in bones)
                    Assert.That(Vector3.Distance(World(editor, 25 + i, bone).Translation, World(editor, 5 + i, bone, editor.LoadedClip).Translation), Is.LessThan(1e-4), $"{bone} on frame {25 + i}");
        }

        [Test]
        public void Reach_OntoABone_KeepsTheGripTheClipHad_AfterThatBoneMoves()
        {
            var editor = OpenIdle();
            var arm = editor.Skeleton.GetBoneIndexByName("upperarm_right");
            var poses = Enumerable.Range(10, 6).Select(x =>
            {
                var r = Quaternion.Concatenate(editor.LoadedClip.DynamicFrames[x].Rotation[arm], Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.12f));
                return new IpcPose { Frame = x, Bones = new() { ["upperarm_right"] = [r.X, r.Y, r.Z, r.W] } };
            }).ToList();
            Ok(new IpcRequest { Action = "keyframe", Name = "set", Poses = poses });
            // A clip's stored rotations are not quite of length 1, which leaves a trace of scale in these
            Vector3 GripRight(int frame, AnimationClip? clip = null) => Vector3.Normalize(Grip(frame, clip).Right);
            Matrix Grip(int frame, AnimationClip? clip = null) => World(editor, frame, "hand_left", clip) * Matrix.Invert(World(editor, frame, "hand_right", clip));
            Assert.That(Vector3.Distance(Grip(12).Translation, Grip(12, editor.LoadedClip).Translation), Is.GreaterThan(0.02), "precondition: the arm took the grip away");

            var reply = (EditorRequests.ReachResult)Ok(new IpcRequest { Action = "keyframe", Name = "reach", Bone = "hand_left", Onto = "hand_right", Frames = [10, 15] }).Data!;

            Assert.That(reply.MissedBy, Is.LessThan(1e-3));
            Assert.That(reply.Turned, Is.EqualTo(new[] { "lowerarm_left", "upperarm_left" }));
            for (var frame = 10; frame <= 15; frame++)
            {
                Assert.That(Vector3.Distance(Grip(frame).Translation, Grip(frame, editor.LoadedClip).Translation), Is.LessThan(1e-3), $"frame {frame}");
                Assert.That(Vector3.Distance(GripRight(frame), GripRight(frame, editor.LoadedClip)), Is.LessThan(1e-3), $"frame {frame}");
            }

            // One grip for every frame: the hand no longer slides as it does in the clip
            Ok(new IpcRequest { Action = "keyframe", Name = "reach", Bone = "hand_left", Onto = "hand_right", GripFrame = 10, Frames = [10, 15] });
            Assert.That(Vector3.Distance(Grip(15).Translation, Grip(10).Translation), Is.LessThan(1e-3));
        }

        [Test]
        public void Reach_ForAPoint_SaysHowFarOffTheWorstFrameIs()
        {
            var editor = OpenIdle();
            var near = World(editor, 3, "hand_left").Translation + new Vector3(0, 0.05f, 0);

            var reached = (EditorRequests.ReachResult)Ok(new IpcRequest { Action = "keyframe", Name = "reach", Bone = "hand_left", Target = [near.X, near.Y, near.Z], Frame = 3 }).Data!;
            Assert.That(reached.MissedBy, Is.LessThan(1e-3));
            Assert.That(Vector3.Distance(World(editor, 3, "hand_left").Translation, near), Is.LessThan(1e-3));

            var missed = (EditorRequests.ReachResult)Ok(new IpcRequest { Action = "keyframe", Name = "reach", Bone = "hand_left", Target = [0, 10, 0], Frame = 3 }).Data!;
            Assert.That(missed.MissedBy, Is.EqualTo(Vector3.Distance(World(editor, 3, "hand_left").Translation, new Vector3(0, 10, 0))).Within(1e-4).And.GreaterThan(5));
        }

        static readonly object[] Impossible =
        [
            new object[] { new IpcRequest { Name = "set" }, "poses" },
            new object[] { new IpcRequest { Name = "set", Poses = [new() { Frame = 1, Bones = new() { ["hand_left"] = [1, 2, 3], ["no_such_bone"] = [1, 2, 3] } }] }, "no_such_bone" },
            new object[] { new IpcRequest { Name = "set", Poses = [new() { Frame = 1, Bones = new() { ["hand_left"] = [1, 2, 3] } }, new() { Frame = 9999, Bones = new() { ["hand_left"] = [1, 2, 3] } }] }, "9999" },
            new object[] { new IpcRequest { Name = "set", Poses = [new() { Frame = 1, Bones = new() { ["hand_left"] = [1, 2] } }] }, "hand_left must be" },
            new object[] { new IpcRequest { Name = "set", Poses = [new() { Frame = 1, Bones = new() { ["hand_left"] = [0, 0, 0, 0] } }] }, "no rotation" },
            new object[] { new IpcRequest { Name = "set", Space = "world", Poses = [new() { Frame = 1, Bones = new() { ["hand_left"] = [1, 2, 3] } }] }, "space" },
            new object[] { new IpcRequest { Name = "set", Fade = -1, Poses = [new() { Frame = 1, Bones = new() { ["hand_left"] = [1, 2, 3] } }] }, "fade" },
            new object[] { new IpcRequest { Name = "reach", Bone = "hand_left" }, "onto" },
            new object[] { new IpcRequest { Name = "reach", Bone = "hand_left", Target = [0, 0, 0, 1] }, "target needs a position" },
            new object[] { new IpcRequest { Name = "reach", Bone = "hand_left", Target = [0, 0, 0], End = "hand_right" }, "hand_right" },
            new object[] { new IpcRequest { Name = "reach", Bone = "hand_left", Onto = "lowerarm_left" }, "lowerarm_left" },
            new object[] { new IpcRequest { Name = "reach", Bone = "animroot", Target = [0, 0, 0] }, "animroot" },
        ];

        [TestCaseSource(nameof(Impossible))]
        public void ARequestThatCannotBeDone_SaysWhy_AndChangesNothing(IpcRequest request, string named)
        {
            var editor = OpenIdle();
            request.Action = "keyframe";

            var reply = Send(request);

            Assert.That(reply.Ok, Is.False);
            Assert.That(reply.Error, Does.Contain(named));
            Assert.That(editor.HasUnsavedChanges, Is.False);
            var hand = editor.Skeleton.GetBoneIndexByName("hand_left");
            Assert.That(editor.Rider.AnimationClip!.DynamicFrames[1].Position[hand], Is.EqualTo(editor.LoadedClip.DynamicFrames[1].Position[hand]));
        }

        [Test]
        public void SaveWithAPath_WritesTheClipThere_WithNoSaveWindow_AndReplacesOnlyWhenTold()
        {
            var editor = OpenIdle();
            Ok(new IpcRequest { Action = "keyframe", Name = "set", Poses = [new() { Frame = 2, Bones = new() { ["hand_left"] = [7, 8, 9] } }] });
            const string path = @"animations\battle\derpy\my_clip.anim";
            var pack = _runner.PackFileService.GetActiveContainer()!;

            Ok(new IpcRequest { Action = "save", Path = "Animations/Battle/Derpy/My_Clip" });

            var saved = _runner.PackFileService.FindFile(path, pack);
            Assert.That(saved, Is.Not.Null);
            var clip = new AnimationClip(AnimationFile.Create(saved!), editor.Skeleton);
            Assert.That(Vector3.Distance(clip.DynamicFrames[2].Position[editor.Skeleton.GetBoneIndexByName("hand_left")], new Vector3(7, 8, 9)), Is.LessThan(1e-3));
            Assert.That(_runner.PackFileService.FindFile(Idle, pack), Is.Null, "the clip it was made from");
            Assert.That(editor.HasUnsavedChanges, Is.False);

            var bytes = saved!.DataSource.ReadData();
            Ok(new IpcRequest { Action = "keyframe", Name = "set", Poses = [new() { Frame = 2, Bones = new() { ["hand_left"] = [1, 1, 1] } }] });
            Assert.That(Send(new IpcRequest { Action = "save", Path = path }).Error, Does.Contain(path).And.Contain("replace"));
            Assert.That(_runner.PackFileService.FindFile(path, pack)!.DataSource.ReadData(), Is.EqualTo(bytes));
            Assert.That(editor.HasUnsavedChanges, Is.True);
            Ok(new IpcRequest { Action = "save", Path = path, Replace = true });
            Assert.That(_runner.PackFileService.FindFile(path, pack)!.DataSource.ReadData(), Is.Not.EqualTo(bytes));

            _runner.PackFileDialogs.Verify(x => x.DisplaySaveDialog(It.IsAny<IPackFileService>(), It.IsAny<List<string>>()), Times.Never);
            _runner.PackFileDialogs.Setup(x => x.DisplaySaveDialog(It.IsAny<IPackFileService>(), It.IsAny<List<string>>())).Returns(new SaveDialogResult(false, null, null));
            editor.SaveAs();
            _runner.PackFileDialogs.Verify(x => x.DisplaySaveDialog(It.IsAny<IPackFileService>(), It.IsAny<List<string>>()), Times.Once, "the user's own Save as asks again");
        }

        [Test]
        public void Render_DrawsEachFrameAsked_InOneRequest_AndPlaysOnFromWhereItWas()
        {
            var editor = OpenIdle();
            Ok(new IpcRequest { Action = "keyframe", Name = "set", Poses = [new() { Frame = 20, Bones = new() { ["animroot"] = Turned(1.5f) } }] });
            Keyframe("frame", x => x.Frame = 5);
            var player = editor.Rider.Player;
            player.Play();

            var reply = Drawn.Send(_handler, _runner.GetRequiredServiceInCurrentEditorScope<GameWorld.Core.WpfWindow.IWpfGame>(),
                new IpcRequest { Action = "render", Size = 160, Views = [new() { Frame = 0, Yaw = 0 }, new() { Frame = 20, Yaw = 0 }, new() { Frame = 0, Yaw = 0 }, new() { Yaw = 0 }] });

            Assert.That(reply.Ok, Is.True, reply.Error);
            var views = (List<EditorRequests.RenderedView>)reply.Data!;
            var pictures = views.Select(x => Drawn.Pixels(x.File)).ToList();
            views.ForEach(x => File.Delete(x.File));
            Assert.That(views.Select(x => x.Frame), Is.EqualTo(new int?[] { 0, 20, 0, 5 }));
            Assert.That(Drawn.Changed(pictures[0], pictures[1]), Is.GreaterThan(500), "the frame that lies on its side");
            Assert.That(Drawn.Changed(pictures[0], pictures[2]), Is.LessThan(50));
            Assert.That((player.CurrentFrame, player.IsPlaying), Is.EqualTo((5, true)));

            var frames = editor.Rider.AnimationClip!.DynamicFrames.Count;
            Assert.That(Send(new IpcRequest { Action = "render", Views = [new() { Frame = frames }] }).Error, Is.EqualTo($"frame {frames} is outside the clip, 0 to {frames - 1}"));
        }

        [Test]
        public void ABoneNameTheSkeletonLacks_IsRefused()
        {
            Keyframe("open", x => (x.Path, x.Animation) = (KarlRmv, Idle));

            var reply = Send(new IpcRequest { Action = "keyframe", Name = "bones", Bones = ["no_such_bone"] });

            Assert.That(reply.Ok, Is.False);
            Assert.That(reply.Error, Does.Contain("no_such_bone"));
        }
    }
}
