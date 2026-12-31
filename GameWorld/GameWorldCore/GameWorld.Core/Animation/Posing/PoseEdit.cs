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

        const float MostElbowTurn = 45, ElbowStep = 3, ElbowCost = 0.15f;

        /// <summary>
        /// <see cref="Reach"/> on every frame of <paramref name="goals"/>. The forearm's roll bone turns with a hand, as it does in
        /// CA's clips, so the sleeve does not wring. With <paramref name="easeWrist"/> the elbow also swings round, to one side for
        /// the whole range, where the wrist would leave the range CA's clips keep to, and a hand given no rotation turns back into it.
        /// </summary>
        public static Reached ReachAcross(AnimationClip clip, GameSkeleton skeleton, int bone, int endBone, IReadOnlyList<ReachGoal> goals, JointLimits? limits, bool easeWrist)
        {
            var wrist = Wrist.Of(skeleton, bone);
            var was = goals.Select(x => wrist?.Measure(clip.DynamicFrames[x.Frame]) ?? default).ToList();
            var (missedBy, missedMostOn) = (-1f, 0);
            foreach (var goal in goals)
            {
                var miss = Reach(clip.DynamicFrames[goal.Frame], skeleton, new Pin(bone, endBone, goal.Position), goal.Rotation, limits);
                if (miss > missedBy)
                    (missedBy, missedMostOn) = (miss, goal.Frame);
            }
            if (wrist == null)
                return new Reached(missedBy, missedMostOn, null);

            var elbow = 0f;
            if (easeWrist && LimbSwivel.TryGetChain(skeleton, bone, out _, out var top) && TransformBoneCommand.InverseKinematicsChain(skeleton, bone, endBone).Contains(top))
            {
                var ways = new[] { 1, -1 }.Select(way => goals.Select((x, i) => EasiestElbow(clip.DynamicFrames[x.Frame], skeleton, wrist, Wrist.Easy(was[i]), way, limits)).ToList());
                var turns = ways.MinBy(x => x.Sum(turn => turn.Cost))!;
                for (var i = 0; i < goals.Count; i++)
                    elbow = Math.Max(elbow, Math.Abs(TurnElbow(clip.DynamicFrames[goals[i].Frame], skeleton, bone, turns[i].Degrees, limits)));
            }

            var worst = (Twist: 0f, Bend: 0f, Frame: 0, Over: float.MinValue);
            for (var i = 0; i < goals.Count; i++)
            {
                var frame = clip.DynamicFrames[goals[i].Frame];
                if (easeWrist && goals[i].Rotation == null)
                    wrist.Hold(frame, Wrist.Easy(was[i]));
                var now = wrist.Measure(frame);
                wrist.TurnRoll(frame, now.Twist - was[i].Twist);
                if (Wrist.Far.Over(now) is var over && over > worst.Over)
                    worst = (now.Twist, now.Bend, goals[i].Frame, over);
            }
            return new Reached(missedBy, missedMostOn, new ReachedWrist(worst.Bend, worst.Twist, worst.Frame, worst.Over > 0, elbow));
        }

        // The turn that brings the wrist nearest its range. Turning costs a little too, so the elbow stays where it is for a wrist
        // that is fine, and moves smoothly from frame to frame for one that is not.
        static (float Degrees, float Cost) EasiestElbow(KeyFrame frame, GameSkeleton skeleton, Wrist wrist, Wrist.Range range, int way, JointLimits? limits)
        {
            float Cost(float degrees)
            {
                var pose = frame.Clone();
                var turned = TurnElbow(pose, skeleton, wrist.Hand, degrees * way, limits);
                var over = Math.Max(0, range.Over(wrist.Measure(pose)));
                return over * over + turned * turned * ElbowCost * ElbowCost;
            }

            var (best, cost) = (0f, Cost(0));
            if (cost == 0)
                return (0, 0);
            for (var step = ElbowStep; step <= MostElbowTurn; step += ElbowStep)
            {
                if (Cost(step) is var here && here < cost)
                    (best, cost) = (step, here);
            }
            for (var step = ElbowStep / 2; step > 0.05f; step /= 2)
            {
                foreach (var near in new[] { best - step, best + step }.Where(x => x is >= 0 and <= MostElbowTurn))
                {
                    if (Cost(near) is var here && here < cost)
                        (best, cost) = (near, here);
                }
            }
            return (best * way, cost);
        }

        // The hand stays where it is and faces the way it does. Returns the degrees the limits allowed.
        static float TurnElbow(KeyFrame frame, GameSkeleton skeleton, int hand, float degrees, JointLimits? limits)
        {
            if (degrees == 0)
                return 0;
            var faced = Read(frame, skeleton, hand, modelSpace: true).Rotation;
            var turned = MathHelper.ToDegrees(LimbSwivel.Apply(frame, skeleton, hand, MathHelper.ToRadians(degrees), limits));
            Write(frame, skeleton, hand, null, faced, modelSpace: true);
            return turned;
        }

        /// <summary>Whether the clip ends on the pose it starts with, the root's travel aside: the same within 2 degrees and 5 mm.</summary>
        public static bool Loops(AnimationClip clip)
        {
            var (first, last) = (clip.DynamicFrames[0], clip.DynamicFrames[^1]);
            return clip.DynamicFrames.Count > 2 && Enumerable.Range(1, first.Rotation.Count - 1).All(x =>
                Vector3.Distance(first.Position[x], last.Position[x]) < 0.005f &&
                Math.Abs(Quaternion.Dot(Quaternion.Normalize(first.Rotation[x]), Quaternion.Normalize(last.Rotation[x]))) > MathF.Cos(MathHelper.ToRadians(1)));
        }

        /// <summary>How many frames <paramref name="to"/> comes after <paramref name="from"/>, negative for before. In a loop, whose
        /// last frame is its first again, always counted forward and round the end.</summary>
        static int Ahead(int from, int to, int? loop) => loop is { } length ? ((to - from) % length + length) % length : to - from;

        /// <summary>The frames of the clip within <paramref name="fade"/> of a written one, those included.</summary>
        public static List<int> FramesWithin(int fade, IReadOnlyCollection<int> written, int frameCount, bool loops)
        {
            int? loop = loops ? frameCount - 1 : null;
            return Enumerable.Range(0, frameCount).Where(x => written.Any(frame =>
                Ahead(frame, x, loop) is var after && Ahead(x, frame, loop) is var until && (after >= 0 && after <= fade || until >= 0 && until <= fade))).ToList();
        }

        /// <summary>
        /// Eases the change made to each bone's <paramref name="written"/> frames out over <paramref name="fade"/> frames on either
        /// side. It is added to the motion those frames have, so the clip carries on under it. Between two written frames closer
        /// together than that, one change hands over to the other. <paramref name="before"/> holds every frame this may touch, and
        /// the written ones, as they were. In a clip that <paramref name="loops"/> it carries on round the end.
        /// </summary>
        public static void Fade(AnimationClip clip, IReadOnlyDictionary<int, KeyFrame> before, IReadOnlyDictionary<int, SortedSet<int>> written, int fade, bool loops = false)
        {
            int? loop = loops ? clip.DynamicFrames.Count - 1 : null;
            foreach (var (bone, frames) in written)
            {
                foreach (var frame in before.Keys.Where(x => frames.Contains(x) == false))
                {
                    var earlier = frames.Select(x => (From: x, Away: Ahead(x, frame, loop))).Where(x => x.Away >= 0).OrderBy(x => x.Away).Take(1).ToList();
                    var later = frames.Select(x => (From: x, Away: Ahead(frame, x, loop))).Where(x => x.Away >= 0).OrderBy(x => x.Away).Take(1).ToList();
                    // The loop's last frame is its first one again, so a change to either is the other's too
                    if (earlier is [{ Away: 0 }])
                        later.Clear();
                    var span = Math.Min(fade + 1, earlier.Count + later.Count == 2 ? earlier[0].Away + later[0].Away : int.MaxValue);
                    var key = clip.DynamicFrames[frame];
                    foreach (var (from, away) in earlier.Concat(later))
                    {
                        var weight = MathHelper.SmoothStep(1, 0, Math.Min(1, away / (float)span));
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

    /// <summary>Where a bone goes on one frame, in model space. No rotation lets it face the way it did.</summary>
    public readonly record struct ReachGoal(int Frame, Vector3 Position, Quaternion? Rotation);

    /// <param name="MissedBy">How far from its goal the bone ended, in metres, on the worst frame.</param>
    /// <param name="Wrist">Null for a bone that is no humanoid hand.</param>
    public sealed record Reached(float MissedBy, int MissedMostOnFrame, ReachedWrist? Wrist);

    /// <summary>The wrist on its worst frame, in degrees, whether CA's clips hardly ever go that far, and the most the elbow swung to ease it.</summary>
    public sealed record ReachedWrist(float Bend, float Twist, int Frame, bool Unusual, float ElbowTurned);
}
