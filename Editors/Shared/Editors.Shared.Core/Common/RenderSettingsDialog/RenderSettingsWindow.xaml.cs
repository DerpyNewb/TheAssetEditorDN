using System.Windows;
using GameWorld.Core.Components.Grid;
using GameWorld.Core.Components.Rendering;
using GameWorld.Core.Rendering.Sky;
using Microsoft.Win32;
using Microsoft.Xna.Framework;
using Shared.Ui.BaseDialogs.ColourPickerButton;
using Shared.Ui.Common;

namespace Editors.Shared.Core.Common.RenderSettingsDialog
{
    public partial class RenderSettingsWindow : Window
    {
        private readonly RenderEngineComponent _renderEngineComponent;
        private readonly SceneRenderParametersStore _sceneRenderParameterStore;
        private readonly GridComponent _gridComponent;
        private readonly RenderSettingsModel _model;

        public RenderSettingsWindow(RenderEngineComponent renderEngineComponent, SceneRenderParametersStore sceneRenderParameterStore, GridComponent gridComponent)
        {
            _renderEngineComponent = renderEngineComponent;
            _sceneRenderParameterStore = sceneRenderParameterStore;
            _gridComponent = gridComponent;
            _model = new RenderSettingsModel()
            {
                GridColour = new ColourPickerViewModel(default, ColourChanged),
                LightColour = new ColourPickerViewModel(default, ColourChanged),
                FactionColour0 = new ColourPickerViewModel(default, ColourChanged),
                FactionColour1 = new ColourPickerViewModel(default, ColourChanged),
                FactionColour2 = new ColourPickerViewModel(default, ColourChanged)
            };
            _model.Environments.Add(new EnvironmentChoice(LocExtension.GetText("KitbashTool.RenderSettings.BuiltInEnvironment"), null));
            ReadScene();

            DataContext = _model;
            InitializeComponent();
            // Not set in the XAML: its generated code would name this class from "Editors.", which the Editors.Shared.Core.Editors namespace hides
            ContentRendered += Window_OnContentRendered;
            Activated += (_, _) => ReadScene();
            Deactivated += (_, _) => WpfHelpers.CommitFocusedTextBox(this);
            renderEngineComponent.Disposed += Close;
            Closed += (_, _) => renderEngineComponent.Disposed -= Close;
        }

        public static void Open(Window owner, RenderEngineComponent renderEngineComponent, SceneRenderParametersStore sceneRenderParameterStore, GridComponent gridComponent)
        {
            var window = owner.OwnedWindows.OfType<RenderSettingsWindow>().FirstOrDefault(x => x._renderEngineComponent == renderEngineComponent);
            if (window == null)
            {
                new RenderSettingsWindow(renderEngineComponent, sceneRenderParameterStore, gridComponent) { Owner = owner }.Show();
                return;
            }
            window.WindowState = WindowState.Normal;
            window.Activate();
        }

        private void ReadScene()
        {
            _model.PropertyChanged -= OnModelChanged;

            _model.UseBackfaceCulling = _renderEngineComponent.BackfaceCulling;
            _model.UseBigSceneCulling = _renderEngineComponent.LargeSceneCulling;

            _model.ShowGrid = _gridComponent.ShowGrid;
            _model.GridColour.Show(_gridComponent.GridColur);

            _model.LightIntensity = _sceneRenderParameterStore.LightIntensityMult;
            _model.LightColour.Show(_sceneRenderParameterStore.LightColour);

            _model.EnvLightRotationY = _sceneRenderParameterStore.EnvLightRotationDegrees_Y;
            _model.DirectLightRotationX = _sceneRenderParameterStore.DirLightRotationDegrees_X;
            _model.DirectLightRotationY = _sceneRenderParameterStore.DirLightRotationDegrees_Y;
            _model.DirectLightIntensity = _sceneRenderParameterStore.DirectLightIntensity;
            _model.ShowSky = _sceneRenderParameterStore.ShowSky;
            _model.EnvironmentIntensity = _sceneRenderParameterStore.EnvironmentIntensity;

            _model.FactionColour0.Show(_sceneRenderParameterStore.FactionColour0);
            _model.FactionColour1.Show(_sceneRenderParameterStore.FactionColour1);
            _model.FactionColour2.Show(_sceneRenderParameterStore.FactionColour2);

            _model.Environment = ChoiceOf(_renderEngineComponent.Sky);

            _model.PropertyChanged += OnModelChanged;
        }

        private EnvironmentChoice ChoiceOf(SkySource? sky)
        {
            var choice = _model.Environments.FirstOrDefault(x => x.Sky == sky);
            if (choice == null)
            {
                choice = new EnvironmentChoice(sky!.Name, sky);
                _model.Environments.Insert(1, choice);
            }
            return choice;
        }

        private async void Window_OnContentRendered(object sender, EventArgs e)
        {
            InvalidateVisual();
            await ListSkies();
        }

        internal async Task ListSkies()
        {
            var skies = await Task.Run(_renderEngineComponent.FindSkies);
            var current = _renderEngineComponent.Sky;
            var at = current is { FromDisk: true } ? 2 : 1;
            foreach (var sky in skies)
            {
                if (sky == current)
                    at = _model.Environments.IndexOf(_model.Environment!) + 1;
                else
                    _model.Environments.Insert(at++, new EnvironmentChoice(sky.Name, sky));
            }
        }

        private void OpenSky_OnClick(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Filter = $"{LocExtension.GetText("KitbashTool.RenderSettings.SkyFiles")} ({PanoramaReader.FileFilter})|{PanoramaReader.FileFilter}" };
            if (dialog.ShowDialog(this) == true)
                OpenSky(dialog.FileName);
        }

        internal void OpenSky(string path)
        {
            var choice = ChoiceOf(SkySource.OnDisk(path));
            if (_model.Environment == choice)
                LoadEnvironment();
            else
                _model.Environment = choice;
        }

        private void LoadEnvironment()
        {
            var picked = _model.Environment;
            var sky = picked?.Sky;
            using var _ = new WaitCursor();
            try
            {
                _renderEngineComponent.SetSky(sky);
                _model.EnvironmentError = "";
            }
            catch (Exception e)
            {
                _model.EnvironmentError = e.Message;
                // Later: the list is still handing over the pick that failed, and would go on showing it
                Dispatcher.BeginInvoke(() =>
                {
                    _model.Environment = _model.Environments.First(x => x.Sky == _renderEngineComponent.Sky);
                    if (sky is { FromDisk: true } && sky != _renderEngineComponent.Sky)
                        _model.Environments.Remove(picked!);
                });
            }
        }

        private void ColourChanged(Vector3 _)
        {
            OnModelChanged(null, null);
        }

        private void OnModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e?.PropertyName == nameof(RenderSettingsModel.Environment) && _model.Environment?.Sky != _renderEngineComponent.Sky)
                LoadEnvironment();

            _renderEngineComponent.BackfaceCulling = _model.UseBackfaceCulling;
            _renderEngineComponent.LargeSceneCulling = _model.UseBigSceneCulling;

            _gridComponent.ShowGrid = _model.ShowGrid;
            _gridComponent.GridColur = _model.GridColour.SelectedColour;

            _sceneRenderParameterStore.LightIntensityMult = _model.LightIntensity;
            _sceneRenderParameterStore.LightColour = _model.LightColour.SelectedColour;

            _sceneRenderParameterStore.EnvLightRotationDegrees_Y = _model.EnvLightRotationY;
            _sceneRenderParameterStore.DirLightRotationDegrees_X = _model.DirectLightRotationX;
            _sceneRenderParameterStore.DirLightRotationDegrees_Y = _model.DirectLightRotationY;
            _sceneRenderParameterStore.DirectLightIntensity = _model.DirectLightIntensity;
            _sceneRenderParameterStore.ShowSky = _model.ShowSky;
            _sceneRenderParameterStore.EnvironmentIntensity = _model.EnvironmentIntensity;

            _sceneRenderParameterStore.FactionColour0 = _model.FactionColour0.SelectedColour;
            _sceneRenderParameterStore.FactionColour1 = _model.FactionColour1.SelectedColour;
            _sceneRenderParameterStore.FactionColour2 = _model.FactionColour2.SelectedColour;
        }

    }
}
