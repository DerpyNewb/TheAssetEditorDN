using Editors.AnimationMeta;
using Editors.AnimationMeta.Presentation;
using Moq;
using Shared.Core.Commands;
using Shared.GameFormats.AnimationMeta.Definitions;
using Shared.Ui.Common.Behaviors;
using Shared.Core.PackFiles.Models;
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
            Assert.That(editor.CanSaveAs, Is.True, "a loaded file can be saved");

            editor.LoadFile(null);

            Assert.That(editor.CanSaveAs, Is.False, "the menu item is greyed out");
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

        // The tab's name turns red through this
        [Test]
        public void The_tab_hears_about_unsaved_changes()
        {
            var editor = Open();
            var heard = new List<bool>();
            editor.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(editor.HasUnsavedChanges))
                    heard.Add(editor.HasUnsavedChanges);
            };

            editor.Tags[4].Variables[3].ValueAsString = "customstr";
            Assert.That(heard.LastOrDefault(), Is.True, "edit");

            editor.UndoCommand.Execute(null);
            Assert.That(heard.Last(), Is.False, "undo");

            editor.RedoCommand.Execute(null);
            Assert.That(heard.Last(), Is.True, "redo");

            // The file is another pack's, which the fork asks about: 1 saves it at its own path
            _runner.Dialogs.Setup(x => x.ShowChoiceBox(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>())).Returns(1);
            Assert.That(editor.Save(), Is.True);
            Assert.That(heard.Last(), Is.False, "save");
        }

        // Saving after the error would write the open file's tags over the one that couldn't be read
        [Test]
        public void A_file_that_cant_be_read_leaves_the_open_one_as_it_was()
        {
            var editor = Open();
            var (open, name, count) = (editor.CurrentFile, editor.DisplayName, editor.Tags.Count);

            Assert.That(() => editor.LoadFile(PackFile.CreateFromBytes("broken.anm.meta", [9, 0, 0, 0])), Throws.Exception);

            Assert.That(editor.CurrentFile, Is.SameAs(open));
            Assert.That(editor.DisplayName, Is.EqualTo(name));
            Assert.That(editor.Tags, Has.Count.EqualTo(count));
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
