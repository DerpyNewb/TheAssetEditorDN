using GameWorld.Core.Animation;
using GameWorld.Core.Animation.Posing;
using GameWorld.Core.Commands.Bone;
using Microsoft.Xna.Framework;
using static GameWorld.Core.Test.Animation.Posing.TestSkeletons;

namespace GameWorld.Core.Test.Animation.Posing
{
    public class WristTests
    {
        const int Shoulder = 2, Forearm = 3, RollBone = 4, HandBone = 5;

        // The right arm points the other way, as CA's do
        static GameSkeleton HumanArm(string side = "left", string who = "") => Build(
            new("animroot", Shared.GameFormats.Animation.AnimationFile.BoneIndexNoParent, Vector3.Zero), new(who + "spine_2", 0, Vector3.UnitY),
            new(who + "upperarm_" + side, 1, new Vector3(0.2f, 0, 0)), new(who + "lowerarm_" + side, Shoulder, new Vector3(0.3f, 0, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitY, -0.9f)),
            new($"{who}lowerarm_roll_{side}_0", Forearm, new Vector3(0.15f, 0, 0)), new(who + "hand_" + side, Forearm, new Vector3(0.3f, 0, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.4f)));

        static AnimationClip Clip(GameSkeleton skeleton, int frames)
        {
            var clip = new AnimationClip();
            for (var i = 0; i < frames; i++)
                clip.DynamicFrames.Add(BindFrame(skeleton));
            return clip;
        }

        // The hand turned about the forearm (local X) and then bent away from it
        static Quaternion HandAt(GameSkeleton skeleton, float twist, float bend) => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathHelper.ToRadians(bend))
            * Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathHelper.ToRadians(twist)) * skeleton.Rotation[HandBone];

        static Quaternion InModel(AnimationClip.KeyFrame frame, GameSkeleton skeleton, Quaternion local) =>
            Quaternion.Concatenate(local, PoseEdit.Read(frame, skeleton, Forearm, modelSpace: true).Rotation);

        [TestCase("left", 40), TestCase("right", -40)]
        public void TheTwist_IsOutwardOnBothSides_AndTheBendIsApartFromIt(string side, float outward)
        {
            var skeleton = HumanArm(side);
            var wrist = Wrist.Of(skeleton, HandBone)!;
            var frame = BindFrame(skeleton);
            Assert.That(wrist.Measure(frame).Bend, Is.LessThan(0.01f));

            frame.Rotation[HandBone] = HandAt(skeleton, 40, 25);

            Assert.That(wrist.Measure(frame).Twist, Is.EqualTo(outward).Within(0.05f));
            Assert.That(wrist.Measure(frame).Bend, Is.EqualTo(25).Within(0.05f));
        }

        [Test]
        public void OnlyAHumanoidHandHasAWrist_WhateverStandsBeforeItsName()
        {
            Assert.That(Wrist.Of(HumanArm("right", "bk_"), HandBone)?.Roll, Is.EqualTo(RollBone));
            Assert.That(Wrist.Of(HumanArm(), Forearm), Is.Null);
            Assert.That(Wrist.Of(Arm(), Hand), Is.Null, "a hand on no lowerarm");
        }

        [TestCase("left", true), TestCase("right", true), TestCase("left", false)]
        public void Reach_TurnsTheRollBoneWithTheHand(string side, bool easeWrist)
        {
            var skeleton = HumanArm(side);
            var wrist = Wrist.Of(skeleton, HandBone)!;
            var clip = Clip(skeleton, 1);
            var frame = clip.DynamicFrames[0];
            frame.Rotation[RollBone] = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.3f);
            var apart = wrist.Measure(frame).Twist - wrist.RollTwist(frame);
            var out50 = side == "left" ? 50 : -50;

            PoseEdit.ReachAcross(clip, skeleton, HandBone, Shoulder, [new(0, At(frame, skeleton, HandBone), InModel(frame, skeleton, HandAt(skeleton, out50, 10)))], null, easeWrist);

            Assert.That(wrist.Measure(frame).Twist, Is.EqualTo(50).Within(0.1f));
            Assert.That(wrist.Measure(frame).Twist - wrist.RollTwist(frame), Is.EqualTo(apart).Within(0.1f));
        }

        [Test]
        public void Reach_SwingsTheElbow_ToEaseAWristPastItsRange_AndTheHandStaysAsAsked()
        {
            var skeleton = HumanArm();
            var (eased, bare) = (Clip(skeleton, 1), Clip(skeleton, 1));
            var at = At(eased.DynamicFrames[0], skeleton, HandBone);
            var facing = InModel(eased.DynamicFrames[0], skeleton, HandAt(skeleton, 0, 85));
            ReachGoal[] goals = [new(0, at, facing)];

            var easedWrist = PoseEdit.ReachAcross(eased, skeleton, HandBone, Shoulder, goals, null, easeWrist: true).Wrist!;
            var bareWrist = PoseEdit.ReachAcross(bare, skeleton, HandBone, Shoulder, goals, null, easeWrist: false).Wrist!;

            Assert.That((bareWrist.Bend, bareWrist.Unusual, bareWrist.ElbowTurned), Is.EqualTo((85f, true, 0f)).Using<float>((a, b) => Math.Abs(a - b) < 0.1f ? 0 : 1));
            Assert.That(easedWrist.Bend, Is.LessThan(75));
            Assert.That(easedWrist.Unusual, Is.False);
            Assert.That(easedWrist.ElbowTurned, Is.InRange(5, 45));
            Assert.That(Vector3.Distance(At(eased.DynamicFrames[0], skeleton, HandBone), at), Is.LessThan(1e-3f));
            Assert.That(AngleBetween(PoseEdit.Read(eased.DynamicFrames[0], skeleton, HandBone, modelSpace: true).Rotation, facing), Is.LessThan(2e-3f));
        }

        [Test]
        public void TheElbow_SwingsSmoothlyAndToOneSide_AsAWristGoesPastItsRange()
        {
            var skeleton = HumanArm();
            var clip = Clip(skeleton, 30);
            var at = At(clip.DynamicFrames[0], skeleton, HandBone);
            var elbow = At(clip.DynamicFrames[0], skeleton, Forearm);
            var goals = Enumerable.Range(0, 30).Select(x => new ReachGoal(x, at, InModel(clip.DynamicFrames[x], skeleton, HandAt(skeleton, 0, 45 + x)))).ToList();

            PoseEdit.ReachAcross(clip, skeleton, HandBone, Shoulder, goals, null, easeWrist: true);

            var elbows = clip.DynamicFrames.Select(x => At(x, skeleton, Forearm)).ToList();
            Assert.That(elbows.Take(15).Select(x => Vector3.Distance(x, elbow)), Is.All.LessThan(1e-4f), "within its range the wrist needs no help");
            Assert.That(Vector3.Distance(elbows[^1], elbow), Is.GreaterThan(0.02f));
            Assert.That(elbows.Zip(elbows.Skip(1), Vector3.Distance), Is.All.LessThan(0.015f));
        }

        [Test]
        public void AHandGivenNoRotation_TurnsBackToWhatAWristDoes_AndOneThatWasFurther_StaysThere()
        {
            var skeleton = HumanArm();
            var clip = Clip(skeleton, 2);
            // Reaching up and over with the hand still facing as it did would fold the wrist
            var target = At(clip.DynamicFrames[0], skeleton, Shoulder) + new Vector3(-0.35f, 0.3f, 0.1f);
            var bare = clip.Clone();
            clip.DynamicFrames[1].Rotation[HandBone] = HandAt(skeleton, 0, 100);
            var wrist = Wrist.Of(skeleton, HandBone)!;

            PoseEdit.ReachAcross(bare, skeleton, HandBone, Shoulder, [new(0, target, null)], null, easeWrist: false);
            PoseEdit.ReachAcross(clip, skeleton, HandBone, Shoulder, [new(0, target, null)], null, easeWrist: true);
            Assert.That(wrist.Measure(bare.DynamicFrames[0]).Bend, Is.GreaterThan(80), "precondition");
            Assert.That(wrist.Measure(clip.DynamicFrames[0]).Bend, Is.LessThanOrEqualTo(60.1f));
            Assert.That(Vector3.Distance(At(clip.DynamicFrames[0], skeleton, HandBone), target), Is.LessThan(1e-3f));

            var there = At(clip.DynamicFrames[1], skeleton, HandBone);
            PoseEdit.ReachAcross(clip, skeleton, HandBone, Shoulder, [new(1, there, null)], null, easeWrist: true);
            Assert.That(wrist.Measure(clip.DynamicFrames[1]).Bend, Is.EqualTo(100).Within(0.1f));
        }
    }
}
