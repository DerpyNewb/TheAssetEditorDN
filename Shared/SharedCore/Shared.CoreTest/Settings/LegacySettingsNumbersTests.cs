using System.Text.Json;
using Shared.Core.Games;
using Shared.Core.Settings;

namespace Shared.CoreTest.Settings
{
    // The fork's settings file before 2026-12: every enum a number, and its games numbered in another order
    public class LegacySettingsNumbersTests
    {
        [Test]
        public void TheForksNumberedSettings_LoadAsTheNamesTheyMeant()
        {
            var folder = Directory.CreateTempSubdirectory("legacy_settings").FullName;
            var pack = Path.Combine(folder, "mod.pack");
            File.WriteAllBytes(pack, []);
            try
            {
                var games = new[] { 1, 13, 5, 7, 12, 9, 10, 11 }.Select(x => $"{{\"Game\":{x},\"Path\":\"\"}}");
                var json = "{\"CurrentGame\":11,\"Theme\":2,\"RenderEngineBackgroundColour\":4,\"TextEditorBackgroundColour\":3," +
                    $"\"GameDirectories\":[{string.Join(",", games)}]," +
                    $"\"RecentPackFiles\":[{{\"Path\":{JsonSerializer.Serialize(pack)},\"ContainerType\":1,\"IsReadOnly\":false}}," +
                    $"{{\"Path\":{JsonSerializer.Serialize(folder)},\"ContainerType\":2,\"IsReadOnly\":true}}]," +
                    "\"KitbashSaveChoices\":{\"Game\":11,\"GeometryStrategy\":\"\",\"MaterialStrategy\":\"\",\"LodStrategy\":\"\",\"OnlySaveVisible\":true,\"DisplayDialogOnNextSave\":false}}";

                var service = new ApplicationSettingsService();
                service.LoadFromJson(json);
                var settings = service.CurrentSettings;

                Assert.Multiple(() =>
                {
                    Assert.That(settings.CurrentGame, Is.EqualTo(Game.Warhammer3));
                    Assert.That(settings.Theme, Is.EqualTo(ThemeType.AmoledTheme));
                    Assert.That(settings.RenderEngineBackgroundColour, Is.EqualTo(BackgroundColour.Charcoal));
                    Assert.That(settings.TextEditorBackgroundColour, Is.EqualTo(BackgroundColour.Black));
                    Assert.That(settings.GameDirectories.Select(x => x.Game), Is.EqualTo(new[]
                    {
                        Game.Attila, Game.Pharaoh, Game.Rome2, Game.ThreeKingdoms, Game.Troy, Game.Warhammer, Game.Warhammer2, Game.Warhammer3,
                    }));
                    Assert.That(settings.RecentPackFiles.Select(x => x.ContainerType), Is.EqualTo(new[] { PackFileContainerType.Normal, PackFileContainerType.SystemFolder }));
                    Assert.That(settings.KitbashSaveChoices!.Game, Is.EqualTo(Game.Warhammer3));
                });

                using var saved = JsonDocument.Parse(service.ToJson());
                Assert.That(saved.RootElement.GetProperty("CurrentGame").GetString(), Is.EqualTo("Warhammer3"), "saved back by name");
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Test]
        public void SettingsSavedByName_AreLeftAlone()
        {
            const string json = "{\"CurrentGame\":\"Pharaoh\",\"Theme\":\"LightTheme\"}";
            Assert.That(LegacySettingsNumbers.ToNames(json), Is.SameAs(json));
        }

        [Test]
        public void ANumberNoValueHas_IsLeftForTheReaderToRefuse()
        {
            Assert.That(LegacySettingsNumbers.ToNames("{\"Theme\":9}"), Is.EqualTo("{\"Theme\":9}"));
            Assert.That(() => new ApplicationSettingsService().LoadFromJson("{\"Theme\":9}"), Throws.InstanceOf<JsonException>());
        }
    }
}
