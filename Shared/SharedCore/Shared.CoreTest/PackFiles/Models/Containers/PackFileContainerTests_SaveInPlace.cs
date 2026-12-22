using Shared.Core.Games;
using Moq;
using Shared.ByteParsing;
using Shared.Core.Misc;
using Shared.Core.PackFiles.ErrorHandling;
using Shared.Core.PackFiles.Models;
using Shared.Core.PackFiles.Models.Containers;
using Shared.Core.PackFiles.Models.FileSources;
using Shared.Core.PackFiles.Serialization;
using Shared.Core.PackFiles.Utility;
using Shared.Core.Services;
using Shared.Core.Settings;
using Shared.CoreTest.PackFiles.Utility;
using Test.TestingUtility.TestUtility;

namespace Shared.CoreTest.PackFiles.Models.Containers
{
    // A pack opened from disk and saved back over itself, the way Open Pack edits one: its unedited files are read out of the
    // very file the save replaces.
    internal class PackFileContainerTests_SaveInPlace
    {
        static readonly GameInformation Wh3 = GameInformationDatabase.GetGameById(Game.Warhammer3);
        string _dir = null!;
        string _path = null!;

        [SetUp]
        public void Setup()
        {
            _dir = Path.Combine(Path.GetTempPath(), "AE_SaveInPlace_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _path = Path.Combine(_dir, "karl.pack");
            File.Copy(PathHelper.GetDataFile("Karl_and_celestialgeneral.pack"), _path);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_dir, true);

        PackFileContainer Open()
        {
            var dialogs = new Mock<IStandardDialogs>();
            dialogs.Setup(d => d.ShowWaitCursor()).Returns(new Mock<IWaitCursor>().Object);
            var settings = new ApplicationSettingsService(Game.Warhammer3);
            var loader = new PackFileContainerLoader(settings, dialogs.Object, new LocalizationManager(), new InMemoryPackFileContainerCacheHelper(), new FolderSnapshotContainerFactory(settings));
            return (PackFileContainer)loader.CreateFromPackFile(PackFileContainerType.Normal, _path, false);
        }

        static Dictionary<string, byte[]> Contents(PackFileContainer pack) => pack.FileList.ToDictionary(x => x.Key, x => x.Value.DataSource.ReadData());

        [Test]
        public void SavedOverItselfTwice_EveryFileReadsBackAsItWas()
        {
            var pack = Open();
            var before = Contents(pack);

            pack.SaveToDisk(_path, Wh3);
            Assert.That(Contents(pack), Is.EqualTo(before));
            pack.SaveToDisk(_path, Wh3);
            Assert.That(Contents(pack), Is.EqualTo(before));
            Assert.That(Contents(Open()), Is.EqualTo(before));
        }

        [Test]
        public void AnEncryptedPackSavedOverItself_StaysEncrypted_WithTheEditInIt()
        {
            File.Copy(PathHelper.GetDataFile("EncryptionTests/pfh5_64_bit_keystream.pack"), _path, true);
            var pack = Open();
            Assert.That(pack.IsReadOnly, Is.False);
            var expected = Contents(pack);
            var edited = expected.Keys.First();
            expected[edited] = "Edited, and longer than one encrypted block"u8.ToArray();
            pack.FileList[edited].DataSource = new MemorySource(expected[edited]);

            pack.SaveToDisk(_path, Wh3);

            var reopened = Open();
            Assert.That(Contents(pack), Is.EqualTo(expected));
            Assert.That(Contents(reopened), Is.EqualTo(expected));
            Assert.That(reopened.FileList.Values.Select(x => ((PackedFileSource)x.DataSource).IsEncrypted), Is.All.True);
        }

        // The last file written cannot be read, so the save fails after every other file is already in the new pack.
        [Test]
        public void ASaveThatFailsPartway_LeavesThePackOnDiskAndTheEditorAsTheyWere()
        {
            var pack = Open();
            var before = Contents(pack);
            var bytes = File.ReadAllBytes(_path);
            pack.AddOrUpdateFile(@"zzzz\unreadable.bin", new PackFile("unreadable.bin", new UnreadableSource()));

            Assert.Catch<IOException>(() => pack.SaveToDisk(_path, Wh3));

            Assert.That(File.ReadAllBytes(_path), Is.EqualTo(bytes));
            Assert.That(File.Exists(_path + "_temp"), Is.False);
            Assert.That(before.Keys.ToDictionary(x => x, x => pack.FileList[x].DataSource.ReadData()), Is.EqualTo(before));
        }

        // Held open without delete sharing: the save writes and reads back the new pack, then cannot put it in place.
        [Test]
        public void ASaveThatCannotReplaceThePack_LeavesThePackOnDiskAndTheEditorAsTheyWere()
        {
            var pack = Open();
            var before = Contents(pack);
            var bytes = File.ReadAllBytes(_path);

            using (new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                Assert.Catch<Exception>(() => pack.SaveToDisk(_path, Wh3));

            Assert.That(File.ReadAllBytes(_path), Is.EqualTo(bytes));
            Assert.That(File.Exists(_path + "_temp"), Is.False);
            Assert.That(Contents(pack), Is.EqualTo(before));
        }

        [Test]
        public void APackRewrittenOnDiskAtTheSameSize_IsNotSavedOver()
        {
            var pack = Open();
            var bytes = File.ReadAllBytes(_path);
            bytes[^1] ^= 0xFF;
            File.WriteAllBytes(_path, bytes);
            File.SetLastWriteTimeUtc(_path, DateTime.UtcNow.AddHours(1));

            Assert.That(() => pack.SaveToDisk(_path, Wh3), Throws.InstanceOf<PackFileChangedOnDiskException>());
            Assert.That(File.ReadAllBytes(_path), Is.EqualTo(bytes));
        }

        sealed class UnreadableSource : IDataSource
        {
            public long Size => 10;
            public CompressionFormat CompressionFormat => CompressionFormat.None;
            public byte[] ReadData() => throw new IOException("unreadable");
            public byte[] PeekData(int size) => throw new IOException("unreadable");
            public ByteChunk ReadDataAsChunk() => throw new IOException("unreadable");
        }
    }
}
