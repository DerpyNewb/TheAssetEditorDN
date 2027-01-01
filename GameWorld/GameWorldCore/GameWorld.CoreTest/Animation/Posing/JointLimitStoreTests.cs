using System.Collections.ObjectModel;
using GameWorld.Core.Animation;
using GameWorld.Core.Animation.Posing;
using GameWorld.Core.Services;
using Microsoft.Xna.Framework;
using Moq;
using Shared.Core.PackFiles.Models;
using Shared.Core.PackFiles.Models.Containers;
using Shared.GameFormats.Animation;

namespace GameWorld.Core.Test.Animation.Posing
{
    public class JointLimitStoreTests
    {
        const int Lower = TestSkeletons.Lower;
        string _folder = null!;
        GameSkeleton _skeleton = null!;
        List<AnimationReference> _references = null!;
        List<GameSkeleton> _caSkeletons = null!;
        int _skeletonsRead;
        string? _nameInTheFiles;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "jointlimits_" + Guid.NewGuid().ToString("N"));
            _skeleton = TestSkeletons.Arm();
            _skeleton.SkeletonName = "test_arm";
            _references = [];
            _caSkeletons = [];
            _skeletonsRead = 0;
            _nameInTheFiles = null;
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder))
                Directory.Delete(_folder, true);
        }

        /// <summary>A clip twisting the lower arm through the given angles, saved as .anim bytes in a container.</summary>
        void AddClip(bool ca, string packPath, params float[] twists) => AddClip(ca, packPath, _skeleton.BoneNames[Lower], twists);

        void AddClip(bool ca, string packPath, string boneName, params float[] twists)
        {
            var bone = _skeleton.GetBoneIndexByName(boneName);
            var clip = new AnimationClip();
            foreach (var twist in twists)
            {
                var frame = TestSkeletons.BindFrame(_skeleton);
                frame.Rotation[bone] = _skeleton.Rotation[bone] * SwingTwist.Compose(twist, Vector2.Zero, SwingTwist.BoneAxis(_skeleton, bone));
                clip.DynamicFrames.Add(frame);
            }
            clip.PlayTimeInSec = twists.Length / 20f;
            var bytes = AnimationFile.ConvertToBytes(clip.ConvertToFileFormat(_skeleton));
            var name = $"animations/test/clip{_references.Count}.anim";

            File.WriteAllText(packPath, "pack");
            var container = new Mock<IPackFileContainer>();
            container.SetupGet(x => x.IsCaPackFile).Returns(ca);
            container.SetupGet(x => x.SystemFilePath).Returns(packPath);
            container.SetupGet(x => x.Name).Returns(Path.GetFileName(packPath));
            container.Setup(x => x.FindFile(name)).Returns(PackFile.CreateFromBytes(Path.GetFileName(name), bytes));
            _references.Add(new AnimationReference(name, container.Object));
        }

        JointLimitStore Store()
        {
            var lookup = new Mock<ISkeletonAnimationLookUpHelper>();
            lookup.Setup(x => x.CopyAnimationsForSkeleton(_skeleton.SkeletonName)).Returns(() => _references.ToList());
            lookup.Setup(x => x.CopyAnimationsForSkeleton(It.IsNotIn(_skeleton.SkeletonName))).Returns([]);
            lookup.Setup(x => x.CountCaAnimationsBySkeleton()).Returns(() => _caSkeletons.ToDictionary(x => x.SkeletonName, _ => _references.Count));
            lookup.Setup(x => x.GetSkeletonFileFromName(It.IsAny<string>())).Callback(() => _skeletonsRead++).Returns((string name) => _caSkeletons.FirstOrDefault(x => x.SkeletonName == name) is { } found ? AsFile(found) : null);
            return new JointLimitStore(lookup.Object, _folder);
        }

        AnimationFile AsFile(GameSkeleton skeleton)
        {
            // One frame alone would be written as a pose, which no skeleton file is
            var clip = new AnimationClip();
            clip.DynamicFrames.AddRange([TestSkeletons.BindFrame(skeleton), TestSkeletons.BindFrame(skeleton)]);
            var file = clip.ConvertToFileFormat(skeleton);
            file.Header.SkeletonName = _nameInTheFiles ?? skeleton.SkeletonName;
            return file;
        }

        // Its CA clip turns the left forearm, and the body it stands in twice has none of its own
        JointLimitStore StoreWithAMan()
        {
            _skeleton = JointLimitDonorsTests.Man("man");
            _caSkeletons.Add(_skeleton);
            AddClip(true, PackPath("data.pack"), "lowerarm_left", -0.4f, 0.6f);
            return Store();
        }

        [Test]
        public async Task ASkeletonOfOurOwn_BorrowsTheLimitsOfTheCaSkeletonItWasMadeFrom()
        {
            var store = StoreWithAMan();
            var team = JointLimitDonorsTests.Team();
            Assert.That(store.TryLoad(team), Is.Null, "the man was not measured yet");

            var limits = await store.MeasureAsync(team, null, CancellationToken.None);

            Assert.That(limits!.Source, Is.EqualTo("borrowed from man"));
            Assert.That(limits.Limits.Keys.Select(x => team.BoneNames[x]), Is.EquivalentTo(new[] { "fr_lowerarm_left", "bk_lowerarm_left" }));
            var man = await store.MeasureAsync(_skeleton, null, CancellationToken.None);
            Assert.That(man!.Source, Is.EqualTo("measured from CA's clips"));
            Assert.That(limits.Limits.Values.Select(x => (x.TwistCenter, x.TwistHalfWidth)), Is.All.EqualTo((man.Limits.Single().Value.TwistCenter, man.Limits.Single().Value.TwistHalfWidth)));

            Assert.That(store.TryLoad(team)!.Limits.Keys, Is.EquivalentTo(limits.Limits.Keys), "read back without a measure");
            File.SetLastWriteTimeUtc(PackPath("data.pack"), DateTime.UtcNow.AddDays(1));
            Assert.That(store.TryLoad(team), Is.Null, "a game patch");
        }

        [Test]
        public async Task ABorrowedLimit_CanBeFreed_AndPutBack_ForThatSkeletonAlone()
        {
            var store = StoreWithAMan();
            var team = JointLimitDonorsTests.Team();
            await store.MeasureAsync(team, null, CancellationToken.None);
            var arm = team.GetBoneIndexByName("fr_lowerarm_left");

            store.SaveOverride(team, arm, null);
            var freed = store.TryLoad(team)!;
            Assert.That((freed.TryGet(arm, out _), freed.Limits.Count, freed.Source), Is.EqualTo((false, 1, "borrowed from man")));
            Assert.That(store.TryLoad(_skeleton)!.Limits, Has.Count.EqualTo(1));

            store.ClearOverride(team, arm);
            Assert.That(store.TryLoad(team)!.TryGet(arm, out _), Is.True);
            Assert.That(_skeletonsRead, Is.EqualTo(1), "putting a limit back read every CA skeleton again, on the window's thread");
        }

        // A mod can replace a CA skeleton with one that has another name inside. It looked for a donor of its own, and that one again
        [Test]
        public async Task ACaSkeletonWithAnotherNameInItsFile_IsStillThatSkeleton()
        {
            _nameInTheFiles = "someone_else";
            var store = StoreWithAMan();
            var team = JointLimitDonorsTests.Team();
            Assert.That(store.TryLoad(team), Is.Null);

            var limits = await store.MeasureAsync(team, null, CancellationToken.None);

            Assert.That((limits!.Source, limits.Limits.Count), Is.EqualTo(("borrowed from man", 2)));
        }

        [TestCase(@"..\..\elsewhere\arm", "arm")]
        [TestCase(@"C:\elsewhere\arm", "arm")]
        [TestCase("../arm", "arm")]
        [TestCase(@"elsewhere\c:arm", "c_arm")]
        public async Task APathForAName_StaysInTheFolder(string name, string file)
        {
            _skeleton.SkeletonName = name;
            AddClip(true, PackPath("data.pack"), -0.4f, 0.6f);
            var store = Store();

            await store.MeasureAsync(_skeleton, null, CancellationToken.None);
            store.SaveOverride(_skeleton, Lower, null);

            Assert.That(Directory.GetFiles(_folder).Select(Path.GetFileName), Is.EquivalentTo(new[] { file + ".json", file + ".overrides.json" }));
        }

        [Test]
        public async Task ABorrowedLimit_HoldsAboutTheAxisItWasMeasuredOn()
        {
            var store = StoreWithAMan();
            var team = JointLimitDonorsTests.Team();
            team.Translation[team.GetBoneIndexByName("fr_hand_left")] = Vector3.UnitZ;   // the forearm points another way

            var limits = await store.MeasureAsync(team, null, CancellationToken.None);

            var theirs = SwingTwist.BoneAxis(_skeleton, _skeleton.GetBoneIndexByName("lowerarm_left"));
            Assert.That(limits!.Limits[team.GetBoneIndexByName("fr_lowerarm_left")].Axis, Is.EqualTo(theirs));
        }

        [Test]
        public async Task ACaSkeletonNotMeasuredYet_BorrowsNothing()
        {
            var store = StoreWithAMan();
            await store.MeasureAsync(_skeleton, null, CancellationToken.None);
            var other = JointLimitDonorsTests.Man("other_man");
            Assert.That(store.TryLoad(other), Is.Not.Null, "without clips of its own it would");

            var known = JointLimitDonorsTests.Man("tall_man");
            _caSkeletons.Add(known);

            Assert.That(store.TryLoad(known), Is.Null, "it has clips to measure");
        }

        [Test]
        public async Task ASkeletonLikeNoneOfCas_StaysFree()
        {
            var store = StoreWithAMan();

            Assert.That(await store.MeasureAsync(TestSkeletons.ArmAndLegs(), null, CancellationToken.None), Is.Null);
        }

        string PackPath(string name) => Path.Combine(Directory.CreateDirectory(_folder + "_packs").FullName, name);

        [TearDown]
        public void RemovePacks()
        {
            if (Directory.Exists(_folder + "_packs"))
                Directory.Delete(_folder + "_packs", true);
        }

        [Test]
        public async Task Measure_UsesCaContainersOnly()
        {
            AddClip(true, PackPath("data.pack"), -0.4f, 0.6f);
            AddClip(false, PackPath("mod.pack"), 2.5f);

            var limits = await Store().MeasureAsync(_skeleton, null, CancellationToken.None);

            Assert.That(limits, Is.Not.Null);
            Assert.That(limits!.TryGet(Lower, out var limit), Is.True);
            Assert.That(limit.TwistCenter, Is.EqualTo(0.1f).Within(1e-3f));
            Assert.That(limit.TwistHalfWidth, Is.EqualTo(0.5f + MathHelper.ToRadians(5)).Within(1e-3f));
        }

        [Test]
        public async Task Measure_ThenTryLoad_RoundTrips()
        {
            AddClip(true, PackPath("data.pack"), -0.4f, 0.6f);
            var store = Store();

            var measured = await store.MeasureAsync(_skeleton, null, CancellationToken.None);
            var loaded = store.TryLoad(_skeleton);

            Assert.That(loaded, Is.Not.Null);
            Assert.That(loaded!.Limits.Keys, Is.EquivalentTo(measured!.Limits.Keys));
            foreach (var (bone, limit) in measured.Limits)
            {
                var back = loaded.Limits[bone];
                Assert.That(back.TwistCenter, Is.EqualTo(limit.TwistCenter).Within(1e-6f));
                Assert.That(back.TwistHalfWidth, Is.EqualTo(limit.TwistHalfWidth).Within(1e-6f));
                Assert.That(Vector2.Distance(back.SwingMin, limit.SwingMin), Is.LessThan(1e-6f));
                Assert.That(Vector2.Distance(back.SwingMax, limit.SwingMax), Is.LessThan(1e-6f));
            }
        }

        [Test]
        public async Task TryLoad_StaleStamp_ReturnsNull()
        {
            var pack = PackPath("data.pack");
            AddClip(true, pack, -0.4f, 0.6f);
            var store = Store();
            await store.MeasureAsync(_skeleton, null, CancellationToken.None);

            File.SetLastWriteTimeUtc(pack, DateTime.UtcNow.AddDays(1));   // a game patch

            Assert.That(store.TryLoad(_skeleton), Is.Null);
        }

        // The game's own packs are merged into one container without a path, and their limits outlived every patch
        [Test]
        public async Task TryLoad_AfterAPatchOfAMergedPack_ReturnsNull()
        {
            var pack = PackPath("data.pack");
            AddClip(true, pack, -0.4f, 0.6f);
            var merged = PackFileContainer.CreatePackFile("All Game Packs", Shared.Core.Games.Game.Warhammer3);
            merged.IsCaPackFile = true;
            merged.SourcePackFilePaths.Add(pack);
            merged.FileList[_references[0].AnimationFile.Replace('/', '\\')] = _references[0].Container.FindFile(_references[0].AnimationFile)!;
            _references[0] = new AnimationReference(_references[0].AnimationFile, merged);
            var store = Store();
            await store.MeasureAsync(_skeleton, null, CancellationToken.None);
            Assert.That(store.TryLoad(_skeleton), Is.Not.Null);

            File.SetLastWriteTimeUtc(pack, DateTime.UtcNow.AddDays(1));

            Assert.That(store.TryLoad(_skeleton), Is.Null);
        }

        [Test]
        public async Task TryLoad_MeasuredByAnOlderVersion_ReturnsNull()
        {
            AddClip(true, PackPath("data.pack"), -0.4f, 0.6f);
            var store = Store();
            await store.MeasureAsync(_skeleton, null, CancellationToken.None);
            var file = Path.Combine(_folder, "test_arm.json");

            var text = File.ReadAllText(file);
            Assert.That(text, Does.Contain("/1/v2"));
            File.WriteAllText(file, text.Replace("/1/v2", "/1"));

            Assert.That(store.TryLoad(_skeleton), Is.Null);
        }

        [Test]
        public void TryLoad_NothingMeasured_ReturnsNull()
        {
            AddClip(true, PackPath("data.pack"), -0.4f, 0.6f);

            Assert.That(Store().TryLoad(_skeleton), Is.Null);
        }

        [Test]
        public async Task Override_SurvivesARemeasure()
        {
            AddClip(true, PackPath("data.pack"), -0.4f, 0.6f);
            var store = Store();
            await store.MeasureAsync(_skeleton, null, CancellationToken.None);

            store.SaveOverride(_skeleton, Lower, null);   // widened: free
            var remeasured = await store.MeasureAsync(_skeleton, null, CancellationToken.None);

            Assert.That(remeasured!.TryGet(Lower, out _), Is.False);
            Assert.That(store.TryLoad(_skeleton)!.TryGet(Lower, out _), Is.False);

            store.ClearOverride(_skeleton, Lower);
            Assert.That(store.TryLoad(_skeleton)!.TryGet(Lower, out _), Is.True, "reset brings the measured limit back");
        }

        [Test]
        public async Task NoCaClips_ReturnsNull_AndWritesNothing()
        {
            AddClip(false, PackPath("mod.pack"), -0.4f, 0.6f);

            var limits = await Store().MeasureAsync(_skeleton, null, CancellationToken.None);

            Assert.That(limits, Is.Null);
            Assert.That(Directory.Exists(_folder) && Directory.EnumerateFiles(_folder).Any(), Is.False);
        }

        [Test]
        public void CancelledMeasure_LeavesNoFile()
        {
            AddClip(true, PackPath("data.pack"), -0.4f, 0.6f);
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();

            Assert.CatchAsync<OperationCanceledException>(() => Store().MeasureAsync(_skeleton, null, cancel.Token));
            Assert.That(Directory.Exists(_folder) && Directory.EnumerateFiles(_folder).Any(), Is.False);
        }

        // An IO error writing the cache threw away a measure that had just read every CA clip.
        [Test]
        public async Task AFailedCacheWrite_StillReturnsTheMeasurement()
        {
            AddClip(true, PackPath("data.pack"), -0.4f, 0.6f);
            File.WriteAllText(_folder, "a file where the cache folder should be");
            try
            {
                var limits = await Store().MeasureAsync(_skeleton, null, CancellationToken.None);

                Assert.That(limits, Is.Not.Null);
                Assert.That(limits!.TryGet(Lower, out _), Is.True);
            }
            finally
            {
                File.Delete(_folder);
            }
        }

        [Test]
        public async Task ABrokenClip_IsSkipped()
        {
            AddClip(true, PackPath("data.pack"), -0.4f, 0.6f);
            var broken = new Mock<IPackFileContainer>();
            broken.SetupGet(x => x.IsCaPackFile).Returns(true);
            broken.Setup(x => x.FindFile("animations/test/broken.anim")).Returns(PackFile.CreateFromBytes("broken.anim", [1, 2, 3]));
            _references.Add(new AnimationReference("animations/test/broken.anim", broken.Object));

            var limits = await Store().MeasureAsync(_skeleton, null, CancellationToken.None);

            Assert.That(limits!.TryGet(Lower, out _), Is.True);
        }
    }
}
