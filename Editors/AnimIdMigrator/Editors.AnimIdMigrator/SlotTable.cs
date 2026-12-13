using Shared.Core.Games;
using System.IO;
using System.Text.RegularExpressions;
using Shared.GameFormats.AnimationPack;

namespace Editors.AnimIdMigrator
{
    public record SlotTable(string DisplayName, IReadOnlyDictionary<int, string> Names);

    public static class SlotTables
    {
        static readonly Regex SlotName = new("^[A-Z0-9_]+$");
        static readonly Regex CsvLine = new("^ *[0-9]+ *\t");

        public static IReadOnlyList<SlotTable> OldTables { get; } =
        [
            FromResource("7.0 table (RPFM)", "Warhammer3AnimationSlots_patch7.txt"),
            FromResource("4.0 table", "Warhammer3AnimationSlots_dlc24.txt"),
            FromResource("dlc23 list (AssetEditor)", "Warhammer3AnimationSlots_dlc23.txt"),
            FromResource("Launch list (AssetEditor)", "Warhammer3AnimationSlots.txt"),
        ];

        public static SlotTable Current { get; } = new("9.0 table (current)", AnimationSlots.For(Game.Warhammer3).Values.ToDictionary(x => x.Id, x => x.Value));

        static SlotTable FromResource(string displayName, string file)
        {
            var name = "Shared.GameFormats.Resources.AnimationSlots." + file;
            using var stream = typeof(AnimationSlots).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"Embedded resource '{name}' doesn't exist");
            using var reader = new StreamReader(stream);
            return Parse(displayName, reader.ReadToEnd());
        }

        public static SlotTable Parse(string displayName, string text)
        {
            var lines = text.TrimStart('\uFEFF').Split('\n').Select(x => x.TrimEnd('\r')).ToList();
            var last = lines.FindLastIndex(x => x.Trim().Length > 0);
            var csv = last >= 0 && lines.Where(x => x.Trim().Length > 0).All(CsvLine.IsMatch);
            var names = new Dictionary<int, string>();
            var seen = new HashSet<string>();
            for (var i = 0; i <= last; i++)
            {
                var line = lines[i];
                if (csv && line.Trim().Length == 0)
                    continue;
                var cells = line.Split('\t');
                var id = i;
                var name = csv ? cells.Skip(1).LastOrDefault(x => x.Trim().Length > 0)?.Trim() ?? "" : line.Trim();
                if ((csv && !int.TryParse(cells[0], out id)) || !SlotName.IsMatch(name))
                    throw new InvalidDataException($"{displayName}, line {i + 1}: \"{line}\" is not a slot name.");
                if (!seen.Add(name))
                    throw new InvalidDataException($"{displayName}, line {i + 1}: {name} is in the table twice.");
                if (!names.TryAdd(id, name))
                    throw new InvalidDataException($"{displayName}, line {i + 1}: slot {id} is in the table twice.");
            }
            if (names.Count == 0)
                throw new InvalidDataException($"{displayName} holds no slots.");
            return new SlotTable(displayName, names);
        }
    }
}
