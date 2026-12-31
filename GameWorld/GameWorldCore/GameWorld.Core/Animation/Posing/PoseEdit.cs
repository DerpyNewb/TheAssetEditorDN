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

        // What a degree of the elbow's turn, and one of its speed in 1/20 s, weigh against a degree of the wrist's past its range
        const float MostElbowTurn = 45, ElbowCost = 0.15f, ElbowSpeedCost = 0.7f;

        /// <summary>
        /// <see cref="Reach"/> on every frame of <paramref name="goals"/>, which are in order. The forearm's roll bone turns with a
        /// hand, as it does in CA's clips, so the sleeve does not wring. With <paramref name="easeWrist"/> the elbow also swings
        /// round where the wrist would leave the range CA's clips keep to, and a hand given no rotation turns back into it.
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
                var closed = goals[0].Frame == 0 && goals[^1].Frame == clip.DynamicFrames.Count - 1 && Loops(clip, skeleton);
                var turns = EasiestElbow(clip, skeleton, wrist, goals.Select(x => x.Frame).ToArray(), was, limits, closed);
                for (var i = 0; i < goals.Count; i++)
                    elbow = Math.Max(elbow, Math.Abs(TurnElbow(clip.DynamicFrames[goals[i].Frame], skeleton, bone, turns[i], limits)));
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

        // The turn on each frame that brings the wrist nearest its range. Turning costs a little too, so the elbow stays where it is
        // for a wrist that is fine, and so does turning fast, so it never jumps from one frame to the next.
        static float[] EasiestElbow(AnimationClip clip, GameSkeleton skeleton, Wrist wrist, int[] frames, IReadOnlyList<(float Twist, float Bend)> was, JointLimits? limits, bool closed)
        {
            var turns = new float[frames.Length];
            if (frames.Zip(was).All(x => Wrist.Easy(x.Second).Over(wrist.Measure(clip.DynamicFrames[x.First])) <= 0))
                return turns;

            foreach (var (step, each) in new[] { (3f, 15), (0.5f, 6) })
            {
                var choices = turns.Select(about => Enumerable.Range(-each, 2 * each + 1).Select(x => Math.Clamp(about + x * step, -MostElbowTurn, MostElbowTurn)).ToArray()).ToArray();
                turns = Smoothest(choices, choices.Select((x, i) => x.Select(degrees => Cost(i, degrees)).ToArray()).ToArray(), frames, FramesPerTwentieth(clip), closed);
            }
            return turns;

            float Cost(int i, float degrees)
            {
                var pose = clip.DynamicFrames[frames[i]].Clone();
                var beyondLimits = degrees - TurnElbow(pose, skeleton, wrist.Hand, degrees, limits);
                var over = Math.Max(0, Wrist.Easy(was[i]).Over(wrist.Measure(pose)));
                return over * over + degrees * degrees * ElbowCost * ElbowCost + beyondLimits * beyondLimits;
            }
        }

        // The cheapest way through the choices, one on each frame, with the speed between them. A closed one ends on the choice it starts with.
        static float[] Smoothest(float[][] choices, float[][] costs, int[] frames, float framesPerTwentieth, bool closed)
        {
            var (cheapest, best) = (float.PositiveInfinity, Array.Empty<float>());
            foreach (var start in closed ? Enumerable.Range(0, choices[0].Length) : [-1])
            {
                var total = costs[0].Select((x, i) => start == -1 || i == start ? x : float.PositiveInfinity).ToArray();
                var from = new int[choices.Length][];
                for (var i = 1; i < choices.Length; i++)
                {
                    var perFrame = ElbowSpeedCost * framesPerTwentieth / (frames[i] - frames[i - 1]);
                    var next = new float[choices[i].Length];
                    from[i] = new int[choices[i].Length];
                    for (var to = 0; to < next.Length; to++)
                    {
                        next[to] = float.PositiveInfinity;
                        for (var x = 0; x < total.Length; x++)
                        {
                            var speed = (choices[i][to] - choices[i - 1][x]) * perFrame;
                            if (total[x] + speed * speed < next[to])
                                (next[to], from[i][to]) = (total[x] + speed * speed, x);
                        }
                        next[to] += costs[i][to];
                    }
                    total = next;
                }

                var end = start != -1 ? start : Array.IndexOf(total, total.Min());
                if (total[end] >= cheapest)
                    continue;
                (cheapest, best) = (total[end], new float[choices.Length]);
                for (var i = choices.Length - 1; i >= 0; i--)
                {
                    best[i] = choices[i][end];
                    end = i > 0 ? from[i][end] : end;
                }
            }
            return best;
        }

        /// <summary>How many of the clip's frames a twentieth of a second has; one when it has no play time.</summary>
        internal static float FramesPerTwentieth(AnimationClip clip) =>
            clip.DynamicFrames.Count > 1 && clip.PlayTimeUs > 0 ? 50_000f * (clip.DynamicFrames.Count - 1) / clip.PlayTimeUs : 1;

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

        /// <summary>
        /// Whether the clip ends on the pose it starts with, the root's travel aside: the same within 2 degrees and 5 mm. The prop
        /// bones, which hang from the root alone, are not looked at: CA leaves those a clip does not use wherever they were.
        /// </summary>
        public static bool Loops(AnimationClip clip, GameSkeleton skeleton)
        {
            var (first, last) = (clip.DynamicFrames[0], clip.DynamicFrames[^1]);
            return clip.DynamicFrames.Count > 2 && Enumerable.Range(1, first.Rotation.Count - 1).Where(x => skeleton.GetParentBoneIndex(x) != 0 || skeleton.GetDirectChildBones(x).Count > 0).All(x =>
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
