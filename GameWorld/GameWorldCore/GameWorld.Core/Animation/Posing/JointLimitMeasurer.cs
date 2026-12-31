using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.Xna.Framework;

namespace GameWorld.Core.Animation.Posing
{
    /// <summary>
    /// Joint limits measured from clips: each bone may turn as far as nearly all of the clips turn it, plus a margin. CA's skeletons
    /// store no limits, so CA's own clips are the best record of how far each joint is meant to bend.
    /// </summary>
    public static class JointLimitMeasurer
    {
        /// <summary>A bone whose twist and swing never span more than this, in radians, is treated as never moving.</summary>
        public const float StillEpsilon = 1e-4f;

        // One clip in this many is left out at each end of a range. A few matched deaths and rider clips fold a joint past anything
        // it is meant to do: among the 862 clips of humanoid03 they alone opened the spine to 116 degrees of twist either way.
        const int ClipsPerOutlier = 50;

        public static JointLimits Measure(GameSkeleton skeleton, IEnumerable<AnimationClip> clips, float? marginRadians = null, CancellationToken cancel = default)
        {
            var margin = marginRadians ?? MathHelper.ToRadians(5);
            var boneCount = skeleton.BoneCount;
            var axes = new Vector3[boneCount];
            var bindInverse = new Quaternion[boneCount];
            var bones = new BoneRange[boneCount];
            for (var bone = 0; bone < boneCount; bone++)
            {
                axes[bone] = SwingTwist.BoneAxis(skeleton, bone);
                bindInverse[bone] = Quaternion.Inverse(skeleton.Rotation[bone]);
                bones[bone] = new BoneRange();
            }

            foreach (var clip in clips)
            {
                cancel.ThrowIfCancellationRequested();
                var frames = clip.DynamicFrames.Where(x => x.Rotation.Count == boneCount).ToList();
                if (frames.Count == 0)
                    continue;
                for (var bone = 0; bone < boneCount; bone++)
                    bones[bone].AddClip(frames.Select(x => bindInverse[bone] * x.Rotation[bone]), axes[bone]);
            }
            cancel.ThrowIfCancellationRequested();

            var limits = new Dictionary<int, BoneLimit>();
            for (var bone = 0; bone < boneCount; bone++)
            {
                var limit = bones[bone].ToLimit(margin);
                if (limit != null)
                    limits[bone] = limit;
            }
            return new JointLimits(skeleton.SkeletonName, limits);
        }

        sealed class BoneRange
        {
            readonly List<(float Min, float Max)> _twist = [], _swingX = [], _swingY = [];

            public void AddClip(IEnumerable<Quaternion> turns, Vector3 axis)
            {
                var min = new Vector3(float.MaxValue);
                var max = new Vector3(float.MinValue);
                float? previous = null;
                foreach (var turn in turns)
                {
                    SwingTwist.Decompose(turn, axis, out var twist, out var swing);
                    // Followed across +-pi, so the range is the way the bone went and not the way round the other side
                    if (previous is { } last)
                        twist = last + SwingTwist.WrapAngle(twist - last);
                    previous = twist;
                    min = Vector3.Min(min, new Vector3(twist, swing.X, swing.Y));
                    max = Vector3.Max(max, new Vector3(twist, swing.X, swing.Y));
                }
                _twist.Add((min.X, max.X));
                _swingX.Add((min.Y, max.Y));
                _swingY.Add((min.Z, max.Z));
            }

            public BoneLimit? ToLimit(float margin)
            {
                if (_twist.Count == 0)
                    return null;

                // Every clip's twist is put on the turn of the circle nearest the clips' mean direction, or two that meet at pi
                // would span the whole circle between them.
                var middles = _twist.Select(x => (x.Min + x.Max) / 2).ToList();
                var mean = MathF.Atan2(middles.Sum(MathF.Sin), middles.Sum(MathF.Cos));
                var twist = WithoutOutliers(_twist.Zip(middles, (x, middle) =>
                {
                    var moved = mean + SwingTwist.WrapAngle(middle - mean) - middle;
                    return (x.Min + moved, x.Max + moved);
                }).ToList());
                var swingX = WithoutOutliers(_swingX);
                var swingY = WithoutOutliers(_swingY);

                var width = twist.Max - twist.Min;
                if (width <= StillEpsilon && swingX.Max - swingX.Min <= StillEpsilon && swingY.Max - swingY.Min <= StillEpsilon)
                    return null;

                var halfWidth = MathF.Min(MathF.PI, width / 2 + margin);
                return new BoneLimit(SwingTwist.WrapAngle(twist.Min + width / 2), halfWidth,
                    new Vector2(swingX.Min - margin, swingY.Min - margin), new Vector2(swingX.Max + margin, swingY.Max + margin));
            }

            static (float Min, float Max) WithoutOutliers(List<(float Min, float Max)> clips)
            {
                var skipped = clips.Count / ClipsPerOutlier;
                return (clips.Select(x => x.Min).Order().ElementAt(skipped), clips.Select(x => x.Max).OrderDescending().ElementAt(skipped));
            }
        }
    }
}
