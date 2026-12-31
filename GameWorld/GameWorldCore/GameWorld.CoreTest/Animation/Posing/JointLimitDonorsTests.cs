using GameWorld.Core.Animation;
using GameWorld.Core.Animation.Posing;
using Microsoft.Xna.Framework;
using Shared.GameFormats.Animation;
using static GameWorld.Core.Test.Animation.Posing.TestSkeletons;

namespace GameWorld.Core.Test.Animation.Posing
{
    public class JointLimitDonorsTests
    {
        static readonly string[] Joints = ["spine_0", "spine_1", "neck_0", "upperarm_left", "lowerarm_left", "hand_left", "upperarm_right", "lowerarm_right", "hand_right", "upperleg_left", "lowerleg_left", "foot_left"];
        static readonly int[] Parents = [-1, 0, 1, 1, 3, 4, 1, 6, 7, -1, 9, 10];

        /// <summary>The joints of one body that hang from <paramref name="root"/>, each turned its own way in the bind pose; <paramref name="turned"/> adds to that.</summary>
        internal static Bone[] Body(int first, int root, string prefix = "", float turned = 0, int turnedFrom = 0) => Joints.Select((name, i) => new Bone(prefix + name, Parents[i] == -1 ? root : first + Parents[i],
            new Vector3(0.1f, 0.2f, 0.01f * i), Quaternion.CreateFromAxisAngle(Vector3.Normalize(new Vector3(1, i, 2)), 0.3f + 0.1f * i + (i >= turnedFrom ? turned : 0)))).ToArray();

        internal static GameSkeleton Man(string name, float turned = 0, int turnedFrom = 0) => Named(name, Build([Animroot, new("root", 0, Vector3.UnitY), .. Body(2, 1, "", turned, turnedFrom), .. Props(0)]));

        internal static GameSkeleton Team() => Named("team", Build([Animroot, new("root", 0, Vector3.Zero), new("fr_root", 1, Vector3.UnitY), .. Body(3, 2, "fr_"), new("bk_root", 1, Vector3.One), .. Body(16, 15, "bk_"), new("bk_banner_0", 16, Vector3.UnitX), .. Props(0)]));

        static Bone Animroot => new("animroot", AnimationFile.BoneIndexNoParent, Vector3.Zero);
        static IEnumerable<Bone> Props(int root) => Enumerable.Range(0, 12).Select(x => new Bone("be_prop_" + x, root, Vector3.UnitX));

        static GameSkeleton Named(string name, GameSkeleton skeleton)
        {
            skeleton.SkeletonName = name;
            return skeleton;
        }

        static string[] Found(GameSkeleton skeleton, params (GameSkeleton, int)[] candidates) => JointLimitDonors.Find(skeleton, candidates)
            .Select(x => $"{x.Skeleton.SkeletonName}: {string.Join(" ", x.Bones.OrderBy(y => y.Key).Select(y => $"{skeleton.BoneNames[y.Key]}={x.Skeleton.BoneNames[y.Value]}"))}").ToArray();

        static string Same(string prefix, IEnumerable<string> names) => string.Join(" ", names.Select(x => $"{prefix}{x}={x}"));

        [Test]
        public void EachBodyOfATeam_TakesTheSkeletonItWasMadeFrom_WhateverItsPrefix()
        {
            string[] joints = ["root", .. Joints];

            Assert.That(Found(Team(), (Man("other", turned: 0.5f), 5000), (Man("man"), 900)), Is.EqualTo(new[] { "man: " + Same("fr_", joints), "man: " + Same("bk_", joints) }));
        }

        [Test]
        public void ABoneThatRestsAnotherWay_IsLeftOut_AndTooFewThatMatchAreNone()
        {
            string[] joints = ["root", .. Joints];
            Assert.That(Found(Man("ours"), (Man("man", turned: 0.1f, turnedFrom: 10), 900)), Is.EqualTo(new[] { "man: " + Same("", joints.Take(11)) }));
            Assert.That(Found(Man("ours"), (Man("man", turned: 0.1f, turnedFrom: 8), 900)), Is.Empty);
        }

        [Test]
        public void OfThoseAboutAsMuchAlike_TheOneWithTheMostClipsIsTaken()
        {
            var ours = Man("ours");
            Assert.That(Found(ours, (Man("few"), 4), (Man("many", turned: 0.1f, turnedFrom: 11), 900)).Single(), Does.StartWith("many: "));
            Assert.That(Found(ours, (Man("alike"), 4), (Man("less", turned: 0.1f, turnedFrom: 10), 900)).Single(), Does.StartWith("alike: "));
        }

        [Test]
        public void TheRest_IsTakenFromASecondSkeleton()
        {
            var ours = Named("ours", Build([Animroot, new("root", 0, Vector3.UnitY), .. Body(2, 1), .. Body(14, 1, turned: 1).Select(x => x with { Name = "wing_" + x.Name })]));
            var bird = Named("bird", Build([Animroot, new("root", 0, Vector3.UnitY), .. Body(2, 1, turned: 1).Select(x => x with { Name = "wing_" + x.Name })]));

            Assert.That(Found(ours, (Man("man"), 900), (bird, 20)).Select(x => x.Split(':')[0]), Is.EqualTo(new[] { "man", "bird" }));
        }
    }
}
