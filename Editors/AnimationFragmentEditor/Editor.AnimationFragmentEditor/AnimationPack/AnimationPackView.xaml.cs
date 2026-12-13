using Shared.Core.Games;
using System.Windows.Controls;
using Editors.AnimationFragmentEditor.AnimationPack.BinGrid;
using Shared.GameFormats.AnimationPack;
using Shared.Ui.Common;

namespace Editors.AnimationFragmentEditor.AnimationPack
{
    /// <summary>
    /// Interaction logic for AnimationPackView.xaml
    /// </summary>
    public partial class AnimationPackView : UserControl
    {
        public AnimationPackView()
        {
            InitializeComponent();
            DataContextChanged += (_, e) =>
            {
                if (e.NewValue is AnimPackViewModel editor)
                    editor.PickSlot = taken => SlotPickerWindow.Pick(AnimationSlots.For(Game.Warhammer3).Values.Select(x => x.Value), taken);
            };
            UndoRedoKeys.Attach(this, () => (DataContext as AnimPackViewModel)?.UndoAction(), () => (DataContext as AnimPackViewModel)?.RedoAction());
        }

    }
}
