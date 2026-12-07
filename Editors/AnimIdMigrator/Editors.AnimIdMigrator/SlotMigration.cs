using System.IO;
using Editors.Shared.Core.Common;
using Shared.GameFormats.AnimationPack.AnimPackFileTypes.Wh3;

namespace Editors.AnimIdMigrator
{
    public record MovedRow(string Entry, int OldId, int NewId, string SlotName);

    public record BinResult(byte[]? Data, IReadOnlyList<MovedRow> Moved, IReadOnlyList<string> Errors);

    public record FileResult(string PackPath, byte[]? Data, IReadOnlyList<MovedRow> Moved, IReadOnlyList<string> Errors);

    public static class SlotMigration
    {
        public static IReadOnlyDictionary<int, int> Map(SlotTable old, SlotTable current)
        {
            var byName = current.Names.ToDictionary(x => x.Value, x => x.Key);
            return old.Names.Where(x => byName.ContainsKey(x.Value)).ToDictionary(x => x.Key, x => byName[x.Value]);
        }

        public static bool IsBattleBin(string path)
        {
            var normalised = path.Replace('\\', '/').ToLowerInvariant();
            return normalised.StartsWith("animations/database/battle/bin/", StringComparison.Ordinal) && normalised.EndsWith(".bin", StringComparison.Ordinal);
        }

        static (byte[]? Data, string? Error) Write(string path, AnimationBinWh3 table)
        {
            try
            {
                return (table.ToByteArray(), null);
            }
            catch (Exception e)
            {
                return (null, $"{path} could not be written back: {e.Message}");
            }
        }

        public static BinResult MigrateBin(string path, byte[] data, IReadOnlyDictionary<int, int> map)
        {
            AnimationBinWh3 table;
            try
            {
                table = new AnimationBinWh3(path, data);
            }
            catch (Exception e)
            {
                return new BinResult(null, [], [$"{path} does not read as a battle animation table: {e.Message}"]);
            }
            if (table.TableVersion != 4)
                return new BinResult(null, [], [$"{path} is a version {table.TableVersion} table, not a Warhammer III one."]);
            var (rewritten, writeError) = Write(path, table);
            if (writeError != null)
                return new BinResult(null, [], [writeError]);
            if (!rewritten.AsSpan().SequenceEqual(data))
                return new BinResult(null, [], [$"{path} does not write back as it was read, so it cannot be changed safely."]);

            var moved = new List<MovedRow>();
            var errors = new List<string>();
            foreach (var row in table.AnimationTableEntries)
            {
                var from = (int)row.AnimationId;
                if (row.AnimationId > int.MaxValue || !map.TryGetValue(from, out var to))
                    errors.Add($"{path}: slot {row.AnimationId} has no name in the old table, or its name is not in the current one.");
                else if (to != from)
                {
                    moved.Add(new MovedRow(path, from, to, SlotTables.Current.Names.GetValueOrDefault(to, "")));
                    row.AnimationId = (uint)to;
                }
            }
            if (errors.Count > 0)
                return new BinResult(null, moved, errors);
            if (moved.Count == 0)
                return new BinResult(data, moved, errors);
            var (migrated, migrateError) = Write(path, table);
            return migrateError != null ? new BinResult(null, moved, [migrateError]) : new BinResult(migrated, moved, errors);
        }

        public static FileResult MigrateFile(string packPath, byte[] data, IReadOnlyDictionary<int, int> map)
        {
            if (!packPath.EndsWith(".animpack", StringComparison.OrdinalIgnoreCase))
            {
                if (!IsBattleBin(packPath))
                    return new FileResult(packPath, null, [], [$"{packPath} is neither a battle animation table nor an animpack."]);
                var bin = MigrateBin(packPath, data, map);
                return new FileResult(packPath, bin.Data, bin.Moved, bin.Errors);
            }

            List<(string Name, byte[] Data)> entries;
            try
            {
                entries = AnimTableEdits.ReadEntries(data).ToList();
            }
            catch (Exception e)
            {
                return new FileResult(packPath, null, [], [$"{packPath} does not read as an animpack: {e.Message}"]);
            }

            var moved = new List<MovedRow>();
            var errors = new List<string>();
            var changed = new List<(string Name, byte[] Data)>();
            foreach (var group in entries.Where(x => IsBattleBin(x.Name)).GroupBy(x => x.Name))
            {
                if (group.Count() > 1)
                {
                    errors.Add($"{packPath} holds the battle table {group.Key} {group.Count()} times, so it is not clear which copy to move. Nothing in this animpack is changed. Remove the extra copies, then scan again.");
                    continue;
                }
                var (name, bytes) = group.Single();
                var bin = MigrateBin(name, bytes, map);
                moved.AddRange(bin.Moved);
                errors.AddRange(bin.Errors);
                if (bin.Data != null && !ReferenceEquals(bin.Data, bytes))
                    changed.Add((name, bin.Data));
            }
            if (errors.Count > 0)
                return new FileResult(packPath, null, moved, errors);

            var current = data;
            try
            {
                foreach (var (name, bytes) in changed)
                {
                    var next = AnimTableEdits.Splice(current, name, bytes);
                    AnimTableEdits.Verify(current, next, name, bytes);
                    current = next;
                }
            }
            catch (Exception e)
            {
                return new FileResult(packPath, null, moved, [$"{packPath}: {e.Message}"]);
            }
            return new FileResult(packPath, current, moved, []);
        }
    }
}
