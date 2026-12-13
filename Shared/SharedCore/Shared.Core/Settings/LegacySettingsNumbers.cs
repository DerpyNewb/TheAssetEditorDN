using System.Text.Json.Nodes;
using Shared.Core.Games;

namespace Shared.Core.Settings
{
    /// <summary>The fork saved the settings' enums as numbers until 2026-12, and its games in another order. The settings are read
    /// by name only now, so a number would reset them all: this writes those numbers as the names they meant.</summary>
    public static class LegacySettingsNumbers
    {
        // The fork's GameTypeEnum in its order, from Arena = 0, with Unknown = -1
        static readonly string[] s_oldGames = ["Arena", "Attila", "Empire", "Napoleon", "RomeRemastered", "Rome2", "Shogun2", "ThreeKingdoms",
            "ThronesOfBritannia", "Warhammer", "Warhammer2", "Warhammer3", "Troy", "Pharaoh"];

        public static string ToNames(string json)
        {
            if (JsonNode.Parse(json) is not JsonObject root)
                return json;

            var changed = false;
            void Name(JsonNode? node, string property, Func<int, string?> name)
            {
                if (node is JsonObject obj && obj[property] is JsonValue value && value.TryGetValue<int>(out var number) && name(number) is { } text)
                {
                    obj[property] = text;
                    changed = true;
                }
            }

            static string? OldGame(int number) => number == -1 ? nameof(Game.Unknown) : number >= 0 && number < s_oldGames.Length ? s_oldGames[number] : null;
            static Func<int, string?> Of<T>() where T : struct, Enum => number => Enum.IsDefined(typeof(T), number) ? Enum.GetName(typeof(T), number) : null;

            Name(root, nameof(ApplicationSettings.CurrentGame), OldGame);
            Name(root, nameof(ApplicationSettings.Theme), Of<ThemeType>());
            Name(root, nameof(ApplicationSettings.RenderEngineBackgroundColour), Of<BackgroundColour>());
            Name(root, nameof(ApplicationSettings.TextEditorBackgroundColour), Of<BackgroundColour>());
            Name(root[nameof(ApplicationSettings.KitbashSaveChoices)], nameof(KitbashSaveChoices.Game), OldGame);
            foreach (var entry in root[nameof(ApplicationSettings.GameDirectories)] as JsonArray ?? [])
                Name(entry, nameof(ApplicationSettings.GamePathPair.Game), OldGame);
            foreach (var entry in root[nameof(ApplicationSettings.RecentPackFiles)] as JsonArray ?? [])
                Name(entry, nameof(RecentPackFileInfo.ContainerType), Of<PackFileContainerType>());

            return changed ? root.ToJsonString() : json;
        }
    }
}
