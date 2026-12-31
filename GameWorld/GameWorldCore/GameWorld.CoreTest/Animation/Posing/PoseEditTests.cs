using GameWorld.Core.Animation;
using GameWorld.Core.Animation.Posing;
using GameWorld.Core.Commands.Bone;
using Microsoft.Xna.Framework;
using static GameWorld.Core.Test.Animation.Posing.TestSkeletons;

namespace GameWorld.Core.Test.Animation.Posing
{
    public class PoseEditTests
    {
        static Quaternion Turn(float x, float y, float z) => Quaternion.CreateFromYawPitchRoll(y, x, z);

        static AnimationClip.KeyFrame Posed(GameSkeleton skeleton)
        {
            var frame = BindFrame(skeleton);
            frame.Position[Root] = new Vector3(0.3f, 0, -2);
            frame.Rotation[Pelvis] = Turn(0.2f, 1.1f, -0.4f);
            frame.Rotation[Upper] = Turn(-0.7f, 0.3f, 0.5f);
            frame.Rotation[Lower] = Turn(0.1f, -0.9f, 0.2f);
            return frame;
        }

        [Test]
        public void ModelSpace_ReadsBackWhatWasWritten_WhateverTheParentsDo()
        {
            var skeleton = Arm();
            var frame = Posed(skeleton);
            var (position, rotation) = (new Vector3(1.5f, 2, 0.4f), Turn(0.6f, -0.2f, 1.3f));

            PoseEdit.Write(frame, skeleton, Hand, position, rotation, modelSpace: true);

            // Checked against the matrices the game's view is drawn from, not against Read alone
            var world = TransformBoneCommand.WorldTransform(frame, skeleton, Hand);
            Assert.That(Vector3.Distance(world.Translation, position), Is.LessThan(1e-5f));
            Assert.That(Vector3.Distance(world.Up, Matrix.CreateFromQuaternion(rotation).Up), Is.LessThan(1e-5f));
            Assert.That(Vector3.Distance(world.Right, Matrix.CreateFromQuaternion(rotation).Right), Is.LessThan(1e-5f));
            var read = PoseEdit.Read(frame, skeleton, Hand, modelSpace: true);
            Assert.That(Vector3.Distance(read.Position, position), Is.LessThan(1e-5f));
            Assert.That(AngleBetween(read.Rotation, rotation), Is.LessThan(1e-3f));
        }

        [Test]
        public void AValueLeftOut_KeepsTheOneInTheKey()
        {
            var skeleton = Arm();
            var frame = Posed(skeleton);
            var rotation = frame.Rotation[Hand];
            PoseEdit.Write(frame, skeleton, Hand, new Vector3(1, 1, 1), null, modelSpace: true);
            Assert.That(frame.Rotation[Hand], Is.EqualTo(rotation));

            var position = frame.Position[Hand];
            PoseEdit.Write(frame, skeleton, Hand, null, Turn(0, 0, 1), modelSpace: false);
            Assert.That(frame.Position[Hand], Is.EqualTo(position));
            Assert.That(AngleBetween(frame.Rotation[Hand], Turn(0, 0, 1)), Is.LessThan(1e-3f));
        }

        [Test]
        public void Fade_InALoop_CarriesOnRoundTheEnd_AndTheLastFrameStaysTheFirst()
        {
            var skeleton = Arm();
            float[] Moved(int[] written, bool loops)
            {
                var clip = new AnimationClip();
                for (var i = 0; i < 12; i++)
                    clip.DynamicFrames.Add(BindFrame(skeleton));
                var touched = PoseEdit.FramesWithin(3, written, 12, loops);
                var before = touched.ToDictionary(x => x, x => clip.DynamicFrames[x].Clone());
                foreach (var frame in written)
                    clip.DynamicFrames[frame].Position[Hand] += Vector3.UnitY;
                PoseEdit.Fade(clip, before, new Dictionary<int, SortedSet<int>> { [Hand] = [.. written] }, 3, loops);
                return clip.DynamicFrames.Select(x => x.Position[Hand].Y).ToArray();
            }
            const float a = 0.84375f, b = 0.5f, c = 0.15625f;

            Assert.That(Moved([1], loops: false), Is.EqualTo(new[] { a, 1, a, b, c, 0, 0, 0, 0, 0, 0, 0 }).Within(1e-5));
            Assert.That(Moved([1], loops: true), Is.EqualTo(new[] { a, 1, a, b, c, 0, 0, 0, 0, c, b, a }).Within(1e-5));
            Assert.That(Moved([0], loops: true), Is.EqualTo(new[] { 1, a, b, c, 0, 0, 0, 0, c, b, a, 1 }).Within(1e-5));
            Assert.That(Moved([11], loops: true), Is.EqualTo(new[] { 1, a, b, c, 0, 0, 0, 0, c, b, a, 1 }).Within(1e-5));
            Assert.That(Moved([1, 10], loops: true)[0], Is.EqualTo(1).Within(1e-5), "halfway from one change to the same one");
        }

        [Test]
        public void AClipLoops_WhenItEndsOnThePoseItStartsWith_WhereverItWalkedTo()
        {
            var skeleton = Arm();
            var clip = new AnimationClip();
            for (var i = 0; i < 5; i++)
                clip.DynamicFrames.Add(BindFrame(skeleton));
            clip.DynamicFrames[2].Rotation[Upper] = Turn(1, 0, 0);
            clip.DynamicFrames[4].Position[Root] = new Vector3(0, 0, 3);
            Assert.That(PoseEdit.Loops(clip, skeleton), Is.True);

            clip.DynamicFrames[4].Rotation[Upper] = Turn(0.05f, 0, 0);
            Assert.That(PoseEdit.Loops(clip, skeleton), Is.False);
            clip.DynamicFrames[4] = BindFrame(skeleton);
            clip.DynamicFrames[4].Position[Pelvis] += new Vector3(0, 0.01f, 0);
            Assert.That(PoseEdit.Loops(clip, skeleton), Is.False);
        }

        [Test]
        public void AClipLoops_WhateverItsPropBonesDo()
        {
            // CA leaves the prop bones a clip does not use wherever they were
            var skeleton = Build(new("animroot", Shared.GameFormats.Animation.AnimationFile.BoneIndexNoParent, Vector3.Zero), new("root", 0, Vector3.UnitY),
                new("spine_0", 1, Vector3.UnitY), new("be_prop_0", 0, Vector3.UnitX));
            var clip = new AnimationClip();
            for (var i = 0; i < 5; i++)
                clip.DynamicFrames.Add(BindFrame(skeleton));
            clip.DynamicFrames[4].Position[3] += new Vector3(0, 0, 2);
            clip.DynamicFrames[4].Rotation[3] = Turn(1, 0, 0);
            Assert.That(PoseEdit.Loops(clip, skeleton), Is.True);

            clip.DynamicFrames[4].Position[2] += new Vector3(0, 0, 0.02f);
            Assert.That(PoseEdit.Loops(clip, skeleton), Is.False);
        }

        [Test]
        public void Reach_PutsTheBoneOnTheTarget_AndKeepsTheWayItFaced()
        {
            var skeleton = Arm();
            var frame = Posed(skeleton);
            var faced = PoseEdit.Read(frame, skeleton, Hand, modelSpace: true).Rotation;
            var target = At(frame, skeleton, Upper) + new Vector3(0.4f, -0.9f, 0.6f);

            var miss = PoseEdit.Reach(frame, skeleton, new Pin(Hand, Upper, target), null, null);

            Assert.That(miss, Is.LessThan(1e-3f));
            Assert.That(Vector3.Distance(At(frame, skeleton, Hand), target), Is.LessThan(1e-3f));
            Assert.That(AngleBetween(PoseEdit.Read(frame, skeleton, Hand, modelSpace: true).Rotation, faced), Is.LessThan(2e-3f));
        }

        [Test]
        public void Reach_ForAPointTooFarAway_SaysHowFarOffItEnded()
        {
            var skeleton = Arm();
            var frame = Posed(skeleton);
            var target = At(frame, skeleton, Upper) + Vector3.Normalize(new Vector3(1, 2, 3)) * 5;

            // The arm is 2 long
            Assert.That(PoseEdit.Reach(frame, skeleton, new Pin(Hand, Upper, target), null, null), Is.EqualTo(3).Within(0.01));
        }

        // Ten frames that already move, with some of them written: what the frames around them become.
        static (AnimationClip Clip, Dictionary<int, AnimationClip.KeyFrame> Before) Faded(int fade, params (int Frame, Vector3 Move, float Turn)[] writes)
        {
            var clip = new AnimationClip();
            for (var i = 0; i < 10; i++)
            {
                var frame = BindFrame(Arm());
                frame.Position[Hand] = new Vector3(i, 0, 0);
                frame.Rotation[Hand] = Quaternion.CreateFromAxisAngle(Vector3.UnitY, i * 0.1f);
                clip.DynamicFrames.Add(frame);
            }
            var before = Enumerable.Range(0, 10).ToDictionary(x => x, x => clip.DynamicFrames[x].Clone());
            foreach (var (frame, move, turn) in writes)
            {
                clip.DynamicFrames[frame].Position[Hand] += move;
                clip.DynamicFrames[frame].Rotation[Hand] = Quaternion.Concatenate(clip.DynamicFrames[frame].Rotation[Hand], Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn));
            }
            PoseEdit.Fade(clip, before, new Dictionary<int, SortedSet<int>> { [Hand] = [.. writes.Select(x => x.Frame)] }, fade);
            return (clip, before);
        }

        static float Moved((AnimationClip Clip, Dictionary<int, AnimationClip.KeyFrame> Before) x, int frame) => x.Clip.DynamicFrames[frame].Position[Hand].Y - x.Before[frame].Position[Hand].Y;
        static float Turned((AnimationClip Clip, Dictionary<int, AnimationClip.KeyFrame> Before) x, int frame) => AngleBetween(x.Clip.DynamicFrames[frame].Rotation[Hand], x.Before[frame].Rotation[Hand]);

        [Test]
        public void Fade_EasesTheChangeOut_OnTopOfTheMotionThatIsThere()
        {
            var faded = Faded(3, (5, Vector3.UnitY, 0.8f));

            // Smoothstep at a quarter, a half and three quarters of the way
            foreach (var side in new[] { -1, 1 })
            {
                Assert.That(Moved(faded, 5 + side), Is.EqualTo(0.84375f).Within(1e-5));
                Assert.That(Moved(faded, 5 + 2 * side), Is.EqualTo(0.5f).Within(1e-5));
                Assert.That(Moved(faded, 5 + 3 * side), Is.EqualTo(0.15625f).Within(1e-5));
                Assert.That(Moved(faded, 5 + 4 * side), Is.EqualTo(0));
                Assert.That(Turned(faded, 5 + 2 * side), Is.EqualTo(0.4f).Within(1e-3));
            }
            Assert.That(Enumerable.Range(0, 10).Select(x => faded.Clip.DynamicFrames[x].Position[Hand].X), Is.EqualTo(Enumerable.Range(0, 10)), "the clip's own motion");
            Assert.That(Moved(faded, 5), Is.EqualTo(1), "the written frame itself");
        }

        [Test]
        public void Fade_BetweenTwoWrittenFrames_HandsOverFromOneToTheOther()
        {
            var same = Faded(8, (2, Vector3.UnitY, 0.8f), (6, Vector3.UnitY, 0.8f));
            foreach (var frame in new[] { 3, 4, 5 })
            {
                Assert.That(Moved(same, frame), Is.EqualTo(1).Within(1e-5), $"frame {frame}: the same change on both sides holds between them");
                Assert.That(Turned(same, frame), Is.EqualTo(0.8f).Within(2e-3));
            }

            var other = Faded(8, (2, Vector3.UnitY, 0), (6, Vector3.UnitY * -1, 0));
            Assert.That(Moved(other, 4), Is.EqualTo(0).Within(1e-5), "halfway from one to the other");
            Assert.That(Moved(other, 3), Is.EqualTo(0.6875f).Within(1e-5));
        }

        [Test]
        public void Fade_Of0_LeavesTheOtherFramesAlone()
        {
            var cut = Faded(0, (5, Vector3.UnitY, 0.8f));

            Assert.That(Enumerable.Range(0, 10).Where(x => x != 5).Select(x => Moved(cut, x)), Is.All.EqualTo(0));
        }
    }
}
