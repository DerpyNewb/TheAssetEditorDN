using Editors.KitbasherEditor.Services.SceneSaving;
using Editors.KitbasherEditor.Services.SceneSaving.Lod;
using Shared.Core.Games;

namespace Editors.KitbasherEditor.Services
{
    /// <summary>Kitbash's section of ApplicationSettings.json. The save dialog's other choices are kept in
    /// <see cref="Shared.Core.Settings.KitbashSaveChoices"/>.</summary>
    public class KitbashSettings
    {
        /// <summary>The LOD grid last saved with, per game, used for the next model in place of the generated defaults.</summary>
        public List<RememberedLodSetup> LodSetupPerGame { get; set; } = [];

        /// <summary>The game's remembered LOD setup, or null when there is none or it can't be used.</summary>
        public RememberedLodSetup? GetLodSetup(Game game)
        {
            var setup = LodSetupPerGame.FirstOrDefault(x => x.Game == game);
            return setup?.IsUsable() == true ? setup : null;
        }

        public void RememberLodSetup(GeometrySaveSettings saveSettings, Game game)
        {
            ForgetLodSetup(game);
            LodSetupPerGame.Add(RememberedLodSetup.FromSettings(saveSettings, game));
        }

        public void ForgetLodSetup(Game game) => LodSetupPerGame.RemoveAll(x => x.Game == game);
    }
}
