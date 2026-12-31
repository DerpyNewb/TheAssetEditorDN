using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace GameWorld.Core.Animation.Posing
{
    /// <summary>
    /// Finds the skeletons a skeleton was made from, whose joint limits then hold for it too. A body may have a prefix before its
    /// bone names, as the men of a team do.
    /// </summary>
    public static class JointLimitDonors
    {
        // Fewer that match are chance: bones named alike that rest unturned
        const int LeastJoints = 10;
        const float SameRestDegrees = 2;
        // A skeleton nearly as much alike with more clips has the better limits
        const float NearlyAsAlike = 0.9f;

        /// <param name="Bones">Each bone that takes its limit from this skeleton, and the bone it takes it from.</param>
        public sealed record Donor(GameSkeleton Skeleton, IReadOnlyDictionary<int, int> Bones);

        public static List<Donor> Find(GameSkeleton skeleton, IEnumerable<(GameSkeleton Skeleton, int Clips)> candidates)
        {
            var left = Joints(skeleton).ToHashSet();
            var prefixes = left.SelectMany(x => Prefixes(skeleton.BoneNames[x])).GroupBy(x => x).Where(x => x.Count() >= LeastJoints).Select(x => x.Key).ToList();
            var known = candidates.Select(x => (x.Skeleton, x.Clips, Joints: Joints(x.Skeleton).GroupBy(bone => x.Skeleton.BoneNames[bone]).ToDictionary(bone => bone.Key, bone => bone.First()))).ToList();

            var donors = new List<Donor>();
            while (true)
            {
                var alike = prefixes.SelectMany(prefix => known.Select(x => (x.Skeleton, x.Clips, Bones: Match(prefix, x.Skeleton, x.Joints)))).Where(x => x.Bones.Count >= LeastJoints).ToList();
                if (alike.Count == 0)
                    return donors;
                var most = alike.Max(x => x.Bones.Count);
                var best = alike.Where(x => x.Bones.Count >= NearlyAsAlike * most).MaxBy(x => (x.Clips, x.Bones.Count));
                donors.Add(new Donor(best.Skeleton, best.Bones));
                left.ExceptWith(best.Bones.Keys);
            }

            Dictionary<int, int> Match(string prefix, GameSkeleton donor, Dictionary<string, int> joints)
            {
                var bones = new Dictionary<int, int>();
                foreach (var bone in left)
                {
                    var name = skeleton.BoneNames[bone];
                    if (name.StartsWith(prefix, StringComparison.Ordinal) && joints.TryGetValue(name[prefix.Length..], out var theirs) && RestsAlike(skeleton.Rotation[bone], donor.Rotation[theirs]))
                        bones[bone] = theirs;
                }
                return bones;
            }
        }

        // The root and the prop bones on it are in every skeleton, and are no joints.
        static IEnumerable<int> Joints(GameSkeleton skeleton)
        {
            var parents = Enumerable.Range(0, skeleton.BoneCount).Select(skeleton.GetParentBoneIndex).ToList();
            var withChildren = parents.ToHashSet();
            return Enumerable.Range(0, skeleton.BoneCount).Where(x => parents[x] != -1 && (parents[parents[x]] != -1 || withChildren.Contains(x)));
        }

        static IEnumerable<string> Prefixes(string name) => Enumerable.Range(0, name.Length).Where(x => x == 0 || name[x - 1] == '_').Select(x => name[..x]);

        static bool RestsAlike(Quaternion a, Quaternion b) =>
            Math.Abs(Quaternion.Dot(Quaternion.Normalize(a), Quaternion.Normalize(b))) >= MathF.Cos(MathHelper.ToRadians(SameRestDegrees / 2));
    }
}
