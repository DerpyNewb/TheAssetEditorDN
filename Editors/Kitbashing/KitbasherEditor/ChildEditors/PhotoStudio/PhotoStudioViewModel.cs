using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameWorld.Core.Components.Rendering;
using Microsoft.Win32;
using Microsoft.Xna.Framework;
using Shared.Core.Misc;
using Shared.Core.Services;
using Shared.Ui.BaseDialogs.ColourPickerButton;
using Shared.Ui.BaseDialogs.MathViews;
using Shared.Ui.BaseDialogs.StandardDialog;

namespace Editors.KitbasherEditor.ChildEditors.PhotoStudio
{
    public partial class PhotoStudioViewModel : ObservableObject
    {
        private readonly RenderEngineComponent _renderEngineComponent;
        private readonly SceneRenderParametersStore _sceneRenderParameterStore;
        private readonly ArcBallCamera _arcBallCamera;
        private readonly IStandardDialogs _standardDialogs;
        [ObservableProperty] Vector3ViewModel _cameraPosition = new Vector3ViewModel(Vector3.Zero);
        [ObservableProperty] float _cameraYaw;
        [ObservableProperty] float _cameraPitch;
        [ObservableProperty] float _cameraZoom;
        [ObservableProperty] Vector3ViewModel _cameraLookAt = new Vector3ViewModel(Vector3.Zero);

        [ObservableProperty] float _lightIntensity;
        [ObservableProperty] ColourPickerViewModel _lightColour = new ColourPickerViewModel(Vector3.Zero);
        [ObservableProperty] float _envLightRotationY;
        [ObservableProperty] float _directLightRotationX;
        [ObservableProperty] float _directLightRotationY;
        [ObservableProperty] bool _doubleImageResolution = true;

        bool _allowUpdates = false;
     

        public PhotoStudioViewModel(RenderEngineComponent renderEngineComponent, SceneRenderParametersStore sceneRenderParameterStore, ArcBallCamera arcBallCamera, IStandardDialogs standardDialogs)
        {
            _renderEngineComponent = renderEngineComponent;
            _sceneRenderParameterStore = sceneRenderParameterStore;
            _arcBallCamera = arcBallCamera;
            _standardDialogs = standardDialogs;

            // Camera
            CameraPosition = new Vector3ViewModel(arcBallCamera.Position, OnCamerVectorChanged);
            CameraLookAt = new Vector3ViewModel(arcBallCamera.LookAt, OnCamerVectorChanged);
            RefreshCameraValues();

            // Lighting
            ReadLight();

            _allowUpdates = true;
        }

        void OnCamerVectorChanged(Vector3 _) => UpdateCamera();
        void OnLightVectorChanged(Vector3 _) => SetLight(x => x.LightColour = LightColour.SelectedColour);
        partial void OnCameraPitchChanged(float value) => UpdateCamera();
        partial void OnCameraYawChanged(float value) => UpdateCamera();
        partial void OnCameraZoomChanged(float value) => UpdateCamera();
        partial void OnLightIntensityChanged(float value) => SetLight(x => x.LightIntensityMult = value);
        partial void OnEnvLightRotationYChanged(float value) => SetLight(x => x.EnvLightRotationDegrees_Y = value);
        partial void OnDirectLightRotationXChanged(float value) => SetLight(x => x.DirLightRotationDegrees_X = value);
        partial void OnDirectLightRotationYChanged(float value) => SetLight(x => x.DirLightRotationDegrees_Y = value);

        void SetLight(Action<SceneRenderParametersStore> set)
        {
            if (_allowUpdates)
                set(_sceneRenderParameterStore);
        }

        void UpdateCamera()
        {
            if (_allowUpdates == false)
                return;

            _arcBallCamera.Position = CameraPosition.GetAsVector3();
            _arcBallCamera.Yaw = CameraYaw;
            _arcBallCamera.Pitch = CameraPitch;
            _arcBallCamera.Zoom = CameraZoom;
            _arcBallCamera.LookAt = CameraLookAt.GetAsVector3();
        }

        [RelayCommand]
        private void RefreshCameraValues()
        {
            _allowUpdates = false;
            CameraPosition.Set(_arcBallCamera.Position);
            CameraYaw = _arcBallCamera.Yaw;
            CameraPitch = _arcBallCamera.Pitch;
            CameraZoom = _arcBallCamera.Zoom;
            CameraLookAt.Set(_arcBallCamera.LookAt);
            _allowUpdates = true;
        }

        internal PhotoStuidoSettings GetSettings()
        {
            var camPos = CameraPosition.GetAsVector3();
            var camLook = CameraLookAt.GetAsVector3();
            var light = _sceneRenderParameterStore;

            return new PhotoStuidoSettings
            {
                CameraPositionX = camPos.X,
                CameraPositionY = camPos.Y,
                CameraPositionZ = camPos.Z,
                CameraYaw = CameraYaw,
                CameraPitch = CameraPitch,
                CameraZoom = CameraZoom,
                CameraLookAtX = camLook.X,
                CameraLookAtY = camLook.Y,
                CameraLookAtZ = camLook.Z,
                LightIntensity = light.LightIntensityMult,
                LightColourX = light.LightColour.X,
                LightColourY = light.LightColour.Y,
                LightColourZ = light.LightColour.Z,
                EnvironmentRotationY = light.EnvLightRotationDegrees_Y,
                EnvironmentIntensity = light.EnvironmentIntensity,
                DirectLightIntensity = light.DirectLightIntensity,
                Sky = _renderEngineComponent.Sky,
                ShowSky = light.ShowSky,
                DirectLightRotationX = light.DirLightRotationDegrees_X,
                DirectLightRotationY = light.DirLightRotationDegrees_Y,
            };
        }

        [RelayCommand]
        private void SaveSettings()
        {
            var dlg = new SaveFileDialog()
            {
                Filter = "Json files (*.json)|*.json|All files (*.*)|*.*",
                DefaultExt = "json",
                FileName = "PhotoStudioSettings.json"
            };

            var result = dlg.ShowDialog();
            if (result != true)
                return;

            var json = JsonSerializer.Serialize(GetSettings(), new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(dlg.FileName, json);
        }

        [RelayCommand]
        private void ImportSettings()
        {
            var dlg = new OpenFileDialog()
            {
                Filter = "Json files (*.json)|*.json|All files (*.*)|*.*",
                Multiselect = false
            };

            var result = dlg.ShowDialog();
            if (result != true || string.IsNullOrEmpty(dlg.FileName))
                return;

            try
            {
                var json = File.ReadAllText(dlg.FileName);
                var settings = JsonSerializer.Deserialize<PhotoStuidoSettings>(json);
                if (settings == null)
                    return;

                Apply(settings);
            }
            catch(Exception ex)
            {
                _standardDialogs.ShowExceptionWindow(ex);
            }
        }

        internal void Apply(PhotoStuidoSettings settings)
        {
            CameraPosition.Set(settings.CameraPositionX, settings.CameraPositionY, settings.CameraPositionZ);
            CameraYaw = settings.CameraYaw;
            CameraPitch = settings.CameraPitch;
            CameraZoom = settings.CameraZoom;
            CameraLookAt.Set(settings.CameraLookAtX, settings.CameraLookAtY, settings.CameraLookAtZ);
            UpdateCamera();

            var light = _sceneRenderParameterStore;
            light.LightColour = new Vector3(settings.LightColourX, settings.LightColourY, settings.LightColourZ);
            light.LightIntensityMult = settings.LightIntensity;
            light.EnvLightRotationDegrees_Y = settings.EnvironmentRotationY;
            light.EnvironmentIntensity = settings.EnvironmentIntensity;
            light.DirectLightIntensity = settings.DirectLightIntensity;
            light.ShowSky = settings.ShowSky;
            light.DirLightRotationDegrees_X = settings.DirectLightRotationX;
            light.DirLightRotationDegrees_Y = settings.DirectLightRotationY;
            ReadLight();

            if (settings.Sky == _renderEngineComponent.Sky)
                return;
            // Opening a file on another computer signs in to it, which a setup someone shared must not do by itself
            if (settings.Sky is { FromDisk: true } sky && new Uri(sky.Path).IsUnc)
                throw new InvalidDataException($"This setup's sky is on another computer: {sky.Path}. Open it in the render settings to use it.");
            _renderEngineComponent.SetSky(settings.Sky);
        }

        void ReadLight()
        {
            LightColour = new ColourPickerViewModel(_sceneRenderParameterStore.LightColour, OnLightVectorChanged);
            LightIntensity = _sceneRenderParameterStore.LightIntensityMult;
            EnvLightRotationY = _sceneRenderParameterStore.EnvLightRotationDegrees_Y;
            DirectLightRotationX = _sceneRenderParameterStore.DirLightRotationDegrees_X;
            DirectLightRotationY = _sceneRenderParameterStore.DirLightRotationDegrees_Y;
        }

        [RelayCommand]
        private void TakeScreenshot()
        {
            var imageScale = 1.0f;
            if (DoubleImageResolution)
                imageScale = 2.0f;

            var outputFolder = Path.Combine(DirectoryHelper.ApplicationDirectory, "PhotoStudio", "Screenshots");
            _renderEngineComponent.SaveNextFrame(new SaveRenderImageSettings("Screenshot", true, false, imageScale, outputFolder));
        }
    }
}
