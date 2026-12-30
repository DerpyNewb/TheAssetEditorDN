using Shared.Core.Services;
using Editors.KitbasherEditor.Core.SceneNodeEditor.Nodes.Mesh.Material.Sections;
using GameWorld.Core.Rendering.Materials.Capabilities;
using Microsoft.Xna.Framework;
using Moq;
using Shared.Core.Events;
using Shared.Ui.BaseDialogs.ColourPickerButton;
using Shared.Ui.Common;
using Shared.Ui.Common.Behaviors;
using Test.TestingUtility.TestUtility;

namespace Test.KitbashEditor
{
    // A material panel's sliders and colours go on the Kitbash undo stack: a whole drag is one step, and undo puts the value back
    // in the material and in the panel.
    internal class MaterialPanelUndoTests
    {
        static List<FieldViewModel> TintFields(TintCapability tint, ValueUndo? undo = null) =>
            new CapabilitySectionFactory(null!, null!, null!, null!, null!, new LocalizationManager(), Mock.Of<IEventHub>(), undo)
                .Create(tint, null!)!.Rows.SelectMany(x => x.Fields).ToList();

        [Test]
        public void TintVariationDrag_And_TintColour_Undo()
        {
            var commands = new CommandManager(new Mock<IEventHub>().Object, MockScopedLogger.Create(), Mock.Of<IStandardDialogs>());
            var tint = new TintCapability { DiffuseTintVariation = 0.5f, DiffuseTintColour = new Vector3(0.2f) };
            var fields = TintFields(tint, new ValueUndo(commands));
            var variation = fields.OfType<FloatFieldViewModel>().Single();
            var tintColour = fields.Editors<ColourPickerViewModel>().First();

            ScrubGesture.Start();
            foreach (var value in new[] { 0.6f, 0.7f, 0.8f })
                variation.Value = value;
            ScrubGesture.Stop();
            tintColour.PickedColor = System.Windows.Media.Color.FromRgb(255, 0, 0);
            Assert.That((tint.DiffuseTintVariation, tint.DiffuseTintColour), Is.EqualTo((0.8f, new Vector3(1, 0, 0))));

            commands.Undo();
            Assert.That(tint.DiffuseTintColour, Is.EqualTo(new Vector3(0.2f)));
            Assert.That(tintColour.SelectedColour, Is.EqualTo(new Vector3(0.2f)), "the picker shows it");

            commands.Undo();
            Assert.That((tint.DiffuseTintVariation, variation.Value, commands.CanUndo()), Is.EqualTo((0.5f, 0.5f, false)));

            commands.Redo();
            Assert.That((tint.DiffuseTintVariation, variation.Value), Is.EqualTo((0.8f, 0.8f)), "redo puts the whole drag back");
            commands.Redo();
            Assert.That(tintColour.SelectedColour, Is.EqualTo(new Vector3(1, 0, 0)));
        }

        // A faction colour picked in the panel marks the mesh as having its own colours, so the scene's Render Settings colours
        // stop being put over them every frame (DN v1.9.1).
        [Test]
        public void APickedFactionColour_IsTheMeshsOwn()
        {
            var tint = new TintCapability();
            var factionColours = TintFields(tint).Editors<ColourPickerViewModel>().Skip(1).ToList();
            Assert.That(tint.HasOwnFactionColours, Is.False, "a mesh starts on the scene's colours");

            factionColours[1].PickedColor = System.Windows.Media.Color.FromRgb(255, 0, 255);

            Assert.That((tint.FactionColours[1], tint.HasOwnFactionColours), Is.EqualTo((new Vector3(1, 0, 1), true)));
        }
    }
}
