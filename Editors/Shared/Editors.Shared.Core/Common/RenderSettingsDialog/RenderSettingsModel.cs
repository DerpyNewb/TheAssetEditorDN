using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using GameWorld.Core.Rendering.Sky;
using Shared.Ui.BaseDialogs.ColourPickerButton;

namespace Editors.Shared.Core.Common.RenderSettingsDialog
{
    public record EnvironmentChoice(string Name, SkySource? Sky);

    public partial class RenderSettingsModel : ObservableObject
    {
        [ObservableProperty] bool _useBackfaceCulling;
        [ObservableProperty] bool _useBigSceneCulling;

        [ObservableProperty] bool _showGrid;
        [ObservableProperty] ColourPickerViewModel _gridColour;

        [ObservableProperty] ColourPickerViewModel _factionColour0;
        [ObservableProperty] ColourPickerViewModel _factionColour1;
        [ObservableProperty] ColourPickerViewModel _factionColour2;

        [ObservableProperty] float _lightIntensity;
        [ObservableProperty] ColourPickerViewModel _lightColour;
        [ObservableProperty] float _envLightRotationY;
        [ObservableProperty] float _directLightRotationX;
        [ObservableProperty] float _directLightRotationY;
        [ObservableProperty] float _directLightIntensity;

        public ObservableCollection<EnvironmentChoice> Environments { get; } = [];
        [ObservableProperty][NotifyPropertyChangedFor(nameof(HasSky))] EnvironmentChoice? _environment;
        [ObservableProperty] string _environmentError = "";
        [ObservableProperty] bool _showSky;
        [ObservableProperty] float _environmentIntensity;

        public bool HasSky => Environment?.Sky != null;
    }
}
