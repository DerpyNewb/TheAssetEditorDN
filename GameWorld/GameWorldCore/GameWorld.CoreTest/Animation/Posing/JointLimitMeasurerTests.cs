using GameWorld.Core.Animation;
using GameWorld.Core.Animation.Posing;
using Microsoft.Xna.Framework;

namespace GameWorld.Core.Test.Animation.Posing
{
    public class JointLimitMeasurerTests
    {
        const int Lower = TestSkeletons.Lower;   // its axis is +X, toward the hand
        static readonly float Margin = MathHelper.ToRadians(5);

        /// <summary>A clip with one frame per twist of the lower arm, everything else at bind.</summary>
        static AnimationClip TwistClip(GameSkeleton skeleton, params float[] twists)
        {
            var clip = new AnimationClip();
            foreach (var twist in twists)
            {
                var frame = TestSkeletons.BindFrame(skeleton);
                frame.Rotation[Lower] = skeleton.Rotation[Lower] * SwingTwist.Compose(twist, Vector2.Zero, Vector3.UnitX);
                clip.DynamicFrames.Add(frame);
            }
            return clip;
        }

        [Test]
        public void KnownRange_IsMeasuredPlusTheMargin()
        {
            var skeleton = TestSkeletons.Arm();

            var limits = JointLimitMeasurer.Measure(skeleton, [TwistClip(skeleton, -0.4f, 0.1f, 0.6f)]);

            Assert.That(limits.TryGet(Lower, out var limit), Is.True);
            Assert.That(limit.TwistCenter, Is.EqualTo(0.1f).Within(1e-4f));
            Assert.That(limit.TwistHalfWidth, Is.EqualTo(0.5f + Margin).Within(1e-4f));
            Assert.That(limit.SwingMin.X, Is.EqualTo(-Margin).Within(1e-4f), "no swing was seen, so the range is the margin");
            Assert.That(limit.SwingMax.Y, Is.EqualTo(Margin).Within(1e-4f));
        }

        [Test]
        public void TwistStraddlingPi_GivesTheNarrowRange()
        {
            var skeleton = TestSkeletons.Arm();

            var limits = JointLimitMeasurer.Measure(skeleton, [TwistClip(skeleton, 3.0f, -3.0f, 3.1f)]);

            Assert.That(limits.TryGet(Lower, out var limit), Is.True);
            // 3.0 to -3.0 the short way round passes through pi: 0.283 wide, centred 3.0 + 0.1416.
            Assert.That(SwingTwist.WrapAngle(limit.TwistCenter - (3.0f + (MathF.Tau - 6.0f) / 2)), Is.EqualTo(0).Within(1e-4f));
            Assert.That(limit.TwistHalfWidth, Is.EqualTo((MathF.Tau - 6.0f) / 2 + Margin).Within(1e-4f));
        }

        [Test]
        public void TwistAllTheWayRound_IsFree()
        {
            var skeleton = TestSkeletons.Arm();
            var twists = Enumerable.Range(0, 72).Select(i => SwingTwist.WrapAngle(i * MathF.Tau / 72)).ToArray();

            var limits = JointLimitMeasurer.Measure(skeleton, [TwistClip(skeleton, twists)]);

            Assert.That(limits.TryGet(Lower, out var limit), Is.True);
            Assert.That(limit.TwistIsFree, Is.True, "the largest gap is 5 degrees, so the range plus a 5 degree margin each side covers the circle");
        }

        // A few matched deaths and rider clips turned the spine of humanoid03 116 degrees either way, and nearly freed every joint
        [Test]
        public void TheFewClipsThatGoFurthest_AreLeftOutOfARange_AtEachEnd()
        {
            var skeleton = TestSkeletons.Arm();
            (float From, float To) RangeAmong(int clips)
            {
                AnimationClip[] far = [TwistClip(skeleton, 0, -1.5f), TwistClip(skeleton, 0, -1.2f), TwistClip(skeleton, 0, 2), TwistClip(skeleton, 0, 1.8f)];
                var limits = JointLimitMeasurer.Measure(skeleton, far.Concat(Enumerable.Repeat(TwistClip(skeleton, -0.4f, 0.1f, 0.6f), clips - far.Length)), 0);
                limits.TryGet(Lower, out var limit);
                return (limit.TwistCenter - limit.TwistHalfWidth, limit.TwistCenter + limit.TwistHalfWidth);
            }

            foreach (var (clips, from, to) in new[] { (49, -1.5f, 2), (99, -1.2f, 1.8f), (100, -0.4f, 0.6f) })
            {
                var range = RangeAmong(clips);
                Assert.That(range.From, Is.EqualTo(from).Within(1e-3f), $"of {clips}");
                Assert.That(range.To, Is.EqualTo(to).Within(1e-3f), $"of {clips}");
            }
        }

        [Test]
        public void TheFewClipsThatSwingFurthest_AreLeftOutToo()
        {
            var skeleton = TestSkeletons.Arm();
            AnimationClip Swing(params Vector2[] swings)
            {
                var clip = TwistClip(skeleton, new float[swings.Length]);
                for (var i = 0; i < swings.Length; i++)
                    clip.DynamicFrames[i].Rotation[Lower] = skeleton.Rotation[Lower] * SwingTwist.Compose(0, swings[i], Vector3.UnitX);
                return clip;
            }

            var limits = JointLimitMeasurer.Measure(skeleton, Enumerable.Repeat(Swing(new(-0.1f, -0.2f), new(0.3f, 0.4f)), 49).Append(Swing(new(-1, -1.1f), new(1.2f, 1.3f))), 0);

            Assert.That(limits.TryGet(Lower, out var limit), Is.True);
            Assert.That(Vector2.Distance(limit.SwingMin, new Vector2(-0.1f, -0.2f)), Is.LessThan(1e-3f));
            Assert.That(Vector2.Distance(limit.SwingMax, new Vector2(0.3f, 0.4f)), Is.LessThan(1e-3f));
        }

        [Test]
        public void ClipsOnBothSidesOfPi_GiveTheNarrowRange()
        {
            var skeleton = TestSkeletons.Arm();

            var limits = JointLimitMeasurer.Measure(skeleton, [TwistClip(skeleton, 2.9f, 3.0f), TwistClip(skeleton, -3.0f, -2.9f)], 0);

            Assert.That(limits.TryGet(Lower, out var limit), Is.True);
            Assert.That(MathF.Abs(limit.TwistCenter), Is.EqualTo(MathF.PI).Within(1e-3f));
            Assert.That(limit.TwistHalfWidth, Is.EqualTo(MathF.PI - 2.9f).Within(1e-3f));
        }

        [Test]
        public void BoneNoClipMoves_HasNoLimit()
        {
            var skeleton = TestSkeletons.Arm();

            var limits = JointLimitMeasurer.Measure(skeleton, [TwistClip(skeleton, -0.4f, 0.6f)]);

            Assert.That(limits.TryGet(TestSkeletons.Other, out _), Is.False);
            Assert.That(limits.TryGet(TestSkeletons.Upper, out _), Is.False);
        }

        [Test]
        public void ClipWithAnotherBoneCount_IsSkipped()
        {
            var skeleton = TestSkeletons.Arm();
            var stranger = TwistClip(skeleton, 2.0f);
            foreach (var frame in stranger.DynamicFrames)
            {
                frame.Rotation.RemoveAt(frame.Rotation.Count - 1);
                frame.Position.RemoveAt(frame.Position.Count - 1);
                frame.Scale.RemoveAt(frame.Scale.Count - 1);
            }

            var limits = JointLimitMeasurer.Measure(skeleton, [TwistClip(skeleton, -0.4f, 0.6f), stranger]);

            Assert.That(limits.TryGet(Lower, out var limit), Is.True);
            Assert.That(limit.TwistCenter, Is.EqualTo(0.1f).Within(1e-4f));
        }

        [Test]
        public void Cancelled_Throws()
        {
            var skeleton = TestSkeletons.Arm();
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();

            Assert.Throws<OperationCanceledException>(() => JointLimitMeasurer.Measure(skeleton, [TwistClip(skeleton, 0.1f)], cancel: cancel.Token));
        }
    }
}
