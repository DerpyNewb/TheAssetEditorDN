using GameWorld.Core.Rendering.Sky;

namespace Editors.KitbasherEditor.ChildEditors.PhotoStudio
{
    public class PhotoStuidoSettings
    {
        // Camera position
        public float CameraPositionX { get; set; }
        public float CameraPositionY { get; set; }
        public float CameraPositionZ { get; set; }

        public float CameraYaw { get; set; }
        public float CameraPitch { get; set; }
        public float CameraZoom { get; set; }

        // Camera look at
        public float CameraLookAtX { get; set; }
        public float CameraLookAtY { get; set; }
        public float CameraLookAtZ { get; set; }

        // Lighting
        public float LightIntensity { get; set; }
        public float LightColourX { get; set; }
        public float LightColourY { get; set; }
        public float LightColourZ { get; set; }

        // Not EnvLightRotationY: presets saved while that did nothing hold its old default of 20
        public float EnvironmentRotationY { get; set; }
        public float EnvironmentIntensity { get; set; } = 1;
        public float DirectLightIntensity { get; set; } = 1;
        public SkySource? Sky { get; set; }
        public bool ShowSky { get; set; } = true;
        public float DirectLightRotationX { get; set; }
        public float DirectLightRotationY { get; set; }
    }
}
