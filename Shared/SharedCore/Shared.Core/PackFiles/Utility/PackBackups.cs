using Shared.Core.Games;
using System.Globalization;
using System.Text.RegularExpressions;
using Shared.Core.Misc;
using Shared.Core.PackFiles.Models;
using Shared.Core.PackFiles.Models.Containers;
using Shared.Core.PackFiles.Serialization;
using Shared.Core.Services;
using Shared.Core.Settings;

namespace Shared.Core.PackFiles.Utility
{
    /// <summary>Copies of a pack kept in the backup folder, never beside the pack: the game loads every .pack in its data folder.
    /// One is taken before each save over a pack, and the autosaves of a .pack edited in place go here too. Named
    /// <c>name.kind.yyyyMMdd-HHmmss-fff.pack</c>; past <see cref="ApplicationSettings.BackupsKept"/> for a pack, the oldest go.</summary>
    public static partial class PackBackups
    {
        public const string BeforeSave = "beforesave";
        public const string Autosave = "autosave";
        const string Stamp = "yyyyMMdd-HHmmss-fff";

        public static string Folder(ApplicationSettings settings) =>
            string.IsNullOrWhiteSpace(settings.BackupFolder) ? DirectoryHelper.BackupDirectory : settings.BackupFolder;

        /// <summary>The pack as it is on disk, before a save replaces it. Null when nothing is there yet.</summary>
        public static string? CopyBeforeSave(string packPath, ApplicationSettings settings)
        {
            if (!File.Exists(packPath))
                return null;

            var target = NewPath(packPath, BeforeSave, settings);
            File.Copy(packPath, target);
            Prune(packPath, settings);
            return target;
        }

        /// <summary>The pack as it is in the editor, read back before it counts. Only a .pack edited in place: a project writes
        /// each file to its folder as it is saved, so nothing of it lives only in memory. Null for anything else.</summary>
        public static string? WriteAutosave(IPackFileContainer container, ApplicationSettings settings, GameInformation game)
        {
            if (container is not PackFileContainer pack || pack.IsReadOnly)
                return null;

            var packPath = pack.SystemFilePath ?? pack.Name;
            var target = NewPath(packPath, Autosave, settings);
            try
            {
                // The writer reads the new index back before it returns. Its source updates are not applied: the editor's files
                // keep reading from the pack they came from, not from the autosave.
                using (var stream = new FileStream(target, FileMode.CreateNew))
                using (var writer = new BinaryWriter(stream))
                    PackFileSerializerWriter.SaveToByteArray(target, pack, writer, game);
            }
            catch
            {
                File.Delete(target);
                throw;
            }

            Prune(packPath, settings);
            return target;
        }

        /// <summary>This pack's backups, newest first.</summary>
        public static List<string> List(string packPath, ApplicationSettings settings)
        {
            var folder = Folder(settings);
            if (!Directory.Exists(folder))
                return [];

            var name = Path.GetFileNameWithoutExtension(packPath);
            return Directory.GetFiles(folder, name + ".*.pack")
                .Select(x => (Path: x, Match: BackupName().Match(Path.GetFileName(x))))
                .Where(x => x.Match.Success && string.Equals(x.Match.Groups["name"].Value, name, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => DateTime.ParseExact(x.Match.Groups["stamp"].Value, Stamp, CultureInfo.InvariantCulture))
                .Select(x => x.Path)
                .ToList();
        }

        /// <summary>
        /// Puts a backup back over its pack. The pack as it is on disk is backed up first, so a restore can itself be taken back;
        /// the backup is copied aside before that, because making room for the new one can delete the oldest, which may be it.
        /// The copy aside is beside the pack and swapped in whole, as a save is, so a failure leaves the pack as it was. A pack
        /// that is gone is written new.
        /// </summary>
        public static void Restore(string backupPath, string packPath, ApplicationSettings settings)
        {
            var aside = packPath + ".restoring";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(packPath))!);
                File.Copy(backupPath, aside, true);
                CopyBeforeSave(packPath, settings);
                if (File.Exists(packPath))
                    File.Replace(aside, packPath, null);
                else
                    File.Move(aside, packPath);
            }
            finally
            {
                File.Delete(aside);
            }
        }

        /// <summary>When a backup was taken and which kind it is, from its name.</summary>
        public static (DateTime Taken, string Kind) Describe(string backupPath)
        {
            var match = BackupName().Match(Path.GetFileName(backupPath));
            return (DateTime.ParseExact(match.Groups["stamp"].Value, Stamp, CultureInfo.InvariantCulture), match.Groups["kind"].Value.ToLowerInvariant());
        }

        static void Prune(string packPath, ApplicationSettings settings)
        {
            foreach (var old in List(packPath, settings).Skip(Math.Max(1, settings.BackupsKept)))
                File.Delete(old);
        }

        /// <summary>Each pack with backups in the folder, at the path it was last backed up from, so File > Restore Backup still
        /// offers it once it has left the recent files.</summary>
        public static List<string> Packs(ApplicationSettings settings)
        {
            var folder = Folder(settings);
            if (!Directory.Exists(folder))
                return [];

            return Directory.GetFiles(folder, "*" + SourceSuffix)
                .Select(File.ReadAllText)
                .Where(x => Path.IsPathRooted(x) && List(x, settings).Count != 0)
                .ToList();
        }

        // A backup's name holds only its pack's name, so where the pack lives is kept beside it
        const string SourceSuffix = ".source.txt";

        static string NewPath(string packPath, string kind, ApplicationSettings settings)
        {
            var folder = Folder(settings);
            Directory.CreateDirectory(folder);
            if (Path.IsPathRooted(packPath))
                File.WriteAllText(Path.Combine(folder, Path.GetFileNameWithoutExtension(packPath) + SourceSuffix), Path.GetFullPath(packPath));
            return Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(packPath)}.{kind}.{DateTime.Now.ToString(Stamp, CultureInfo.InvariantCulture)}.pack");
        }

        [GeneratedRegex(@"^(?<name>.+)\.(?<kind>beforesave|autosave)\.(?<stamp>\d{8}-\d{6}-\d{3})\.pack$", RegexOptions.IgnoreCase)]
        private static partial Regex BackupName();
    }
}
