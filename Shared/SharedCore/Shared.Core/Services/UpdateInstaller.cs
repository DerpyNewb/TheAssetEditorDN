using System.IO.Compression;

namespace Shared.Core.Services
{
    /// <summary>
    /// Compiled into AssetEditorUpdater as well: the app unpacks the release, and the updater from that release swaps it in once
    /// the app has closed.
    /// </summary>
    public static class UpdateInstaller
    {
        public const string AssetEditorExe = "AssetEditor.exe";
        public const string UpdaterExe = "AssetEditorUpdater.exe";
        public const string BackupDirectoryName = "UpdateBackup";
        public const string InstallArgument = "--install";

        public static string Stage(string zipPath, string stagingDirectory)
        {
            if (Directory.Exists(stagingDirectory))
                Directory.Delete(stagingDirectory, true);
            ZipFile.ExtractToDirectory(zipPath, stagingDirectory);

            foreach (var candidate in new[] { Path.Combine(stagingDirectory, "AssetEditor"), stagingDirectory })
            {
                if (File.Exists(Path.Combine(candidate, AssetEditorExe)) && File.Exists(Path.Combine(candidate, UpdaterExe)))
                    return candidate;
            }

            throw new InvalidDataException($"{Path.GetFileName(zipPath)} does not contain {AssetEditorExe} and {UpdaterExe}.");
        }

        public static void Install(string installDirectory, string stagedDirectory)
        {
            var backupDirectory = Path.Combine(installDirectory, BackupDirectoryName);
            if (Directory.Exists(backupDirectory))
                Directory.Delete(backupDirectory, true);
            Directory.CreateDirectory(backupDirectory);

            var moved = new List<string>();
            var copied = new List<string>();
            try
            {
                foreach (var entry in Directory.GetFileSystemEntries(installDirectory))
                {
                    var name = Path.GetFileName(entry);
                    if (name == BackupDirectoryName)
                        continue;
                    Move(entry, Path.Combine(backupDirectory, name));
                    moved.Add(name);
                }

                foreach (var entry in Directory.GetFileSystemEntries(stagedDirectory))
                {
                    var name = Path.GetFileName(entry);
                    copied.Add(name);
                    Copy(entry, Path.Combine(installDirectory, name));
                }
            }
            catch (Exception exception)
            {
                try
                {
                    foreach (var name in copied)
                        Delete(Path.Combine(installDirectory, name));
                    foreach (var name in moved)
                        Move(Path.Combine(backupDirectory, name), Path.Combine(installDirectory, name));
                }
                catch (Exception restoreException)
                {
                    throw new IOException($"{exception.Message} Putting the old files back failed as well ({restoreException.Message}), so they are still in {backupDirectory}.", exception);
                }

                throw new IOException($"{exception.Message} The old files were put back.", exception);
            }
        }

        private static void Move(string source, string destination)
        {
            if (Directory.Exists(source))
                Directory.Move(source, destination);
            else
                File.Move(source, destination);
        }

        private static void Copy(string source, string destination)
        {
            if (File.Exists(source))
            {
                File.Copy(source, destination, true);
                return;
            }

            Directory.CreateDirectory(destination);
            foreach (var entry in Directory.GetFileSystemEntries(source))
                Copy(entry, Path.Combine(destination, Path.GetFileName(entry)));
        }

        private static void Delete(string path)
        {
            if (Directory.Exists(path))
                Directory.Delete(path, true);
            else if (File.Exists(path))
                File.Delete(path);
        }
    }
}
