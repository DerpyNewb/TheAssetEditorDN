using System.IO.Compression;
using Shared.Core.Services;

namespace Shared.CoreTest.Services
{
    public class UpdateInstallerTests
    {
        private string _root = "";

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "UpdateInstallerTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_root, true);

        private string Folder(string name, params (string Path, string Text)[] files)
        {
            var folder = Path.Combine(_root, name);
            foreach (var (path, text) in files)
            {
                var full = Path.Combine(folder, path);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, text);
            }
            Directory.CreateDirectory(folder);
            return folder;
        }

        private static Dictionary<string, string> Contents(string folder) =>
            Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
                .Select(x => Path.GetRelativePath(folder, x))
                .Where(x => !x.StartsWith(UpdateInstaller.BackupDirectoryName + Path.DirectorySeparatorChar))
                .ToDictionary(x => x, x => File.ReadAllText(Path.Combine(folder, x)));

        private string OldInstall() => Folder("install",
            ("AssetEditor.exe", "old exe"), ("AssetEditorUpdater.exe", "old updater"), ("gone.dll", "only in the old"),
            (Path.Combine("docs", "index.html"), "old docs"), (Path.Combine(UpdateInstaller.BackupDirectoryName, "stale.dll"), "the update before"));

        private string NewRelease() => Folder("staged",
            ("AssetEditor.exe", "new exe"), ("AssetEditorUpdater.exe", "new updater"), ("added.dll", "only in the new"),
            (Path.Combine("docs", "index.html"), "new docs"));

        [Test]
        public void Stage_FindsTheReleaseFolderInsideTheZip()
        {
            var release = Folder("release", (Path.Combine("AssetEditor", "AssetEditor.exe"), "exe"), (Path.Combine("AssetEditor", "AssetEditorUpdater.exe"), "updater"));
            var zip = Path.Combine(_root, "release.zip");
            ZipFile.CreateFromDirectory(release, zip);

            var staged = UpdateInstaller.Stage(zip, Path.Combine(_root, "staging"));

            Assert.That(staged, Is.EqualTo(Path.Combine(_root, "staging", "AssetEditor")));
            Assert.That(File.ReadAllText(Path.Combine(staged, "AssetEditorUpdater.exe")), Is.EqualTo("updater"));
        }

        [Test]
        public void Stage_RefusesAZipWithoutTheUpdater()
        {
            var release = Folder("release", (Path.Combine("AssetEditor", "AssetEditor.exe"), "exe"));
            var zip = Path.Combine(_root, "release.zip");
            ZipFile.CreateFromDirectory(release, zip);

            Assert.Throws<InvalidDataException>(() => UpdateInstaller.Stage(zip, Path.Combine(_root, "staging")));
        }

        [Test]
        public void Install_SwapsTheReleaseInAndKeepsTheOldFilesInTheBackup()
        {
            var install = OldInstall();
            var staged = NewRelease();
            var before = Contents(install);

            UpdateInstaller.Install(install, staged);

            Assert.That(Contents(install), Is.EqualTo(Contents(staged)));
            Assert.That(Contents(Path.Combine(install, UpdateInstaller.BackupDirectoryName)), Is.EqualTo(before), "the backup is this install, not the one before");
        }

        [TestCase("install", "gone.dll", Description = "fails while the old files are being moved out")]
        [TestCase("staged", @"docs\index.html", Description = "fails while the new files are being copied in")]
        public void Install_ThatFails_PutsTheOldFilesBack(string side, string lockedFile)
        {
            var install = OldInstall();
            var staged = NewRelease();
            var before = Contents(install);

            using (File.Open(Path.Combine(side == "install" ? install : staged, lockedFile), FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.Throws<IOException>(() => UpdateInstaller.Install(install, staged));

            Assert.That(Contents(install), Is.EqualTo(before));
        }
    }
}
