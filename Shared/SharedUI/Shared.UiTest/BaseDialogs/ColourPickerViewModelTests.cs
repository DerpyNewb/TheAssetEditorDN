using Microsoft.Xna.Framework;
using Shared.Ui.BaseDialogs.ColourPickerButton;

namespace Shared.UiTest.BaseDialogs
{
    internal class ColourPickerViewModelTests
    {
        // A colour set from outside, as an undo does, is shown without being written back byte-rounded: 0.328125 would come back
        // as 84/255, and two copies of one material would then differ (Kitbash's combine refuses them).
        [Test]
        public void AColourShownFromOutside_IsLeftExactlyAsItWas()
        {
            var written = new List<Vector3>();
            var picker = new ColourPickerViewModel(Vector3.Zero, written.Add);

            picker.Show(new Vector3(0.328125f));

            Assert.That(written, Is.Empty);
            Assert.That(picker.SelectedColour, Is.EqualTo(new Vector3(0.328125f)));
            Assert.That(picker.PickedColor, Is.EqualTo(System.Windows.Media.Color.FromRgb(84, 84, 84)));
        }

        [Test]
        public void APickedColour_IsWrittenOnce_AndWhiteIsOne()
        {
            var written = new List<Vector3>();
            var picker = new ColourPickerViewModel(new Vector3(0.328125f), written.Add);

            picker.PickedColor = System.Windows.Media.Color.FromRgb(255, 128, 0);
            picker.PickedColor = System.Windows.Media.Color.FromRgb(255, 128, 0);

            Assert.That(written, Is.EqualTo(new[] { new Vector3(1, 128 / 255f, 0) }));
        }
    }
}
