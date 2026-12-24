using Microsoft.Xna.Framework;

namespace GameWorld.Core.Components.Rendering
{
    public class SceneRenderParametersStore
    {
        public float EnvLightRotationDegrees_Y { get; set; }
        public float DirLightRotationDegrees_X { get; set; } = 0;
        public float DirLightRotationDegrees_Y { get; set; } = 0;
        public float LightIntensityMult { get; set; } = 1;
        public float DirectLightIntensity { get; set => field = Math.Max(0, value); } = 1;
        public float EnvironmentIntensity { get; set => field = Math.Max(0, value); } = 1;
        public bool ShowSky { get; set; } = true;
        public Vector3 LightColour { get; set; } = Color.White.ToVector3();

        public Vector3 FactionColour0 { get; set; } = Color.Red.ToVector3();
        public Vector3 FactionColour1 { get; set; } = Color.Blue.ToVector3();
        public Vector3 FactionColour2 { get; set; } = Color.White.ToVector3();
    }
}
