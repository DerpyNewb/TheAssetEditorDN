using Editors.AnimationMeta;
using Editors.AnimationMeta.Presentation;
using Shared.Core.Commands;
using Shared.GameFormats.AnimationMeta.Definitions;
using Shared.Ui.Common.Behaviors;
using Test.TestingUtility.Shared;
using Test.TestingUtility.TestUtility;

namespace Test.AnimationMeta
{
    // The meta editor had no undo. A scrub box's whole drag undoes as one step, an add, delete, move or paste as one, and redo
    // puts it back.
    public class MetaDataEditorUndoTests
    {
        const string FilePath = @"animations/battle/humanoid17/throt_whip_catcher/attacks/hu17_whip_catcher_attack_05.anm.meta";

        AssetEditorTestRunner _runner = null!;

        [TearDown]
        public void DisposeRunner() => _runner.Dispose();

        MetaDataEditorViewModel Open()
        {
            var runner = _runner = new AssetEditorTestRunner([new MetaEditorPlugin()]);
            runner.CreateCaContainer();
            runner.LoadPackFile(PathHelper.GetDataFile("Throt.pack"), true);
            var metaPackFile = runner.PackFileService.FindFile(FilePath);
            return runner.CommandFactory.Create<OpenEditorCommand>().Execute<MetaDataEditorViewModel>(metaPackFile!, MetaEditorPlugin.MetaEditor);
        }

        static SplashAttack_v10 Splash(MetaDataEditorViewModel editor) => (SplashAttack_v10)editor.ParsedFile!.Attributes[4];

        // SplashAttack_v10's AoeShape, an int field, dragged through 1 to 5.
        static void DragAoeShape(MetaDataEditorViewModel editor, int from)
        {
            editor.SelectedTag = editor.Tags[4];
            ScrubGesture.Start();
            try
            {
                for (var value = from; value < from + 5; value++)
                    editor.SelectedTag!.Variables[5].ValueAsString = value.ToString();
            }
            finally
            {
                ScrubGesture.Stop();
            }
        }

        // SuperView shows the meta panel before a meta file is picked. Its Save button was live there and threw into the
        // app's crash handler (log 2026-11-08); Ctrl+S reaches the same command through Save().
        [Test]
        public void WithNoFileLoaded_SaveIsOff_AndDoesNotThrow()
        {
            var editor = Open();
            Assert.That(editor.SaveActionCommand.CanExecute(null), Is.True, "a loaded file can be saved");

            editor.LoadFile(null);

            Assert.That(editor.SaveActionCommand.CanExecute(null), Is.False, "the button is greyed out");
            Assert.That(editor.Save(), Is.False);
        }

        [Test]
        public void AScrubDrag_UndoesInOneStep_AndRedoes()
        {
            var editor = Open();
            var original = Splash(editor).AoeShape;
            Assert.That(editor.UndoCommand.CanExecute(null), Is.False, "nothing to undo as loaded");

            DragAoeShape(editor, 11);
            Assert.That(Splash(editor).AoeShape, Is.EqualTo(15));

            editor.UndoCommand.Execute(null);
            Assert.That(Splash(editor).AoeShape, Is.EqualTo(original));
            Assert.That(editor.UndoCommand.CanExecute(null), Is.False, "the whole drag was one step");
            Assert.That(editor.Tags[4].Variables[5].ValueAsString, Is.EqualTo(original.ToString()), "the box shows it");
            Assert.That(editor.SelectedTag, Is.SameAs(editor.Tags[4]), "the same tag stays selected");

            editor.RedoCommand.Execute(null);
            Assert.That(Splash(editor).AoeShape, Is.EqualTo(15));
        }

        [Test]
        public void TwoDrags_AreTwoSteps()
        {
            var editor = Open();
            var original = Splash(editor).AoeShape;

            DragAoeShape(editor, 11);
            DragAoeShape(editor, 21);

            editor.UndoCommand.Execute(null);
            Assert.That(Splash(editor).AoeShape, Is.EqualTo(15));
            editor.UndoCommand.Execute(null);
            Assert.That(Splash(editor).AoeShape, Is.EqualTo(original));
        }

        [Test]
        public void ADelete_Undoes_AndANewEditDropsTheRedo()
        {
            var editor = Open();
            var count = editor.ParsedFile!.Attributes.Count;
            editor.Tags[4].IsSelected = true;
            editor.DeleteActionCommand.Execute(null);
            Assert.That(editor.ParsedFile!.Attributes, Has.Count.EqualTo(count - 1));

            editor.UndoCommand.Execute(null);
            Assert.That(editor.ParsedFile!.Attributes, Has.Count.EqualTo(count));
            Assert.That(editor.ParsedFile!.Attributes[4], Is.InstanceOf<SplashAttack_v10>());
            Assert.That(editor.HasUnsavedChanges, Is.False, "undone back to the file as loaded");

            DragAoeShape(editor, 11);
            Assert.That(editor.RedoCommand.CanExecute(null), Is.False);
            Assert.That(editor.HasUnsavedChanges, Is.True);
        }
    }
}
