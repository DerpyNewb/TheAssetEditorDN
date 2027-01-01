using System.Windows.Threading;
using Editors.GltfImportExport;
using Editors.Ipc;
using Editors.Shared.Core.ImportExport;
using GameWorld.Core.Animation;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Shared.Core.Games;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.History;
using Shared.Core.PackFiles.Models;
using Shared.Core.Services;
using Shared.GameFormats.Animation;
using SharpGLTF.Schema2;
using Test.TestingUtility.Shared;
using Test.TestingUtility.TestUtility;

namespace Test.Ipc
{
    // import and export through the converters of the Import and Export windows, on Karl, his skeleton and his idle.
    public class ConvertRequestsTests
    {
        const string KarlRmv = @"variantmeshes\wh_variantmodels\hu1\emp\emp_karl_franz\emp_karl_franz.rigid_model_v2";
        const string Idle = @"animations\battle\humanoid01\2handed_hammer\stand\hu1_2hh_stand_idle_01.anim";

        AssetEditorTestRunner _runner = null!;
        IIpcRequestHandler _handler = null!;
        string _folder = null!;
        WaitingImporter _waiting = null!;

        // Takes .slow files, and writes one into the pack once it is let go
        sealed class WaitingImporter(Func<IPackFileService> packs) : IImporterViewModel
        {
            public ManualResetEventSlim Started { get; } = new();
            public ManualResetEventSlim Go { get; } = new();
            public bool Fails { get; set; }
            public string OutputName { get; set; } = "";
            public void Initialize(PackFile inputFile) => OutputName = Path.GetFileNameWithoutExtension(inputFile.Name) + ".txt";
            public string DisplayName => "Slow";
            public string OutputExtension => ".txt";
            public string[] InputExtensions => [".slow"];
            public ImportSupportEnum CanImportFile(PackFile file) => file.Name.EndsWith(".slow") ? ImportSupportEnum.Supported : ImportSupportEnum.NotSupported;

            public ImportResult Execute(PackFile source, string outputPath, IPackFileContainer pack, Game game, IProgress<TaskProgress>? progress, CancellationToken cancel)
            {
                Started.Set();
                if (Fails)
                    throw new InvalidOperationException("it broke");
                if (Go.Wait(TimeSpan.FromSeconds(20)) == false)
                    throw new TimeoutException("the importer was not let go");
                PackFileDispatcherWriter.AddFilesToPackIfNoConflicts(packs(), pack, [new NewPackFileEntry(outputPath, PackFile.CreateFromBytes(OutputName, [1]))], [outputPath + @"\" + OutputName]);
                return ImportResult.Success([outputPath + @"\" + OutputName]);
            }
        }

        [SetUp]
        public void Load()
        {
            _waiting = new WaitingImporter(() => Packs);
            _folder = Directory.CreateTempSubdirectory("ipc_convert_").FullName;
            _runner = new AssetEditorTestRunner([new IpcPlugin(), new GltfImportExportPlugin()], forceValidateServiceScopes: false,
                configureServices: services => services.AddSingleton<IImporterViewModel>(_waiting));
            _runner.LoadPackFile(PathHelper.GetDataFile("Karl_and_celestialgeneral.pack"), true, loadAsGamePack: true);
            _handler = _runner.ServiceProvider.GetRequiredService<IIpcRequestHandler>();
        }

        [TearDown]
        public void End()
        {
            Assert.That(_runner.Dialogs.Invocations.Select(x => x.Method.Name), Is.All.EqualTo("ShowWaitCursor"), "a conversion for the pipe shows nothing");
            _runner.Dispose();
            Directory.Delete(_folder, true);
        }

        IPackFileService Packs => _runner.PackFileService;
        string Disk(string name) => Path.Combine(_folder, name);

        // With a dispatcher running on this thread, as the conversion comes back to the UI thread
        IpcResponse Send(IpcRequest request) => Wait(_handler.HandleAsync(request, CancellationToken.None));

        static IpcResponse Wait(Task<IpcResponse> reply)
        {
            var waiting = new DispatcherFrame();
            reply.ContinueWith(_ => waiting.Continue = false, TaskScheduler.Default);
            Dispatcher.PushFrame(waiting);
            return reply.GetAwaiter().GetResult();
        }

        IpcResponse Ok(IpcRequest request)
        {
            var reply = Send(request);
            Assert.That(reply.Ok, Is.True, reply.Error);
            Assert.That(reply.Pending, Is.Null, "the conversion took longer than the reply waits");
            return reply;
        }

        string Write(string name, byte[] bytes)
        {
            File.WriteAllBytes(Disk(name), bytes);
            return Disk(name);
        }

        AnimationClip Clip(string path)
        {
            var skeleton = new GameSkeleton(AnimationFile.Create(Packs.FindFile(@"animations\skeletons\humanoid01.anim")!), null);
            return new AnimationClip(AnimationFile.Create(Packs.FindFile(path)!), skeleton);
        }

        [Test]
        public void AClip_GoesOutAsGlb_AndComesBackTheSame()
        {
            var exported = Ok(new IpcRequest { Action = "export", Path = KarlRmv, Folder = Disk("out"), Format = "glb", Animations = [Idle.Replace('\\', '/')] });
            Assert.That(exported.Files![0], Is.EqualTo(Disk(@"out\emp_karl_franz.glb")));
            Assert.That(exported.Files, Is.EquivalentTo(Directory.GetFiles(Disk("out"))), "every file it wrote is named");
            Assert.That(ModelRoot.Load(exported.Files[0]).LogicalAnimations.Select(x => x.Name), Is.EqualTo(new[] { Path.GetFileName(Idle) }));

            var imported = Ok(new IpcRequest
            {
                Action = "import", Path = "animations/test", Files = [exported.Files[0]], Convert = true,
                Values = new() { ["ImportMeshes"] = "false", ["ImportMaterials"] = "false" },
            });

            Assert.That(imported.Files, Is.EqualTo(new[] { @"animations\test\emp_karl_franz_hu1_2hh_stand_idle_01.anim" }));
            var (before, after) = (Clip(Idle), Clip(imported.Files![0]));
            Assert.That(after.DynamicFrames, Has.Count.EqualTo(before.DynamicFrames.Count));
            Assert.That(after.PlayTimeInSec, Is.EqualTo(before.PlayTimeInSec).Within(0.001));
            for (var frame = 0; frame < before.DynamicFrames.Count; frame += 10)
                for (var bone = 0; bone < before.AnimationBoneCount; bone++)
                {
                    var (a, b) = (before.DynamicFrames[frame], after.DynamicFrames[frame]);
                    Assert.That((a.Position[bone] - b.Position[bone]).Length(), Is.LessThan(0.0005f), $"frame {frame} bone {bone}");
                    Assert.That(Math.Abs(Microsoft.Xna.Framework.Quaternion.Dot(Microsoft.Xna.Framework.Quaternion.Normalize(a.Rotation[bone]), Microsoft.Xna.Framework.Quaternion.Normalize(b.Rotation[bone]))), Is.GreaterThan(0.9999f), $"frame {frame} bone {bone}");
                }
        }

        [Test]
        public void WithNoAnimations_TheModelAndItsSkeletonGoOut_WithoutAClip()
        {
            var exported = Ok(new IpcRequest { Action = "export", Path = KarlRmv, Folder = Disk("out"), Format = ".gltf" });

            var model = ModelRoot.Load(Disk(@"out\emp_karl_franz.gltf"));
            Assert.That(model.LogicalAnimations, Is.Empty);
            Assert.That(model.LogicalSkins, Is.Not.Empty);
            Assert.That(exported.Files, Does.Contain(Disk(@"out\emp_karl_franz.gltf")).And.Contain(Disk(@"out\emp_karl_franz.bin")));
            Assert.That(exported.Files, Is.EquivalentTo(Directory.GetFiles(Disk("out"))), "every file it wrote is named");
        }

        [Test]
        public void Export_IntoAFolderWithFiles_WritesOnlyWhenTold()
        {
            Directory.CreateDirectory(Disk("out"));
            var edited = Write(@"out\emp_karl_franz.glb", [1, 2, 3]);
            var other = Write(@"out\notes.txt", [4]);

            var refused = Send(new IpcRequest { Action = "export", Path = KarlRmv, Folder = Disk("out"), Format = "glb" });
            Assert.That(refused.Error, Does.Contain("is not empty"));
            Assert.That(File.ReadAllBytes(edited), Is.EqualTo(new byte[] { 1, 2, 3 }));

            var written = Ok(new IpcRequest { Action = "export", Path = KarlRmv, Folder = Disk("out"), Format = "glb", Replace = true });
            Assert.That(written.Files![0], Is.EqualTo(edited));
            Assert.That(written.Files, Does.Not.Contain(other), "only what it wrote, not what was there");
            Assert.That(new FileInfo(edited).Length, Is.GreaterThan(1000));
            Assert.That(File.ReadAllBytes(other), Is.EqualTo(new byte[] { 4 }));
        }

        [Test]
        public void Export_NamesWhatItCanNot()
        {
            IpcResponse Export(Action<IpcRequest> change)
            {
                var request = new IpcRequest { Action = "export", Path = KarlRmv, Folder = Disk("out"), Format = "glb" };
                change(request);
                return Send(request);
            }

            Assert.That(Export(x => x.Format = "fbx").Error, Does.Contain("to .fbx").And.Contain(".gltf, .glb").And.Contain(".blend"));
            Assert.That(Export(x => x.Path = Idle).Error, Is.EqualTo("Nothing converts hu1_2hh_stand_idle_01.anim"));
            Assert.That(Export(x => x.Path = @"variantmeshes").Error, Does.Contain("takes one file"));
            Assert.That(Export(x => x.Animations = [@"animations\no\such.anim"]).Error, Does.Contain("humanoid01").And.Contain(@"animations\no\such.anim"));
            Assert.That(Export(x => x.Values = new() { ["ExportTexture"] = "false" }).Error, Does.Contain("no property ExportTexture").And.Contain("ExportTextures"));
            Assert.That(Export(x => (x.Format, x.Animations) = ("blend", [Idle])).Error, Does.Contain("without animations"));
            Assert.That(Directory.Exists(Disk("out")) ? Directory.GetFileSystemEntries(Disk("out")) : [], Is.Empty);
        }

        [Test]
        public void AModelWhoseSkeletonIsNotLoaded_GoesOutWithoutIt_AndSaysSo()
        {
            var pack = _runner.PackFileService.GetActiveContainer()!;
            var bytes = Packs.FindFile(KarlRmv)!.DataSource.ReadData();
            var at = System.Text.Encoding.ASCII.GetString(bytes).IndexOf("humanoid01", StringComparison.Ordinal);
            System.Text.Encoding.ASCII.GetBytes("humanoidxx").CopyTo(bytes, at);
            Packs.AddFilesToPack(pack, [new NewPackFileEntry("test", PackFile.CreateFromBytes("lost.rigid_model_v2", bytes))]);

            var reply = Ok(new IpcRequest { Action = "export", Path = @"test\lost.rigid_model_v2", Folder = Disk("out"), Format = "glb" });

            Assert.That(reply.Files![0], Is.EqualTo(Disk(@"out\lost.glb")));
            Assert.That(ModelRoot.Load(reply.Files[0]).LogicalSkins, Is.Empty);
            Assert.That(System.Text.Json.JsonSerializer.Serialize(reply.Data), Does.Contain("humanoidxx").And.Contain("was not found"));
        }

        [Test]
        public void Import_ReplacesOnlyWhenTold_InOneUndoStep()
        {
            var glb = Ok(new IpcRequest { Action = "export", Path = KarlRmv, Folder = Disk("out"), Format = "glb" }).Files![0];
            IpcResponse Import(bool? replace) => Send(new IpcRequest { Action = "import", Path = "test", Files = [glb], Convert = true, Replace = replace, Values = new() { ["ImportMaterials"] = "false" } });
            var pack = Packs.GetActiveContainer()!;

            var first = Import(null);
            Assert.That(first.Ok, Is.True, first.Error);
            Assert.That(first.Files, Does.Contain(@"test\emp_karl_franz.rigid_model_v2"));
            Assert.That(first.Files!.All(pack.ContainsFile), Is.True);
            Assert.That(Import(null).Error, Does.Contain(@"already contains test\emp_karl_franz.rigid_model_v2"));
            Assert.That(Import(true).Ok, Is.True);

            var history = _runner.ServiceProvider.GetRequiredService<Shared.Core.PackFiles.History.FileExplorerHistory>();
            history.Undo();
            Assert.That(pack.ContainsFile(@"test\emp_karl_franz.rigid_model_v2"), Is.True, "the first import is still there");
            history.Undo();
            Assert.That(first.Files!.Any(pack.ContainsFile), Is.False);
        }

        [Test]
        public void Import_StopsAtTheFileThatFails_AndNamesWhatWentInBefore()
        {
            var png = Write("wall_normal.png", Png());
            var reply = Send(new IpcRequest { Action = "import", Path = "test", Files = [png, Write("bad.glb", [1, 2, 3])], Convert = true });

            Assert.That(reply.Error, Does.StartWith("bad.glb was not imported").And.Contain("Can't read the glTF/GLB file").And.Contain(@"test\wall_normal.dds"));
            Assert.That(Packs.GetActiveContainer()!.ContainsFile(@"test\wall_normal.dds"), Is.True);
        }

        [Test]
        public void Import_NamesWhatWentInBefore_WhenAConverterThrows()
        {
            _waiting.Fails = true;
            var reply = Send(new IpcRequest { Action = "import", Path = "test", Files = [Write("wall_normal.png", Png()), Write("one.slow", [1])], Convert = true });

            Assert.That(reply.Error, Does.StartWith("one.slow was not imported").And.Contain("it broke").And.Contain(@"test\wall_normal.dds"));
            Assert.That(reply.Files, Is.EqualTo(new[] { @"test\wall_normal.dds" }));
        }

        [Test]
        public void Import_ChecksEveryFile_BeforeTheFirstGoesIn()
        {
            var png = Write("wall_normal.png", Png());
            string? Error(string other, Dictionary<string, string?>? values = null) =>
                Send(new IpcRequest { Action = "import", Path = "test", Files = [png, other], Convert = true, Values = values }).Error;

            Assert.That(Error(Write("song.mp3", [1])), Does.StartWith("song.mp3 was not imported").And.Contain(".glb"));
            Assert.That(Error(Write("model.glb", [1, 2, 3]), new() { ["TextureType"] = "Normal" }), Does.StartWith("model.glb was not imported").And.Contain("no property TextureType"));
            Assert.That(Packs.GetActiveContainer()!.ContainsFile(@"test\wall_normal.dds"), Is.False);
        }

        // As a plugin may register its importer
        [Test]
        public void Import_GivesEachFileItsOwnSetup_WhenOneConverterTakesThemAll()
        {
            _waiting.Go.Set();

            var reply = Ok(new IpcRequest { Action = "import", Path = "test", Files = [Write("one.slow", [1]), Write("two.slow", [1])], Convert = true });

            Assert.That(reply.Files, Is.EqualTo(new[] { @"test\one.txt", @"test\two.txt" }));
        }

        [Test]
        public void Import_KeepsTheCallersOption_OverTheOneTheFileNameGives()
        {
            _waiting.Go.Set();

            var reply = Ok(new IpcRequest { Action = "import", Path = "test", Files = [Write("one.slow", [1])], Convert = true, Values = new() { ["OutputName"] = "mine.txt" } });

            Assert.That(reply.Files, Is.EqualTo(new[] { @"test\mine.txt" }));
        }

        [Test]
        public void Import_Fails_WhenItsPackIsClosedMeanwhile()
        {
            var pack = Packs.GetActiveContainer()!;
            var reply = _handler.HandleAsync(new IpcRequest { Action = "import", Path = "test", Files = [Write("one.slow", [1])], Convert = true }, CancellationToken.None);
            WaitUntilStarted();

            Packs.UnloadPackContainer(pack);
            _waiting.Go.Set();

            Assert.That(Wait(reply).Error, Does.StartWith($"{pack.Name} was closed while one.slow was converted"));
        }

        void WaitUntilStarted()
        {
            var started = new DispatcherFrame();
            Task.Run(() => { _waiting.Started.Wait(TimeSpan.FromSeconds(20)); started.Continue = false; });
            Dispatcher.PushFrame(started);
        }

        [Test]
        public void WhatIsDoneWhileAFileIsConverted_IsNoPartOfTheImportsUndoStep()
        {
            var (pack, history) = (Packs.GetActiveContainer()!, _runner.ServiceProvider.GetRequiredService<FileExplorerHistory>());
            var reply = _handler.HandleAsync(new IpcRequest { Action = "import", Path = "test", Files = [Write("one.slow", [1])], Convert = true }, CancellationToken.None);
            WaitUntilStarted();

            using (history.Record("Mine"))
                Packs.AddFilesToPack(pack, [new NewPackFileEntry("mine", PackFile.CreateFromBytes("mine.txt", [1]))]);
            Assert.That(history.UndoDescription, Is.EqualTo("Mine"));
            _waiting.Go.Set();
            Assert.That(Wait(reply).Error, Is.Null);

            Assert.That(history.UndoDescription, Is.EqualTo("Import one.slow"));
            history.Undo();
            Assert.That((pack.ContainsFile(@"test\one.txt"), pack.ContainsFile(@"mine\mine.txt")), Is.EqualTo((false, true)));
        }

        [TestCase("wall_normal"), TestCase("wall_material_map"), TestCase("wall_base_colour")]
        public void ATexture_GoesInAsDds_AndOutAsPng_WhateverItsKind(string name)
        {
            Ok(new IpcRequest { Action = "import", Path = "test", Files = [Write(name + ".png", Png())], Convert = true });

            var reply = Ok(new IpcRequest { Action = "export", Path = $@"test\{name}.dds", Folder = Disk("out"), Format = "png" });

            Assert.That(reply.Files, Is.EqualTo(new[] { Disk($@"out\{name}.png") }));
            using var picture = new System.Drawing.Bitmap(reply.Files![0]);
            Assert.That((picture.Width, picture.Height), Is.EqualTo((8, 8)));
        }

        static byte[] Png()
        {
            using var bitmap = new System.Drawing.Bitmap(8, 8);
            using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
                graphics.Clear(System.Drawing.Color.FromArgb(128, 128, 255));
            using var stream = new MemoryStream();
            bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
            return stream.ToArray();
        }
    }
}
