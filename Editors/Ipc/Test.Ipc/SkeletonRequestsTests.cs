using Editors.Ipc;
using GameWorld.Core.Animation;
using Microsoft.Extensions.DependencyInjection;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.Core.Services;
using Shared.GameFormats.Animation;
using Test.TestingUtility.Shared;
using Test.TestingUtility.TestUtility;

namespace Test.Ipc
{
    // The skeleton action on CA's humanoid01, and on copies of it with one thing wrong.
    public class SkeletonRequestsTests
    {
        const string Humanoid = @"animations\skeletons\humanoid01.anim";

        AssetEditorTestRunner _runner = null!;
        IIpcRequestHandler _handler = null!;

        [SetUp]
        public void Load()
        {
            _runner = new AssetEditorTestRunner([new IpcPlugin(), new Editor.VisualSkeletonEditor.SkeletonEditorPlugin()], forceValidateServiceScopes: false);
            _runner.LoadPackFile(PathHelper.GetDataFile("Karl_and_celestialgeneral.pack"), true);
            _runner.ServiceProvider.GetRequiredService<LocalizationManager>().LoadLanguage("en");
            _handler = _runner.ServiceProvider.GetRequiredService<IIpcRequestHandler>();
        }

        [TearDown]
        public void DisposeRunner() => _runner.Dispose();

        IPackFileService Packs => _runner.PackFileService;

        IpcResponse Send(string? path, string? contains = null) =>
            _handler.HandleAsync(new IpcRequest { Action = "skeleton", Path = path!, Contains = contains }, CancellationToken.None).GetAwaiter().GetResult();

        EditorRequests.SkeletonInfo Ok(string path, string? contains = null)
        {
            var reply = Send(path, contains);
            Assert.That(reply.Ok, Is.True, reply.Error);
            return (EditorRequests.SkeletonInfo)reply.Data!;
        }

        // Saved as the Skeleton editor saves one: the .anim and, unless left out, its matrices
        void Save(string name, Action<AnimationFile>? change = null, string? headerName = null, Func<AnimInvMatrixFile, AnimInvMatrixFile?>? matrices = null)
        {
            var file = AnimationFile.Create(Packs.FindFile(Humanoid)!);
            file.Header.SkeletonName = headerName ?? name;
            var made = new GameSkeleton(file, null).CreateInvMatrixFile();
            change?.Invoke(file);
            var files = new List<NewPackFileEntry> { new(@"animations\skeletons", PackFile.CreateFromBytes(name + ".anim", AnimationFile.ConvertToBytes(file))) };
            if ((matrices == null ? made : matrices(made)) is { } kept)
                files.Add(new(@"animations\skeletons", PackFile.CreateFromBytes(name + ".bone_inv_trans_mats", kept.GetBytes())));
            Packs.AddFilesToPack(Packs.GetActiveContainer()!, files);
        }

        [Test]
        public void GivesTheBones_ByTheSkeletonsNameOrItsPath()
        {
            var info = Ok("humanoid01");

            Assert.That((info.Path, info.Name), Is.EqualTo((Humanoid, "humanoid01")));
            Assert.That(info.Bones, Has.Count.EqualTo(info.BoneCount).And.Count.GreaterThan(50));
            Assert.That(Ok(Humanoid.Replace('\\', '/')).BoneCount, Is.EqualTo(info.BoneCount));
            var (left, right) = (info.Bones.Single(x => x.Name == "hand_left"), info.Bones.Single(x => x.Name == "hand_right"));
            Assert.That(left.Position[1], Is.EqualTo(right.Position[1]).Within(0.05).And.GreaterThan(0.5), "model space: the hands rest at the same height");
            Assert.That(info.Bones[left.Parent].Name, Does.Contain("arm_left"));
            Assert.That(Ok("humanoid01", "HAND_").Bones.Select(x => x.Name), Is.SupersetOf(new[] { "hand_left", "hand_right" }).And.All.Contain("hand_"));
        }

        [Test]
        public void ASkeletonSavedWhole_HasNoProblems()
        {
            Save("mine01");

            var info = Ok("mine01");

            Assert.That(info.Problems, Is.Empty);
            Assert.That(info.Matrices, Is.EqualTo(@"animations\skeletons\mine01.bone_inv_trans_mats"));
        }

        [Test]
        public void EachProblem_IsNamed()
        {
            Save("other_name", headerName: "humanoid01");
            Save("no_matrices", matrices: _ => null);
            Save("short_matrices", matrices: x => new AnimInvMatrixFile { Version = 1, MatrixList = x.MatrixList[..^1] });
            Save("moved", x =>
            {
                var bones = x.AnimationParts[0].DynamicFrames[0].Transforms;
                bones[10] = new(bones[10].X + 0.1f, bones[10].Y, bones[10].Z);
            });
            Save("twice", x => x.Bones[6].Name = x.Bones[5].Name);
            Save("backwards", x => x.Bones[4].ParentId = 9);

            var first = Ok("humanoid01").Bones;
            Assert.Multiple(() =>
            {
                Assert.That(Ok("other_name").Problems.Single(), Does.Contain("humanoid01").And.Contain("other_name"));
                Assert.That(Ok("no_matrices").Problems.Single(), Does.Contain("no_matrices.bone_inv_trans_mats is missing"));
                Assert.That(Ok("short_matrices").Problems.Single(), Does.Contain($"has {first.Count - 1} bones, not {first.Count}"));
                Assert.That(Ok("moved").Problems.Single(), Does.Contain("other positions of").And.Contain(first[10].Name));
                Assert.That(Ok("twice").Problems.Single(), Does.Contain(first[5].Name));
                Assert.That(Ok("backwards").Problems.Single(), Does.Contain("must come before it").And.Contain(first[4].Name));
            });
        }

        [Test]
        public void AClip_GivesTheBonesItCarries_AndNeedsNoMatrices()
        {
            var info = Ok(@"animations\battle\humanoid01\2handed_hammer\stand\hu1_2hh_stand_idle_01.anim");

            Assert.That(info.Name, Is.EqualTo("humanoid01"));
            Assert.That(info.Problems, Is.Empty);
            Assert.That(info.Bones, Is.Not.Empty);
            Assert.That(info.Bones.Select(x => x.Position), Is.All.Null, "the clip leaves most bones' places to the skeleton");
        }

        [Test]
        public void AFileThatIsNotThere_IsRefused()
        {
            Assert.That(Send("nothing").Error, Is.EqualTo(@"No file animations\skeletons\nothing.anim in the loaded packs"));
            Assert.That(Send(null).Error, Does.StartWith("skeleton needs \"path\""));
        }
    }
}
