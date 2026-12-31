using GameWorld.Core.Animation;
using GameWorld.Core.Animation.Posing;
using Microsoft.Xna.Framework;
using Shared.GameFormats.Animation;
using static GameWorld.Core.Test.Animation.Posing.TestSkeletons;

namespace GameWorld.Core.Test.Animation.Posing
{
    public class ClipCheckTests
    {
        const int Pelvis = 1, ThighLeft = 2, FootLeft = 4, HandLeft = 13;

        // A man with feet, toes 3 cm up in the bind pose as CA's are, and arms with roll bones
        static readonly GameSkeleton Man = Build([
            new("animroot", AnimationFile.BoneIndexNoParent, Vector3.Zero), new("root", 0, new Vector3(0, 0.95f, 0)),
            .. Leg("left", 0.1f, 2), .. Leg("right", -0.1f, 6), .. ArmOf("left", 0.2f, 10), .. ArmOf("right", -0.2f, 14)]);

        static Bone[] Leg(string side, float x, int first) => [new("upperleg_" + side, 1, new Vector3(x, 0, 0)), new("lowerleg_" + side, first, new Vector3(0, -0.42f, 0.02f)),
            new("foot_" + side, first + 1, new Vector3(0, -0.43f, -0.02f)), new($"toe_{side}_0", first + 2, new Vector3(0, -0.07f, 0.12f))];

        static Bone[] ArmOf(string side, float x, int first) => [new("upperarm_" + side, 1, new Vector3(x, 0.5f, 0)), new("lowerarm_" + side, first, new Vector3(x, -0.2f, 0)),
            new($"lowerarm_roll_{side}_0", first + 1, new Vector3(x / 2, 0, 0)), new("hand_" + side, first + 1, new Vector3(x, 0, 0))];

        static AnimationClip Standing(int frames = 40)
        {
            var clip = new AnimationClip();
            for (var i = 0; i < frames; i++)
                clip.DynamicFrames.Add(BindFrame(Man));
            clip.PlayTimeInSec = (frames - 1) / 20f;
            return clip;
        }

        static ClipCheck.Report Check(AnimationClip clip, AnimationClip? loaded = null) => ClipCheck.Run(Man, clip, loaded ?? Standing(clip.DynamicFrames.Count), null);

        static Quaternion About(Vector3 axis, float degrees) => Quaternion.CreateFromAxisAngle(axis, MathHelper.ToRadians(degrees));

        [Test]
        public void AManStandingStill_HasNoFindings_AndTheReportSaysWhatWasLookedAt()
        {
            var report = Check(Standing());

            Assert.That(report.Findings, Is.Empty);
            Assert.That(report.Checked, Is.EqualTo(new[] { "wrists hand_left, hand_right", "knees lowerleg_left, lowerleg_right", "feet foot_left, foot_right" }));
            Assert.That(report.Skipped, Is.EqualTo(new[] { "below the ground: no mesh that moves with the bones is shown" }));
        }

        [Test]
        public void AFootThatSlides_IsFound_WithItsFrames_AndSteppingIsNoSlide()
        {
            var clip = Standing();
            for (var i = 0; i < 40; i++)
            {
                // The left foot drags 12 cm over frames 10 to 20; the right is lifted, carried 30 cm and set down
                clip.DynamicFrames[i].Position[FootLeft] += new Vector3(0, 0, 0.12f * Math.Clamp((i - 10) / 10f, 0, 1));
                clip.DynamicFrames[i].Position[FootLeft + 4] += new Vector3(0, i is > 20 and < 30 ? 0.1f : 0, 0.3f * Math.Clamp((i - 20) / 10f, 0, 1));
            }

            var found = Check(clip).Findings.Single();

            Assert.That((found.Check, found.Bone, found.Limit, found.Unit), Is.EqualTo(("foot slide", "foot_left", 0.05f, "m")).Using<float>((a, b) => Math.Abs(a - b) < 1e-3 ? 0 : 1));
            Assert.That(found.Frames, Is.EqualTo(new[] { 15, 39 }));
            Assert.That(found.Worst, Is.EqualTo(0.12f).Within(1e-3));
            Assert.That(found.Loaded, Is.EqualTo(0).Within(1e-4));
        }

        [Test]
        public void BothFeetUp_IsFound_ButNotOneFoot_NorARiderWhoNeverStands()
        {
            var clip = Standing();
            for (var i = 5; i < 9; i++)
                clip.DynamicFrames[i].Position[Pelvis] += new Vector3(0, 0.1f, 0);
            for (var i = 20; i < 30; i++)
                clip.DynamicFrames[i].Position[FootLeft] += new Vector3(0, 0.2f, 0);
            var found = Check(clip).Findings.Single();
            Assert.That((found.Check, found.Bone, found.Frames[0], found.Frames[1]), Is.EqualTo(("feet off the ground", "foot_left, foot_right", 5, 8)));
            Assert.That(found.Worst, Is.EqualTo(0.1f).Within(1e-3));

            var rider = Standing();
            rider.DynamicFrames.ForEach(x => x.Position[Pelvis] -= new Vector3(0, 0.6f, 0));
            var report = Check(rider, rider.Clone());
            Assert.That(report.Findings, Is.Empty);
            Assert.That(report.Skipped, Has.Some.Contains("rider"));
            Assert.That(Check(rider).Findings.Select(x => x.Check), Is.Empty.Or.All.EqualTo("feet off the ground"), "a man who stood and is now sunk is looked at");
        }

        [Test]
        public void AKneeThatFlips_IsFound_ButNotABodyThatSpins()
        {
            var clip = Standing();
            for (var i = 0; i < 40; i++)
                clip.DynamicFrames[i].Rotation[0] = About(Vector3.UnitY, 80 * i);
            Assert.That(Check(clip).Findings.Where(x => x.Check == "knee flip"), Is.Empty);

            clip = Standing();
            clip.DynamicFrames[12].Rotation[ThighLeft] = About(Vector3.UnitY, 150);
            var found = Check(clip).Findings.Single(x => x.Check == "knee flip");
            Assert.That(found.Bone, Is.EqualTo("lowerleg_left"));
            Assert.That(found.Frames, Is.EqualTo(new[] { 12, 13 }));
            Assert.That(found.Worst, Is.EqualTo(150).Within(2));
        }

        [TestCase(20, false), TestCase(60, true)]
        public void AKnee_IsJudgedByTheSecond_NotByTheFrame(int framesPerSecond, bool flips)
        {
            var clip = Standing();
            clip.PlayTimeInSec = 39f / framesPerSecond;
            clip.DynamicFrames[12].Rotation[ThighLeft] = About(Vector3.UnitY, 40);

            Assert.That(Check(clip).Findings.Any(x => x.Check == "knee flip"), Is.EqualTo(flips));
        }

        [TestCase(55, false), TestCase(65, true)]
        public void AKnee_IsJudgedAlikeInAShortClip(float turned, bool flips)
        {
            var clip = Standing(4);
            clip.DynamicFrames[2].Rotation[ThighLeft] = clip.DynamicFrames[3].Rotation[ThighLeft] = About(Vector3.UnitY, turned);

            Assert.That(Check(clip).Findings.Any(x => x.Check == "knee flip"), Is.EqualTo(flips));
        }

        [Test]
        public void ARun_GoesOnOverADipOfTwoFrames_ButNotOfThree()
        {
            var clip = Standing();
            foreach (var frame in new[] { 5, 6, 9, 13 })
                clip.DynamicFrames[frame].Rotation[HandLeft] = About(Vector3.UnitZ, 95);

            Assert.That(Check(clip).Findings.Select(x => (x.Frames[0], x.Frames[1])), Is.EquivalentTo(new[] { (5, 9), (13, 13) }));
        }

        [Test]
        public void ATwist_IsNotReadOnAWristThatIsBentTooFarToTell()
        {
            var clip = Standing();
            clip.DynamicFrames[3].Rotation[HandLeft] = About(Vector3.UnitZ, 65) * About(Vector3.UnitX, 150);

            Assert.That(Check(clip).Findings, Is.Empty);
        }

        [Test]
        public void WristsAndSleeves_AreHeldToWhatCaDoes_OnBothSides()
        {
            var clip = Standing();
            clip.DynamicFrames[3].Rotation[HandLeft] = About(Vector3.UnitZ, 95);
            clip.DynamicFrames[10].Rotation[HandLeft] = About(Vector3.UnitX, 145);
            clip.DynamicFrames[10].Rotation[HandLeft - 1] = About(Vector3.UnitX, 145);
            // The same turn is inward on the right hand
            clip.DynamicFrames[20].Rotation[HandLeft + 4] = About(-Vector3.UnitX, 100);
            clip.DynamicFrames[20].Rotation[HandLeft + 3] = About(-Vector3.UnitX, 100);
            clip.DynamicFrames[30].Rotation[HandLeft] = About(Vector3.UnitX, 100);

            var found = Check(clip).Findings.Select(x => (x.Check, x.Bone, x.Frame, Worst: MathF.Round(x.Worst), Limit: MathF.Round(x.Limit))).OrderBy(x => x.Frame);

            Assert.That(found, Is.EqualTo(new[] { ("wrist bend", "hand_left", 3, 95f, 80f), ("wrist twist", "hand_left", 10, 145f, 135f),
                ("wrist twist", "hand_right", 20, -100f, -55f), ("sleeve twist", "hand_left", 30, 100f, 90f) }));
        }

        [Test]
        public void WhatTheLoadedClipHadToo_ComesAfterWhatIsNew_WithItsOwnValue()
        {
            var loaded = Standing();
            loaded.DynamicFrames[3].Rotation[HandLeft] = About(Vector3.UnitZ, 150);
            var clip = loaded.Clone();
            clip.DynamicFrames[20].Rotation[HandLeft] = About(Vector3.UnitZ, 90);

            var found = Check(clip, loaded).Findings;
            Assert.That(found.Select(x => (x.Frame, MathF.Round(x.Worst), MathF.Round(x.Loaded!.Value))), Is.EqualTo(new[] { (20, 90f, 0f), (3, 150f, 150f) }));

            clip.DynamicFrames.RemoveAt(39);
            var report = Check(clip, loaded);
            Assert.That(report.Findings.Select(x => x.Loaded), Is.All.Null);
            Assert.That(report.Skipped, Has.Some.Contains("added or removed"));
        }
    }
}
