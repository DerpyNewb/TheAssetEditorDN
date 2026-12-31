using System.IO;
using Editors.AnimIdMigrator;
using Microsoft.Extensions.DependencyInjection;
using Shared.Core.Commands;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.Core.PackFiles.Utility;
using Shared.Core.Services;
using Shared.Core.Editors;
using Test.TestingUtility.Shared;
using static Test.AnimIdMigrator.SlotMigrationTests;

namespace Test.AnimIdMigrator
{
    public class AnimIdMigratorEditorTests
    {
        const string Folder = @"animations\database\battle\bin";
        const string LoosePath = Folder + @"\loose.bin";
        const string AnimPackPath = Folder + @"\mine.animpack";
        const string Battle = "animations/database/battle/bin/";

        AssetEditorTestRunner _runner = null!;

        [SetUp]
        public void SetUp()
        {
            _runner = new AssetEditorTestRunner([new AnimIdMigratorPlugin()]);
            _runner.CreateCaContainer();
        }

        [TearDown]
        public void TearDown() => _runner.Dispose();

        AnimIdMigratorViewModel Open() => (AnimIdMigratorViewModel)_runner.CommandFactory.Create<OpenEditorCommand>().Execute(AnimIdMigratorPlugin.AnimIdMigrator);

        IPackFileContainer EditablePack(params (string Name, byte[] Data)[] files)
        {
            var pack = _runner.CreateOutputPack();
            _runner.PackFileService.AddFilesToPack(pack, files.Select(x => new NewPackFileEntry(Folder, PackFile.CreateFromBytes(x.Name, x.Data))).ToList());
            return pack;
        }

        byte[] Read(string path) => _runner.PackFileService.FindFile(path, _runner.PackFileService.GetActiveContainer())!.DataSource.ReadData();

        static AnimIdMigratorViewModel Scanned(AnimIdMigratorViewModel vm)
        {
            vm.OldTable = Seven;
            vm.Scan();
            return vm;
        }

        [Test]
        public void Tool_IsInTheAnimationToolsMenu()
        {
            var info = _runner.ServiceProvider.GetRequiredService<IEditorDatabase>().GetEditorInfos().Single(x => x.Id == AnimIdMigratorPlugin.AnimIdMigrator);

            _runner.ServiceProvider.GetRequiredService<LocalizationManager>().LoadLanguage("en");

            Assert.That((info.ShowInEditorsMenu, info.EditorsMenuSection, AnimIdMigratorPlugin.AnimIdMigrator.ToString()), Is.EqualTo((true, EditorsMenuSection.Animation, "AnimIdMigrator_Editor")));
            Assert.That(Open().DisplayName, Is.EqualTo("Anim ID Migrator"));
        }

        [Test]
        public void Scan_FindsLooseAndPackedBattleBins()
        {
            EditablePack(("loose.bin", Bin("loose.bin", 0, 1603)), ("mine.animpack", AnimPack((Battle + "packed.bin", Bin("packed.bin", 1, 1604)))));

            var vm = Scanned(Open());

            Assert.That(vm.Errors, Is.Empty);
            Assert.That(vm.Moves.Select(x => (x.Entry, x.OldId, x.NewId)), Is.EquivalentTo(new[] { (LoosePath, 1603, 1605), (Battle + "packed.bin", 1604, 1606) }));
            Assert.That(vm.Moves.Count, Is.EqualTo(2));
            Assert.That(vm.Summary, Is.EqualTo("2 rows move in 2 files."));
            Assert.That(vm.CanApply, Is.True);
        }

        [Test]
        public void Apply_WritesTheMovedIds()
        {
            EditablePack(("loose.bin", Bin("loose.bin", 0, 1603)), ("mine.animpack", AnimPack((Battle + "packed.bin", Bin("packed.bin", 1, 1604)))));
            var vm = Scanned(Open());

            Assert.That(vm.Apply(), Is.True);

            Assert.That(Ids(Read(LoosePath)), Is.EqualTo(new uint[] { 0, 1605 }));
            Assert.That(Ids(Entries(Read(AnimPackPath))[Battle + "packed.bin"]), Is.EqualTo(new uint[] { 1, 1606 }));
            Assert.That((vm.Applied, vm.CanApply), Is.EqualTo((true, false)));
        }

        [Test]
        public void Apply_AnimPackWithTwoMovedBins_Writes()
        {
            var campaign = Bin("c.bin", 1603);
            EditablePack(("mine.animpack", AnimPack((Battle + "one.bin", Bin("one.bin", 1603)), ("animations/database/campaign/bin/c.bin", campaign), (Battle + "two.bin", Bin("two.bin", 2, 1657)))));
            var vm = Scanned(Open());

            Assert.That(vm.Apply(), Is.True);

            var entries = Entries(Read(AnimPackPath));
            Assert.That(Ids(entries[Battle + "one.bin"]), Is.EqualTo(new uint[] { 1605 }));
            Assert.That(Ids(entries[Battle + "two.bin"]), Is.EqualTo(new uint[] { 2, 1695 }));
            Assert.That(entries["animations/database/campaign/bin/c.bin"], Is.EqualTo(campaign));
        }

        [Test]
        public void Apply_WithAnUnmappedSlot_WritesNothing()
        {
            var loose = Bin("loose.bin", 1603);
            var animPack = AnimPack((Battle + "packed.bin", Bin("packed.bin", 1604, 5000)));
            EditablePack(("loose.bin", loose), ("mine.animpack", animPack));
            var vm = Scanned(Open());

            Assert.That(vm.CanApply, Is.False);
            Assert.That(vm.Errors.Single(), Does.Contain(Battle + "packed.bin").And.Contain("5000"));
            Assert.That(vm.Moves.Select(x => x.Entry), Is.EqualTo(new[] { LoosePath }));
            Assert.That(vm.Apply(), Is.False);
            Assert.That(Read(LoosePath), Is.EqualTo(loose));
            Assert.That(Read(AnimPackPath), Is.EqualTo(animPack));
        }

        [Test]
        public void Apply_Twice_SecondIsRefused()
        {
            EditablePack(("loose.bin", Bin("loose.bin", 1603)));
            var vm = Scanned(Open());
            Assert.That(SlotMigration.Map(Seven, SlotTables.Current)[1605], Is.EqualTo(1607));

            Assert.That(vm.Apply(), Is.True);
            Assert.That(vm.CanApply, Is.False);
            Assert.That(vm.Apply(), Is.False);

            Assert.That(Ids(Read(LoosePath)), Is.EqualTo(new uint[] { 1605 }));
        }

        [Test]
        public void Scan_AfterApply_DoesNotListTheMigratedIdsAsMoves()
        {
            EditablePack(("loose.bin", Bin("loose.bin", 1603)));
            var vm = Scanned(Open());
            Assert.That(vm.Apply(), Is.True);

            vm.Scan();

            Assert.That((vm.Moves.Count, vm.Errors.Count, vm.CanApply), Is.EqualTo((0, 0, false)));
            Assert.That(vm.Summary, Does.StartWith("Apply has already run in this tab").And.Contain("Do not run the migrator on them again."));
            Assert.That(Ids(Read(LoosePath)), Is.EqualTo(new uint[] { 1605 }));
        }

        [Test]
        public void Apply_AfterTheFilesChanged_IsRefused()
        {
            EditablePack(("loose.bin", Bin("loose.bin", 1603)));
            var first = Scanned(Open());
            var second = Scanned(Open());
            Assert.That(first.Apply(), Is.True);

            Assert.That(second.CanApply, Is.True);
            Assert.That(second.Apply(), Is.False);

            Assert.That(second.Summary, Does.Contain("Scan again"));
            Assert.That(Ids(Read(LoosePath)), Is.EqualTo(new uint[] { 1605 }));
        }

        [Test]
        public void Apply_AnotherEditablePack_IsRefused()
        {
            EditablePack(("loose.bin", Bin("loose.bin", 1603)));
            var vm = Scanned(Open());
            var other = EditablePack(("loose.bin", Bin("loose.bin", 1603)));

            Assert.That(vm.Apply(), Is.False);

            Assert.That(vm.Summary, Does.Contain("Scan again"));
            Assert.That(Ids(Read(LoosePath)), Is.EqualTo(new uint[] { 1603 }));
            Assert.That(_runner.PackFileService.GetActiveContainer(), Is.SameAs(other));
        }

        [Test]
        public void Apply_SaveFailsOnSecondFile_ReportsWhatWasWritten()
        {
            EditablePack(("loose.bin", Bin("loose.bin", 1603)), ("mine.animpack", AnimPack((Battle + "packed.bin", Bin("packed.bin", 1604)))));
            var saver = new FailingSecondSave(_runner.ServiceProvider.GetRequiredService<IFileSaveService>());
            var vm = Scanned(new AnimIdMigratorViewModel(_runner.PackFileService, saver, _runner.ServiceProvider.GetRequiredService<LocalizationManager>()));

            Assert.That(vm.Apply(), Is.False);

            Assert.That(saver.Paths, Has.Count.EqualTo(2));
            Assert.That(vm.Summary, Does.Contain($"Written: {saver.Paths[0]}").And.Contain($"Failed: {saver.Paths[1]}").And.EndWith("Close the pack without saving it to undo this."));
            Assert.That((saver.Paths[0], Ids(Read(LoosePath))[0]), Is.EqualTo((LoosePath, 1605u)));
            Assert.That(vm.CanApply, Is.False);
        }

        [Test]
        public void Scan_NoEditablePack_SaysSo()
        {
            var vm = Scanned(Open());

            Assert.That(vm.Summary, Is.EqualTo("There is no active pack. Create or open one, then scan again."));
            Assert.That(vm.CanApply, Is.False);
        }

        [Test]
        public void Scan_NoBattleBins_SaysSo()
        {
            var pack = _runner.CreateOutputPack();
            _runner.PackFileService.AddFilesToPack(pack, [
                new NewPackFileEntry(@"animations\database\campaign\bin", PackFile.CreateFromBytes("c.bin", Bin("c.bin", 1603))),
                new NewPackFileEntry(@"animations\database\campaign\bin", PackFile.CreateFromBytes("c.animpack", AnimPack(("animations/database/campaign/bin/c.bin", Bin("c.bin", 1603))))),
            ]);

            var vm = Scanned(Open());

            Assert.That(vm.Summary, Is.EqualTo("No battle animation tables in the active pack."));
            Assert.That(vm.CanApply, Is.False);
        }

        [Test]
        public void Scan_WithNoOldTable_AsksForOne()
        {
            EditablePack(("loose.bin", Bin("loose.bin", 1603)));
            var vm = Open();

            vm.Scan();

            Assert.That((vm.OldTable, vm.Moves.Count, vm.CanApply), Is.EqualTo(((SlotTable?)null, 0, false)));
            Assert.That(vm.Summary, Is.EqualTo("Choose the old slot table first."));
        }

        [Test]
        public void ChangingTheOldTable_ClearsTheScan()
        {
            EditablePack(("loose.bin", Bin("loose.bin", 1603)));
            var vm = Scanned(Open());

            vm.OldTable = vm.Choices[1];

            Assert.That((vm.Moves.Count, vm.CanApply, vm.Summary), Is.EqualTo((0, false, "")));
        }

        [Test]
        public void LoadTableFromFile_AddsAChoiceOrSaysWhyNot()
        {
            var vm = Open();
            var good = Path.Combine(Path.GetTempPath(), $"anim_ids_{Guid.NewGuid():N}.csv");
            var bad = Path.Combine(Path.GetTempPath(), $"anim_ids_{Guid.NewGuid():N}.txt");
            File.WriteAllText(good, "0\t\t\tMISSING_ANIM\n1\t\t\tSTAND\n");
            File.WriteAllText(bad, "hello world\n");
            try
            {
                vm.LoadTableFromFile(bad);
                Assert.That((vm.OldTable, vm.Choices.Count), Is.EqualTo(((SlotTable?)null, SlotTables.OldTables.Count)));
                Assert.That(vm.Summary, Does.Contain(bad).And.Contain("line 1"));

                vm.LoadTableFromFile(good);
                Assert.That(vm.Choices.Count, Is.EqualTo(SlotTables.OldTables.Count + 1));
                Assert.That(vm.OldTable, Is.SameAs(vm.Choices[^1]));
                Assert.That(vm.OldTable!.Names, Is.EqualTo(new Dictionary<int, string> { [0] = "MISSING_ANIM", [1] = "STAND" }));
            }
            finally
            {
                File.Delete(good);
                File.Delete(bad);
            }
        }

        [Test]
        public void LoadTableFromFile_SameFileTwice_ReusesTheChoice()
        {
            var vm = Open();
            WithFile("0\t\t\tMISSING_ANIM\n1\t\t\tSTAND\n", ".csv", path =>
            {
                vm.LoadTableFromFile(path);
                var loaded = vm.OldTable;
                vm.OldTable = vm.Choices[0];

                vm.LoadTableFromFile(path);

                Assert.That(vm.Choices.Count, Is.EqualTo(SlotTables.OldTables.Count + 1));
                Assert.That(vm.OldTable, Is.SameAs(loaded));
            });
        }

        [Test]
        public void LoadTableFromFile_SelectedFileAgainAfterAFailure_ClearsTheFailureMessage()
        {
            var vm = Open();
            WithFile("0\t\t\tMISSING_ANIM\n1\t\t\tSTAND\n", ".csv", good =>
            {
                vm.LoadTableFromFile(good);
                WithFile("hello world\n", ".txt", vm.LoadTableFromFile);
                Assert.That(vm.Summary, Does.Contain("was not loaded"));

                vm.LoadTableFromFile(good);

                Assert.That(vm.Summary, Does.Not.Contain("was not loaded"));
            });
        }

        [Test]
        public void LoadTableFromFile_Failure_ClearsThePreviousScan()
        {
            EditablePack(("loose.bin", Bin("loose.bin", 1603)));
            var vm = Scanned(Open());
            Assert.That(vm.Moves.Count, Is.EqualTo(1));

            WithFile("hello world\n", ".txt", vm.LoadTableFromFile);

            Assert.That((vm.Moves.Count, vm.Errors.Count, vm.CanApply), Is.EqualTo((0, 0, false)));
            Assert.That(vm.Summary, Does.Contain("was not loaded"));
            Assert.That(vm.OldTable, Is.SameAs(Seven));
        }

        static void WithFile(string text, string extension, Action<string> use)
        {
            var path = Path.Combine(Path.GetTempPath(), $"anim_ids_{Guid.NewGuid():N}{extension}");
            File.WriteAllText(path, text);
            try
            {
                use(path);
            }
            finally
            {
                File.Delete(path);
            }
        }

        class FailingSecondSave(IFileSaveService inner) : IFileSaveService
        {
            public List<string> Paths { get; } = [];

            public PackFile? Save(string fullPathWithExtention, byte[] content, bool prompOnConflict)
            {
                Paths.Add(fullPathWithExtention);
                if (Paths.Count == 2)
                    throw new IOException("disk full");
                return inner.Save(fullPathWithExtention, content, prompOnConflict);
            }

            public PackFile? SaveAs(string fullPathWithExtention, byte[] content) => throw new NotSupportedException();
            public string? AskForSavePath(string extention) => throw new NotSupportedException();
            public Func<string, string?>? PickPath { get; set; }
            public PackFile? SaveOpenFile(PackFile? file, string extention, byte[] content) => throw new NotSupportedException();
        }
    }
}
