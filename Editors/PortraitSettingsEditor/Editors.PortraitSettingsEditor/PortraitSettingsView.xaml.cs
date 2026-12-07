using System.Windows.Controls;
using System.Windows.Input;

namespace Editors.PortraitSettingsEditor
{
    public partial class PortraitSettingsView : UserControl
    {
        public PortraitSettingsView()
        {
            InitializeComponent();
        }

        void OnVariantGridWheel(object sender, MouseWheelEventArgs e)
        {
            DetailsScroller.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
            e.Handled = true;
        }
    }
}
