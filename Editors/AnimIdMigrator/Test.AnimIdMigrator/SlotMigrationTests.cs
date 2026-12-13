using Shared.Core.Games;
using System.Diagnostics;
using System.IO;
using Editors.AnimIdMigrator;
using Editors.Shared.Core.Common;
using Microsoft.Extensions.DependencyInjection;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.Core.PackFiles.Utility;
using Shared.GameFormats.AnimationPack;
using Shared.GameFormats.AnimationPack.AnimPackFileTypes;
using Shared.GameFormats.AnimationPack.AnimPackFileTypes.Wh3;
using Test.TestingUtility.Shared;
using AnimationBinEntry = Shared.GameFormats.AnimationPack.AnimPackFileTypes.Wh3.AnimationBinEntry;

namespace Test.AnimIdMigrator
{
    public class SlotMigrationTests
    {
        const string Battle = "animations/database/battle/bin/";
        const string KnightTable = Battle + "hu1_empire_hr1_warhorse_lance_sword_shield.bin";
        const string TablesAnimPack = @"animations\database\battle\bin\animation_tables__.animpack";

        static SlotTable Table(params string[] names) => new("test", names.Select((x, i) => (x, i)).ToDictionary(x => x.i, x => x.x));
        internal static SlotTable Seven => SlotTables.OldTables.Single(x => x.DisplayName == "7.0 table (RPFM)");
        static SlotTable Four => SlotTables.OldTables.Single(x => x.DisplayName == "4.0 table");

        static readonly IReadOnlyDictionary<int, int> Insertion = SlotMigration.Map(Table("A", "B", "C", "D"), Table("A", "B", "NEW_1", "NEW_2", "C", "D"));

        internal static byte[] Bin(string name, params int[] ids)
        {
            var table = new AnimationBinWh3(name) { Name = Path.GetFileNameWithoutExtension(name), SkeletonName = "humanoid01" };
            foreach (var id in ids)
                table.AnimationTableEntries.Add(new AnimationBinEntry { AnimationId = (uint)id, BlendIn = 0.2f, SelectionWeight = 1, WeaponBools = 3, AnimationRefs = [new() { AnimationFile = $"a{id}.anim", AnimationMetaFile = "", AnimationSoundMetaFile = "" }] });
            return table.ToByteArray();
        }

        internal static byte[] AnimPack(params (string Name, byte[] Data)[] entries)
        {
            var db = new AnimationPackFileDatabase("test.animpack");
            foreach (var (name, data) in entries)
                db.AddFile(new UnknownAnimFile(name, data));
            return AnimationPackSerializer.ConvertToBytes(db);
        }

        internal static Dictionary<string, byte[]> Entries(byte[] animPack) => AnimTableEdits.ReadEntries(animPack).ToDictionary(x => x.Name, x => x.Data);

        internal static uint[] Ids(byte[] bin) => new AnimationBinWh3("x.bin", bin).AnimationTableEntries.Select(x => x.AnimationId).ToArray();

        static readonly Lazy<IPackFileContainer?> AnimPackContainer = new(() =>
        {
            var dataFolder = Environment.GetEnvironmentVariable("WH3_DATA");
            if (dataFolder == null || !Directory.Exists(dataFolder))
                return null;
            var runner = new AssetEditorTestRunner([new AnimIdMigratorPlugin()], forceValidateServiceScopes: false);
            return runner.ServiceProvider.GetRequiredService<IPackFileContainerLoader>().CreateFromPackFile(PackFileContainerType.Normal, Path.Combine(dataFolder, "anim.pack"), true);
        });

        static IPackFileContainer VanillaAnimPack()
        {
            Assume.That(AnimPackContainer.Value, Is.Not.Null, "set WH3_DATA to the game's data folder");
            return AnimPackContainer.Value!;
        }

        static byte[] VanillaFile(string path) => VanillaAnimPack().FindFile(path)!.DataSource.ReadData();

        [Test]
        public void Map_InsertionMovesLaterSlotsByName()
        {
            Assert.That(Insertion, Is.EqualTo(new Dictionary<int, int> { [0] = 0, [1] = 1, [2] = 4, [3] = 5 }));
        }

        [Test]
        public void Map_7To9_EqualsRpfmsNineteenPasses()
        {
            var map = SlotMigration.Map(Seven, SlotTables.Current);

            Assert.That(map, Has.Count.EqualTo(2254));
            var starts = Enumerable.Range(0, 19).Select(x => 1603 + 3 * x).ToArray();
            Assert.That(starts[^1], Is.EqualTo(1657));
            foreach (var (from, to) in map)
                Assert.That(to, Is.EqualTo(from + 2 * starts.Count(s => s <= from)), $"slot {from}");
            Assert.That((map[1602], map[1603], map[1656], map[1657]), Is.EqualTo((1602, 1605, 1692, 1695)));
        }

        [Test]
        public void Map_4To7_MovesByName()
        {
            var map = SlotMigration.Map(Four, Seven);

            Assert.That(map, Has.Count.EqualTo(2252));
            foreach (var (from, to) in map)
                Assert.That(Seven.Names[to], Is.EqualTo(Four.Names[from]), $"slot {from}");
            var moved = map.Where(x => x.Key != x.Value).ToList();
            Assert.That(moved, Has.Count.EqualTo(1069));
            Assert.That(moved.All(x => x.Value == x.Key + 2 && x.Key >= 1183), Is.True);
            Assert.That((map[1182], map[1183], map[2251]), Is.EqualTo((1182, 1185, 2253)));
            Assert.That((Seven.Names[1183], Seven.Names[1184]), Is.EqualTo(("TELEPORT_ARRIVAL", "TELEPORT_DEPARTURE")));
        }

        [Test]
        public void Patch7Resource_EqualsRpfm70()
        {
            Assert.That(SlotTables.OldTables.Select(x => x.DisplayName), Is.EqualTo(new[] { "7.0 table (RPFM)", "4.0 table", "dlc23 list (AssetEditor)", "Launch list (AssetEditor)" }));
            Assert.That(Seven.Names, Has.Count.EqualTo(2254));
            Assert.That(Seven.Names.Keys, Is.EquivalentTo(Enumerable.Range(0, 2254)));
            Assert.That((Seven.Names[0], Seven.Names[1602], Seven.Names[1603], Seven.Names[2253]),
                Is.EqualTo(("MISSING_ANIM", "ENGINE_CREW_LOADING_IDLE_3", "ENGINE_CREW_LOADING_1", "BEAM_TEST_LOOPED")));
        }

        [Test]
        public void Current_EqualsRpfm90()
        {
            Assert.That(SlotTables.Current.Names, Has.Count.EqualTo(2292));
            Assert.That(SlotTables.Current.Names.Keys, Is.EquivalentTo(Enumerable.Range(0, 2292)));
            Assert.That((SlotTables.Current.Names[0], SlotTables.Current.Names[2291]), Is.EqualTo(("MISSING_ANIM", "BEAM_TEST_LOOPED")));
        }

        [Test]
        public void ParseSlotTable_ReadsTxtCsvAndPaddedIds()
        {
            var expected = new Dictionary<int, string> { [0] = "MISSING_ANIM", [1] = "STAND" };

            Assert.That(SlotTables.Parse("txt", "\uFEFF\uFEFFMISSING_ANIM\r\nSTAND\r\n").Names, Is.EqualTo(expected));
            Assert.That(SlotTables.Parse("csv", "0\t\t\tMISSING_ANIM\t\n1\t\t\tSTAND\t\t\n").Names, Is.EqualTo(expected));
            Assert.That(SlotTables.Parse("padded", "0   \t\t\tMISSING_ANIM\n1\t\t\tSTAND\n").Names, Is.EqualTo(expected));
            Assert.That(SlotTables.Parse("txt", "X").DisplayName, Is.EqualTo("txt"));
        }

        [Test]
        public void ParseSlotTable_TrimsNames()
        {
            Assert.That(SlotTables.Parse("txt", "STAND\r\n  TURN_RIGHT_TO_WALK_WADING_180").Names[1], Is.EqualTo("TURN_RIGHT_TO_WALK_WADING_180"));
            Assert.That(SlotTables.Parse("txt", "STAND\r\nRESURRECT\t\t \r\nIDLE").Names, Is.EqualTo(new Dictionary<int, string> { [0] = "STAND", [1] = "RESURRECT", [2] = "IDLE" }));

            var dlc24 = SlotTables.OldTables.Single(x => x.DisplayName == "4.0 table");
            Assert.That(dlc24.Names, Has.Count.EqualTo(2252));
            Assert.That((dlc24.Names[0], dlc24.Names[365]), Is.EqualTo(("MISSING_ANIM", "RESURRECT")));
            var launch = SlotTables.OldTables.Single(x => x.DisplayName == "Launch list (AssetEditor)");
            Assert.That(launch.Names[launch.Names.Count - 1], Is.EqualTo("TURN_RIGHT_TO_WALK_WADING_180"));
        }

        [Test]
        public void ParseSlotTable_Garbage_Throws()
        {
            Assert.Throws<InvalidDataException>(() => SlotTables.Parse("empty", ""));
            Assert.Throws<InvalidDataException>(() => SlotTables.Parse("blank", "\uFEFF\r\n  \r\n"));
            var prose = Assert.Throws<InvalidDataException>(() => SlotTables.Parse("prose", "hello world\r\nthis is not a table\r\n"));
            Assert.That(prose!.Message, Does.Contain("line 1").And.Contain("hello world"));
            var csvWithoutName = Assert.Throws<InvalidDataException>(() => SlotTables.Parse("csv", "0\t\t\tSTAND\n1\t\t\t\n"));
            Assert.That(csvWithoutName!.Message, Does.Contain("line 2"));
            var twice = Assert.Throws<InvalidDataException>(() => SlotTables.Parse("twice", "STAND\nIDLE\nSTAND\n"));
            Assert.That(twice!.Message, Does.Contain("line 3").And.Contain("STAND"));
        }

        [Test]
        public void MigrateBin_MovesIdsAndKeepsEverythingElse()
        {
            var watch = Stopwatch.StartNew();
            var data = Entries(VanillaFile(TablesAnimPack))[KnightTable];
            var before = new AnimationBinWh3(KnightTable, data);
            var used = before.AnimationTableEntries.Select(x => (int)x.AnimationId).ToHashSet();
            var row = before.AnimationTableEntries.FindIndex(x => x.AnimationRefs.Count > 0);
            var from = (int)before.AnimationTableEntries[row].AnimationId;
            var to = Enumerable.Range(0, 2292).First(x => !used.Contains(x));
            var map = Enumerable.Range(0, 2292).ToDictionary(x => x, x => x == from ? to : x);

            var result = SlotMigration.MigrateBin(KnightTable, data, map);

            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Moved, Is.EqualTo(new[] { new MovedRow(KnightTable, from, to, SlotTables.Current.Names[to]) }));
            var after = new AnimationBinWh3(KnightTable, result.Data!);
            Assert.That(after.AnimationTableEntries.Select(x => (int)x.AnimationId), Is.EqualTo(before.AnimationTableEntries.Select(x => x.AnimationId == from ? to : (int)x.AnimationId)));
            after.AnimationTableEntries[row].AnimationId = (uint)from;
            Assert.That(after.ToByteArray(), Is.EqualTo(data));
            TestContext.Out.WriteLine($"{before.AnimationTableEntries.Count} rows, {watch.ElapsedMilliseconds} ms with the pack load");
        }

        [Test]
        public void MigrateBin_NothingMoves_ReturnsTheInputBytes()
        {
            var input = Bin("x.bin", 0, 1);
            var result = SlotMigration.MigrateBin("x.bin", input, Insertion);

            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Moved, Is.Empty);
            Assert.That(ReferenceEquals(result.Data, input), Is.True);
        }

        [Test]
        public void MigrateAnimPack_TwoBinsMove_BothMoveAndVerifyPasses()
        {
            var campaign = Bin("animations/database/campaign/bin/c.bin", 2, 3);
            var input = AnimPack((Battle + "one.bin", Bin("one.bin", 1, 2)), ("animations/database/campaign/bin/c.bin", campaign), (Battle + "two.bin", Bin("two.bin", 3)));

            var result = SlotMigration.MigrateFile(@"animations\database\battle\bin\mine.animpack", input, Insertion);

            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Moved.Select(x => (x.Entry, x.OldId, x.NewId)), Is.EqualTo(new[] { (Battle + "one.bin", 2, 4), (Battle + "two.bin", 3, 5) }));
            var entries = Entries(result.Data!);
            Assert.That(entries.Keys, Is.EqualTo(new[] { Battle + "one.bin", "animations/database/campaign/bin/c.bin", Battle + "two.bin" }));
            Assert.That(Ids(entries[Battle + "one.bin"]), Is.EqualTo(new uint[] { 1, 4 }));
            Assert.That(Ids(entries[Battle + "two.bin"]), Is.EqualTo(new uint[] { 5 }));
            Assert.That(entries["animations/database/campaign/bin/c.bin"], Is.EqualTo(campaign));
        }

        [Test]
        public void MigrateAnimPack_MovesBattleBinsOnly()
        {
            var campaign = Bin("animations/database/campaign/bin/x.bin", 3);
            var input = AnimPack((Battle + "x.bin", Bin("x.bin", 0, 3)), ("animations/database/campaign/bin/x.bin", campaign));

            var result = SlotMigration.MigrateFile(@"animations\database\battle\bin\mine.animpack", input, Insertion);

            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.PackPath, Is.EqualTo(@"animations\database\battle\bin\mine.animpack"));
            var entries = Entries(result.Data!);
            Assert.That(Ids(entries[Battle + "x.bin"]), Is.EqualTo(new uint[] { 0, 5 }));
            Assert.That(entries["animations/database/campaign/bin/x.bin"], Is.EqualTo(campaign));

            Assert.That(SlotMigration.IsBattleBin(@"Animations\Database\Battle\Bin\X.BIN"), Is.True);
            Assert.That(SlotMigration.IsBattleBin("animations/database/campaign/bin/x.bin"), Is.False);
            Assert.That(SlotMigration.IsBattleBin(@"animations\database\battle\bin\mine.animpack"), Is.False);
        }

        [Test]
        public void IsBattleBin_ComparesOrdinally()
        {
            Assert.That(SlotMigration.IsBattleBin("\u00ADanimations/database/battle/bin/x.bin"), Is.False);
            Assert.That(SlotMigration.IsBattleBin("animations/database/battle/bin/x.bin\u00AD"), Is.False);
            Assert.That(SlotMigration.IsBattleBin("animations/database/battle/bin/x.bin\0"), Is.False);
        }

        [Test]
        public void Migrate_UnmappedSlot_ReportsAndChangesNothing()
        {
            var loose = SlotMigration.MigrateFile(@"animations\database\battle\bin\loose.bin", Bin("loose.bin", 2, 9), Insertion);
            var packed = SlotMigration.MigrateFile(@"animations\database\battle\bin\mine.animpack", AnimPack((Battle + "packed.bin", Bin("packed.bin", 9, 3))), Insertion);

            Assert.That(loose.Data, Is.Null);
            Assert.That(loose.Errors, Has.Count.EqualTo(1));
            Assert.That(loose.Errors[0], Does.Contain(@"animations\database\battle\bin\loose.bin").And.Contain("9"));
            Assert.That(packed.Data, Is.Null);
            Assert.That(packed.Errors, Has.Count.EqualTo(1));
            Assert.That(packed.Errors[0], Does.Contain(Battle + "packed.bin").And.Contain("9"));
        }

        [Test]
        public void MigrateAnimPack_CorruptBin_ReportsItByName()
        {
            var noise = new byte[10];
            new Random(1).NextBytes(noise);
            var input = AnimPack((Battle + "good.bin", Bin("good.bin", 2)), (Battle + "broken.bin", noise));

            FileResult? result = null;
            Assert.DoesNotThrow(() => result = SlotMigration.MigrateFile(@"animations\database\battle\bin\mine.animpack", input, Insertion));

            Assert.That(result!.Data, Is.Null);
            Assert.That(result.Errors, Has.Count.EqualTo(1));
            Assert.That(result.Errors[0], Does.Contain(Battle + "broken.bin"));
        }

        [Test]
        public void MigrateAnimPack_TwoEntriesOfOneName_IsRefused()
        {
            var input = AnimPack((Battle + "x.bin", Bin("x.bin", 2)), (Battle + "x.bin", Bin("x.bin", 0)));

            var result = SlotMigration.MigrateFile(@"animations\database\battle\bin\mine.animpack", input, Insertion);

            Assert.That(result.Data, Is.Null);
            Assert.That(result.Errors, Has.Count.EqualTo(1));
            Assert.That(result.Errors[0], Does.Contain("mine.animpack").And.Contain(Battle + "x.bin 2 times"));
        }

        [Test]
        public void MigrateFile_NotAnAnimPack_ReportsIt()
        {
            var animPack = SlotMigration.MigrateFile("broken.animpack", [1, 0, 0, 0, 5], Insertion);
            var other = SlotMigration.MigrateFile(@"animations\database\campaign\bin\x.bin", Bin("x.bin", 2), Insertion);

            Assert.That((animPack.Data, other.Data), Is.EqualTo(((byte[]?)null, (byte[]?)null)));
            Assert.That(animPack.Errors.Single(), Does.Contain("broken.animpack"));
            Assert.That(other.Errors.Single(), Does.Contain(@"animations\database\campaign\bin\x.bin"));
        }
    }
}
