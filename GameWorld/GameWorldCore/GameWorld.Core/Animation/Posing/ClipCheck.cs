using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using GameWorld.Core.SceneNodes;
using Microsoft.Xna.Framework;

namespace GameWorld.Core.Animation.Posing
{
    /// <summary>
    /// Looks through a clip for what makes a hand-made one look wrong: wrists CA's clips hardly ever have, sleeves that wring,
    /// knees that flip, feet that slide or leave the ground, and anything below it. The limits are measured on the clips of CA's
    /// seven main humanoid skeletons, but some of those pass them too, so each finding has the loaded clip's own value beside it.
    /// </summary>
    public static partial class ClipCheck
    {
        /// <summary>Degrees between the hand's twist and the roll bone's; 99 percent of CA's frames have less.</summary>
        public const float SleeveLimit = 90;
        /// <summary>Degrees a thigh turns about its own length in a twentieth of a second. No stand or walk of CA's does.</summary>
        public const float KneeLimit = 60;
        public const float SlideLimit = 0.05f, AirLimit = 0.05f, BelowLimit = 0.05f;

        // Past this bend the twist is hard to tell from the bend
        const float TwistReadableTo = 60;
        const float Planted = 0.01f, NearGround = 0.03f;
        const int GapInARun = 2;

        /// <param name="Frames">First and last, both included.</param>
        /// <param name="Frame">The worst one, where <paramref name="Worst"/> is read.</param>
        /// <param name="Loaded">The worst the loaded clip has on the same frames; null when frames were added or removed since, or it has a
        /// wrist there bent too far to read its twist.</param>
        public sealed record Finding(string Check, string Bone, int[] Frames, int Frame, float Worst, float Limit, string Unit, float? Loaded);

        /// <param name="Checked">What was looked at, and <paramref name="Skipped"/> what could not be, and why.</param>
        public sealed record Report(List<Finding> Findings, List<string> Checked, List<string> Skipped);

        // One measure of one bone on every frame. Over is how far past the limit it is, 0 or less for fine; NaN is unreadable.
        sealed record Track(string Check, string Bone, string Unit, float[] Values, float[] Over);

        sealed record Foot(int Ankle, int Toe);

        public static Report Run(GameSkeleton skeleton, AnimationClip clip, AnimationClip? loaded, ISceneNode? model)
        {
            var (done, skipped) = (new List<string>(), new List<string>());
            var wrists = Enumerable.Range(0, skeleton.BoneCount).Select(x => Wrist.Of(skeleton, x)).OfType<Wrist>().ToList();
            var thighs = Enumerable.Range(0, skeleton.BoneCount).Where(x => ThighName().IsMatch(skeleton.BoneNames[x]) && skeleton.GetDirectChildBones(x).Any(IsShin)).ToList();
            var figures = Enumerable.Range(0, skeleton.BoneCount).Select(x => (Bone: x, Name: FootName().Match(skeleton.BoneNames[x]))).Where(x => x.Name.Success)
                .GroupBy(x => x.Name.Groups["who"].Value).Select(x => x.Select(foot => new Foot(foot.Bone, ToeOf(foot.Bone))).ToList()).ToList();
            var meshes = model == null ? [] : GroundMesh.Under(model, skeleton);

            var worlds = Worlds(skeleton, clip);
            var loadedWorlds = loaded == null ? null : Worlds(skeleton, loaded);
            var onFoot = figures.Where(x => StandsIn(worlds, x) || loadedWorlds != null && StandsIn(loadedWorlds, x)).ToList();

            Say("wrists", wrists.Select(x => x.Hand));
            Say("knees", thighs.Select(ShinOf));
            Say("feet", onFoot.SelectMany(x => x).Select(x => x.Ankle));
            var riding = figures.Except(onFoot).ToList();
            if (riding.Count > 0)
                skipped.Add($"feet {Names(riding.SelectMany(x => x).Select(x => x.Ankle))}: never near the ground, as a rider's");
            // The ground of a rider's clip is wherever the mount is
            if (meshes.Count == 0 || figures.Count > 0 && onFoot.Count == 0)
            {
                skipped.Add(meshes.Count == 0 ? "below the ground: no mesh that moves with the bones is shown" : "below the ground: nobody stands on it");
                meshes = [];
            }
            else
                done.Add($"below the ground: {meshes.Sum(x => x.VertexCount)} vertices");

            var tracks = Measure(clip, worlds);
            var same = loaded?.DynamicFrames.Count == clip.DynamicFrames.Count;
            var before = same ? Measure(loaded!, loadedWorlds!).ToDictionary(x => (x.Check, x.Bone)) : null;
            if (loaded != null && !same)
                skipped.Add("the loaded clip's values: frames were added or removed since");

            var findings = tracks.SelectMany(track => Runs(track).Select(run =>
            {
                var worst = Worst(track, run);
                var limit = track.Values[worst] - Math.Sign(track.Values[worst]) * track.Over[worst];
                var was = before?.GetValueOrDefault((track.Check, track.Bone));
                var wasWorst = was == null ? -1 : Worst(was, run);
                return (Finding: new Finding(track.Check, track.Bone, [run.First, run.Last], worst, track.Values[worst], limit, track.Unit, wasWorst == -1 ? null : was!.Values[wasWorst]),
                    IsNew: wasWorst == -1 || was!.Over[wasWorst] <= 0, Share: track.Over[worst] / Math.Abs(limit));
            }));
            return new Report(findings.OrderByDescending(x => x.IsNew).ThenByDescending(x => x.Share).Select(x => x.Finding).ToList(), done, skipped);

            bool IsShin(int bone) => skeleton.BoneNames[bone].Contains("lowerleg");

            int ShinOf(int thigh) => skeleton.GetDirectChildBones(thigh).First(IsShin);

            int ToeOf(int foot) => skeleton.GetDirectChildBones(foot).Where(x => skeleton.BoneNames[x].Contains("toe")).DefaultIfEmpty(foot).First();

            string Names(IEnumerable<int> bones) => string.Join(", ", bones.Select(x => skeleton.BoneNames[x]));

            void Say(string what, IEnumerable<int> bones)
            {
                if (Names(bones) is { Length: > 0 } names)
                    done.Add($"{what} {names}");
                else if (what != "feet" || figures.Count == 0)
                    skipped.Add($"{what}: no bone named as a humanoid's");
            }

            float Height(Matrix[] world, int bone) => world[bone].Translation.Y - skeleton.GetWorldTransform(bone).Translation.Y;

            bool StandsIn(Matrix[][] frames, List<Foot> feet) => frames.Any(world => feet.Any(x =>
                Math.Abs(Height(world, x.Ankle)) <= NearGround && Math.Abs(Height(world, x.Toe)) <= NearGround));

            List<Track> Measure(AnimationClip of, Matrix[][] world)
            {
                var (count, frames, result) = (of.DynamicFrames.Count, of.DynamicFrames, new List<Track>());
                float[] Each(Func<int, float> value) => Enumerable.Range(0, count).Select(value).ToArray();
                void Add(string check, int bone, string unit, float[] values, Func<float, float> over) =>
                    result.Add(new Track(check, skeleton.BoneNames[bone], unit, values, values.Select(over).ToArray()));

                foreach (var wrist in wrists)
                {
                    var angles = frames.Select(wrist.Measure).ToList();
                    Add("wrist bend", wrist.Hand, "degrees", Each(x => angles[x].Bend), x => x - Wrist.FarBend);
                    Add("wrist twist", wrist.Hand, "degrees", Each(x => angles[x].Bend < TwistReadableTo ? angles[x].Twist : float.NaN), x => Math.Max(x - Wrist.FarTwistOut, Wrist.FarTwistIn - x));
                    if (wrist.Roll != -1)
                        Add("sleeve twist", wrist.Hand, "degrees", Each(x => angles[x].Bend < TwistReadableTo ? Math.Abs(DegreesApart(angles[x].Twist, wrist.RollTwist(frames[x]))) : float.NaN), x => x - SleeveLimit);
                }

                foreach (var thigh in thighs)
                {
                    var shin = ShinOf(thigh);
                    var perTwentieth = PoseEdit.FramesPerTwentieth(of);
                    Add("knee flip", shin, "degrees in 1/20 s", Each(x => x == 0 ? 0 : TurnedAboutItself(frames[x - 1], frames[x], thigh, shin) * perTwentieth), x => x - KneeLimit);
                }

                foreach (var feet in onFoot)
                {
                    foreach (var foot in feet)
                        Add("foot slide", foot.Ankle, "m", Slide(world, foot), x => x - SlideLimit);
                    var lowest = Each(x => feet.Min(foot => Math.Min(Height(world[x], foot.Ankle), Height(world[x], foot.Toe))));
                    result.Add(new Track("feet off the ground", Names(feet.Select(x => x.Ankle)), "m", lowest, lowest.Select(x => x - AirLimit).ToArray()));
                }

                if (meshes.Count > 0)
                {
                    var deepest = new float[count][];
                    Parallel.For(0, count, x => deepest[x] = GroundMesh.Deepest(meshes, skeleton, world[x]));
                    foreach (var bone in Enumerable.Range(0, skeleton.BoneCount).Where(x => float.IsFinite(deepest[0][x])))
                        Add("below the ground", bone, "m", Each(x => deepest[x][bone]), x => x - BelowLimit);
                }
                return result;
            }

            // How far the foot is from where it was set down, on the frames it lies flat on the ground
            float[] Slide(Matrix[][] world, Foot foot)
            {
                var slide = new float[world.Length];
                Vector3? setDown = null;
                for (var i = 0; i < world.Length; i++)
                {
                    if (Height(world[i], foot.Ankle) > Planted || Height(world[i], foot.Toe) > Planted)
                    {
                        setDown = null;
                        continue;
                    }
                    var toe = world[i][foot.Toe].Translation * new Vector3(1, 0, 1);
                    setDown ??= toe;
                    slide[i] = Vector3.Distance(toe, setDown.Value);
                }
                return slide;
            }
        }

        static float DegreesApart(float a, float b) => MathHelper.ToDegrees(SwingTwist.WrapAngle(MathHelper.ToRadians(a - b)));

        // In the parent's space, so a body that spins is no knee that flips.
        static float TurnedAboutItself(AnimationClip.KeyFrame from, AnimationClip.KeyFrame to, int bone, int child)
        {
            var axis = Vector3.Transform(from.Position[child], from.Rotation[bone]);
            if (axis.LengthSquared() < 1e-12f)
                return 0;
            SwingTwist.Decompose(to.Rotation[bone] * Quaternion.Inverse(from.Rotation[bone]), Vector3.Normalize(axis), out var twist, out _);
            return MathHelper.ToDegrees(Math.Abs(twist));
        }

        static Matrix[][] Worlds(GameSkeleton skeleton, AnimationClip clip)
        {
            var worlds = new Matrix[clip.DynamicFrames.Count][];
            Parallel.For(0, worlds.Length, i =>
            {
                var skin = AnimationSampler.Sample(i, 0, skeleton, clip);
                worlds[i] = Enumerable.Range(0, skeleton.BoneCount).Select(x => skeleton.GetWorldTransform(x) * skin.BoneTransforms[x].WorldTransform).ToArray();
            });
            return worlds;
        }

        // Runs of frames past the limit; one that dips under it for a frame or two is still one.
        static List<(int First, int Last)> Runs(Track track)
        {
            var runs = new List<(int First, int Last)>();
            for (var i = 0; i < track.Over.Length; i++)
            {
                if (track.Over[i] > 0 == false)
                    continue;
                if (runs.Count > 0 && i - runs[^1].Last <= GapInARun + 1)
                    runs[^1] = (runs[^1].First, i);
                else
                    runs.Add((i, i));
            }
            return runs;
        }

        static int Worst(Track track, (int First, int Last) run) =>
            Enumerable.Range(run.First, run.Last - run.First + 1).Where(x => float.IsNaN(track.Over[x]) == false).OrderByDescending(x => track.Over[x]).FirstOrDefault(-1);

        [GeneratedRegex("^(?<who>.*?)foot_(left|right)(_0)?$")]
        private static partial Regex FootName();

        [GeneratedRegex("(^|_)upperleg_(left|right)(_0)?$")]
        private static partial Regex ThighName();
    }
}
