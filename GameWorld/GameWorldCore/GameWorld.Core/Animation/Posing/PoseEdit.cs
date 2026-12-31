using System;
using System.Collections.Generic;
using System.Linq;
using GameWorld.Core.Commands.Bone;
using Microsoft.Xna.Framework;
using static GameWorld.Core.Animation.AnimationClip;

namespace GameWorld.Core.Animation.Posing
{
    /// <summary>Reads and writes bones by value, in their parent's space or in model space, and eases a change into the frames around it.</summary>
    public static class PoseEdit
    {
        public static (Vector3 Position, Quaternion Rotation) Read(KeyFrame frame, GameSkeleton skeleton, int bone, bool modelSpace)
        {
            if (modelSpace == false)
                return (frame.Position[bone], frame.Rotation[bone]);
            TransformBoneCommand.WorldTransform(frame, skeleton, bone).Decompose(out _, out var rotation, out var position);
            return (position, rotation);
        }

        /// <summary>Writes the bone's key; a value left out keeps the one in the key. In model space the bone's parents must have their
        /// final keys already.</summary>
        public static void Write(KeyFrame frame, GameSkeleton skeleton, int bone, Vector3? position, Quaternion? rotation, bool modelSpace)
        {
            var parent = modelSpace ? TransformBoneCommand.WorldTransform(frame, skeleton, skeleton.GetParentBoneIndex(bone)) : Matrix.Identity;
            parent.Decompose(out _, out var parentRotation, out _);
            if (position is { } p)
                frame.Position[bone] = Vector3.Transform(p, Matrix.Invert(parent));
            if (rotation is { } r)
                frame.Rotation[bone] = Quaternion.Normalize(Quaternion.Concatenate(r, Quaternion.Inverse(parentRotation)));
        }

        /// <summary>
        /// Turns the pin's chain until its bone is on the target, as far as the limits allow, and gives the bone the model-space
        /// rotation asked for, or the one it had. Returns how far from the target it ended.
        /// </summary>
        public static float Reach(KeyFrame frame, GameSkeleton skeleton, Pin pin, Quaternion? rotation, JointLimits? limits)
        {
            var wanted = rotation ?? Read(frame, skeleton, pin.Bone, modelSpace: true).Rotation;
            PinSolver.Resolve(frame, skeleton, [pin], [], limits);
            Write(frame, skeleton, pin.Bone, null, wanted, modelSpace: true);
            return Vector3.Distance(TransformBoneCommand.WorldTransform(frame, skeleton, pin.Bone).Translation, pin.Target);
        }

        /// <summary>
        /// Eases the change made to each bone's <paramref name="written"/> frames out over <paramref name="fade"/> frames on either
        /// side. It is added to the motion those frames have, so the clip carries on under it. Between two written frames closer
        /// together than that, one change hands over to the other. <paramref name="before"/> holds every frame this may touch, and
        /// the written ones, as they were.
        /// </summary>
        public static void Fade(AnimationClip clip, IReadOnlyDictionary<int, KeyFrame> before, IReadOnlyDictionary<int, SortedSet<int>> written, int fade)
        {
            foreach (var (bone, frames) in written)
            {
                foreach (var frame in before.Keys.Where(x => frames.Contains(x) == false))
                {
                    var earlier = frames.Where(x => x < frame).Select(x => (int?)x).LastOrDefault();
                    var later = frames.Where(x => x > frame).Select(x => (int?)x).FirstOrDefault();
                    var span = Math.Min(fade + 1, later - earlier ?? int.MaxValue);
                    var key = clip.DynamicFrames[frame];
                    foreach (var from in new[] { earlier, later }.OfType<int>())
                    {
                        var weight = MathHelper.SmoothStep(1, 0, Math.Min(1, Math.Abs(frame - from) / (float)span));
                        if (weight == 0)
                            continue;
                        var (was, now) = (before[from], clip.DynamicFrames[from]);
                        var turn = Quaternion.Concatenate(Quaternion.Inverse(was.Rotation[bone]), now.Rotation[bone]);
                        key.Position[bone] += (now.Position[bone] - was.Position[bone]) * weight;
                        key.Rotation[bone] = Quaternion.Normalize(Quaternion.Concatenate(key.Rotation[bone], Quaternion.Slerp(Quaternion.Identity, turn, weight)));
                    }
                }
            }
        }
    }
}
