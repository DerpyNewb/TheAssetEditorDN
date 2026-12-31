using Editors.Ipc;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Shared.Core.Commands;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Test.TestingUtility.Shared;

namespace Test.Ipc
{
    // The pack actions through the handler the pipe calls. Each test checks the packs or the disk, not only the reply.
    public class PackRequestsTests
    {
        AssetEditorTestRunner _runner = null!;
        IPackFileContainer _game = null!;
        IIpcRequestHandler _handler = null!;
        string _folder = null!;

        [SetUp]
        public void Start()
        {
            _folder = Directory.CreateTempSubdirectory("ipc_packs_").FullName;
            _runner = new AssetEditorTestRunner([new IpcPlugin()], forceValidateServiceScopes: false);
            _game = _runner.CreateCaContainer()!;
            _handler = _runner.ServiceProvider.GetRequiredService<IIpcRequestHandler>();
        }

        [TearDown]
        public void End()
        {
            _runner.Dispose();
            Directory.Delete(_folder, true);
        }

        IPackFileService Packs => _runner.PackFileService;
        string Disk(string name) => Path.Combine(_folder, name);
        IpcResponse Send(IpcRequest request) => _handler.HandleAsync(request, CancellationToken.None).GetAwaiter().GetResult();
        IpcResponse Pack(string name, string? path = null) => Send(new IpcRequest { Action = "packs", Name = name, Path = path! });
        List<EditorRequests.PackInfo> List() => (List<EditorRequests.PackInfo>)Send(new IpcRequest { Action = "packs" }).Data!;

        string Write(string name, params byte[] bytes)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Disk(name))!);
            File.WriteAllBytes(Disk(name), bytes);
            return Disk(name);
        }

        static byte[] Read(PackFile? file) => file!.DataSource.ReadData();

        [Test]
        public void Create_PutsAPackOnDisk_MakesItActive_AndNeverReplacesOne()
        {
            var made = Pack("create", Disk("agent"));

            Assert.That(made.Ok, Is.True, made.Error);
            Assert.That(File.Exists(Disk("agent.pack")), Is.True);
            Assert.That(Packs.GetActiveContainer()!.SystemFilePath, Is.EqualTo(Disk("agent.pack")));
            Assert.That(List().Select(x => (x.Name, x.Active, x.ReadOnly)), Is.EquivalentTo(new[] { ("CA", false, true), (Packs.GetActiveContainer()!.Name, true, false) }));

            var taken = Write("taken.pack", 1, 2, 3);
            foreach (var path in new[] { taken, Disk("agent.pack") })
                Assert.That(Pack("create", path).Error, Does.Contain("already exists"), path);
            Assert.That(File.ReadAllBytes(taken), Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That(List(), Has.Count.EqualTo(2));
        }

        [Test]
        public void Create_WhereItCannotSave_LeavesNoPackBehind()
        {
            Assert.That(Pack("create", Disk(@"no\such\folder\agent.pack")).Ok, Is.False);
            Assert.That(Pack("create", "agent.pack").Error, Does.Contain("full path"));
            Assert.That(List().Select(x => x.Name), Is.EqualTo(new[] { "CA" }));
        }

        [Test]
        public void APackMadeImportedIntoAndSaved_OpensForEditingWithItsFiles()
        {
            Pack("create", Disk("agent.pack"));
            Assert.That(Send(new IpcRequest { Action = "import", Path = "ui/test", Files = [Write("Icon.png", 7, 8, 9)] }).Files, Is.EqualTo(new[] { @"ui\test\icon.png" }));
            Assert.That(List().Single(x => x.Active).Unsaved, Is.True);
            Assert.That(Pack("close", "agent").Error, Does.Contain("unsaved"));
            Assert.That(Send(new IpcRequest { Action = "savepack" }).Ok, Is.True);
            Assert.That(Pack("close", "agent").Ok, Is.True);
            Assert.That(Packs.GetActiveContainer(), Is.Null);

            var opened = Pack("open", Disk("agent.pack"));

            Assert.That(opened.Ok, Is.True, opened.Error);
            Assert.That(Packs.GetActiveContainer()!.SystemFilePath, Is.EqualTo(Disk("agent.pack")));
            Assert.That(Read(Packs.FindFile(@"ui\test\icon.png")), Is.EqualTo(new byte[] { 7, 8, 9 }));
            Assert.That(Pack("open", Disk("agent.pack")).Error, Does.Contain("already loaded"));
            Assert.That(Pack("open", Disk("missing.pack")).Error, Does.Contain("missing.pack"));
        }

        // The app asks whether to close a pack's open files in a box, which nobody is there to answer.
        [Test]
        public void Close_WithAFileOfThePackOpen_NamesTheTab_AndDiscardClosesItWithoutAsking()
        {
            Pack("create", Disk("agent.pack"));
            Send(new IpcRequest { Action = "import", Path = "text", Files = [Write("notes.txt", 65)] });
            Send(new IpcRequest { Action = "savepack" });
            _runner.CommandFactory.Create<OpenEditorCommand>().Execute(Packs.FindFile(@"text\notes.txt")!);
            Assert.That(Tabs(), Is.EqualTo(new[] { "notes.txt" }), "precondition");

            Assert.That(Pack("close", "agent").Error, Does.Contain("notes.txt").And.Contain("discard"));
            Assert.That(Tabs(), Has.Count.EqualTo(1));
            Assert.That(List().Select(x => x.Name), Has.Some.StartsWith("agent"));

            var closed = Send(new IpcRequest { Action = "packs", Name = "close", Path = "agent", Discard = true });

            Assert.That(closed.Ok, Is.True, closed.Error);
            Assert.That(Tabs(), Is.Empty);
            Assert.That(List().Select(x => x.Name), Is.EqualTo(new[] { "CA" }));
            _runner.Dialogs.Verify(x => x.ShowYesNoBox(It.IsAny<string>(), It.IsAny<string>()), Times.Never);

            List<string> Tabs() => ((List<EditorRequests.EditorInfo>)Send(new IpcRequest { Action = "editors" }).Data!).Select(x => x.Title).ToList();
        }

        [Test]
        public void Activate_TakesAPackByItsNameOrPath_ButNotAReadOnlyOne()
        {
            Pack("create", Disk("one.pack"));
            Pack("create", Disk("two.pack"));

            Assert.That(Pack("activate", "one").Ok, Is.True);
            Assert.That(Packs.GetActiveContainer()!.SystemFilePath, Is.EqualTo(Disk("one.pack")));
            Assert.That(Pack("activate", Disk("TWO.pack").Replace('\\', '/')).Ok, Is.True);
            Assert.That(Packs.GetActiveContainer()!.SystemFilePath, Is.EqualTo(Disk("two.pack")));

            Assert.That(Pack("activate", "CA").Ok, Is.False);
            Assert.That(Pack("activate", "three").Error, Does.Contain("one").And.Contain("two"), "the names there are");
            Assert.That(Packs.GetActiveContainer()!.SystemFilePath, Is.EqualTo(Disk("two.pack")));
        }

        [Test]
        public void Import_TakesAFolderWithItsName_AndReplacesOnlyWhenTold()
        {
            Assert.That(Send(new IpcRequest { Action = "import", Files = [Write("a.txt", 1)] }).Error, Does.Contain("active"));
            Pack("create", Disk("agent.pack"));
            Write(@"Shields\a.dds", 1);
            Write(@"Shields\Deep\b.dds", 2);

            var added = Send(new IpcRequest { Action = "import", Path = "art", Files = [Disk("Shields")] });
            Assert.That(added.Files, Is.EquivalentTo(new[] { @"art\shields\a.dds", @"art\shields\deep\b.dds" }), added.Error);

            Write(@"Shields\a.dds", 5);
            var again = new IpcRequest { Action = "import", Path = "art", Files = [Disk("Shields")] };
            Assert.That(Send(again).Error, Does.Contain(@"art\shields\a.dds").And.Contain("replace"));
            Assert.That(Read(Packs.FindFile(@"art\shields\a.dds")), Is.EqualTo(new byte[] { 1 }));
            again.Replace = true;
            Assert.That(Send(again).Ok, Is.True);
            Assert.That(Read(Packs.FindFile(@"art\shields\a.dds")), Is.EqualTo(new byte[] { 5 }));

            var clash = Send(new IpcRequest { Action = "import", Path = "x", Files = [Write(@"1\same.txt", 1), Write(@"2\same.txt", 2)] });
            Assert.That(clash.Error, Does.Contain(@"x\same.txt"));
            Assert.That(Send(new IpcRequest { Action = "import", Path = "x", Files = [Disk("nothing.txt")] }).Error, Does.Contain("nothing.txt"));
            Assert.That(Packs.GetActiveContainer()!.GetFileCount(), Is.EqualTo(2));
        }

        void AddToGame(string path, params byte[] bytes) => _game.GetAllFiles()[path] = PackFile.CreateFromBytes(Path.GetFileName(path), bytes);

        [Test]
        public void Export_WritesTheFilesTheGameWouldUse_AndReplacesOnlyWhenTold()
        {
            AddToGame(@"art\shields\a.dds", 1);
            AddToGame(@"art\shields\deep\b.dds", 2);
            AddToGame(@"art\shields_old\c.dds", 3);
            Pack("create", Disk("agent.pack"));
            Send(new IpcRequest { Action = "import", Path = @"art\shields", Files = [Write("a.dds", 9)] });

            var folder = Send(new IpcRequest { Action = "export", Path = "art/shields", Folder = Disk("out") });

            Assert.That(folder.Files, Is.EquivalentTo(new[] { Disk(@"out\shields\a.dds"), Disk(@"out\shields\deep\b.dds") }), folder.Error);
            Assert.That(File.ReadAllBytes(Disk(@"out\shields\a.dds")), Is.EqualTo(new byte[] { 9 }), "the mod's own copy");
            Assert.That(File.ReadAllBytes(Disk(@"out\shields\deep\b.dds")), Is.EqualTo(new byte[] { 2 }));

            var one = new IpcRequest { Action = "export", Path = @"art\shields\a.dds", Folder = Disk(@"out\shields"), Pack = "CA" };
            Assert.That(Send(one).Error, Does.Contain("replace"));
            Assert.That(File.ReadAllBytes(Disk(@"out\shields\a.dds")), Is.EqualTo(new byte[] { 9 }));
            one.Replace = true;
            Assert.That(Send(one).Files, Is.EqualTo(new[] { Disk(@"out\shields\a.dds") }));
            Assert.That(File.ReadAllBytes(Disk(@"out\shields\a.dds")), Is.EqualTo(new byte[] { 1 }), "the game's copy, as pack asked");

            Assert.That(Send(new IpcRequest { Action = "export", Path = "art", Folder = Disk("few"), Limit = 2 }).Error, Does.Contain("3 files").And.Contain("limit"));
            Assert.That(Directory.Exists(Disk("few")), Is.False);
            Assert.That(Send(new IpcRequest { Action = "export", Path = "art/shield", Folder = Disk("out") }).Error, Does.Contain("art\\shield"));
            Assert.That(Send(new IpcRequest { Action = "export", Folder = Disk("out") }).Ok, Is.False, "everything there is");
        }
    }
}
