using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Xna.Framework;

namespace Shared.Ui.BaseDialogs.ColourPickerButton
{
    public partial class ColourPickerViewModel : ObservableObject
    {
        private readonly Action<Vector3>? _onColourChangedCallback;

        public Vector3 SelectedColour { get; private set; }
        [ObservableProperty] System.Windows.Media.Color _pickedColor;

        public ColourPickerViewModel(Vector3 colour, Action<Vector3>? OnColourChangedCallback = null)
        {
            SelectedColour = colour;
            _onColourChangedCallback = OnColourChangedCallback;
            _pickedColor = ToPicked(colour);
        }

        // Not on the picker's ColorChanged event, which it also raises when it is put away with nothing picked. A colour it shows
        // as the one stored is no change: writing it back would put the byte-rounded value in place of the exact one, and two
        // copies of one material, one shown and one not, would then differ (Kitbash's combine refuses them).
        partial void OnPickedColorChanged(System.Windows.Media.Color value)
        {
            if (value == ToPicked(SelectedColour))
                return;

            SelectedColour = new Vector3(value.R / 255f, value.G / 255f, value.B / 255f);
            _onColourChangedCallback?.Invoke(SelectedColour);
        }

        /// <summary>Shows a colour set from outside (an undo) without handing it back to the callback.</summary>
        public void Show(Vector3 colour)
        {
            SelectedColour = colour;
            PickedColor = ToPicked(colour);
        }

        static System.Windows.Media.Color ToPicked(Vector3 colour) =>
            System.Windows.Media.Color.FromRgb(ToByte(colour.X), ToByte(colour.Y), ToByte(colour.Z));

        static byte ToByte(float channel) => (byte)MathF.Round(Math.Clamp(channel, 0f, 1f) * 255f);
    }
}
