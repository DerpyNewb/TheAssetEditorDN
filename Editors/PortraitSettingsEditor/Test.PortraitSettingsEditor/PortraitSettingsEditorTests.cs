using System.Windows;
using System.Windows.Controls;
using Editors.PortraitSettingsEditor;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Shared.Core.Commands;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.Core.ToolCreation;
using Test.TestingUtility.Shared;

namespace Test.PortraitSettingsEditor
{
    public class PortraitSettingsEditorTests
    {
        static AssetEditorTestRunner Boot() => new([new PortraitSettingsEditorPlugin()]);

        static PackFile TwoEntryFile()
        {
            var document = new PortraitSettingsFile();
            document.Entries.Add(new PortraitEntry { ArtSetId = "wh_main_art_set_emp_karl_franz_01" });
            document.Entries.Add(new PortraitEntry { ArtSetId = "wh_main_art_set_emp_volkmar_01" });
            return PackFile.CreateFromBytes("portrait_settings_x.bin", document.ToBytes());
        }

        [Test]
        public void PortraitSettingsFile_OpensInThisEditor()
        {
            using var runner = Boot();
            var database = runner.ServiceProvider.GetRequiredService<IEditorDatabase>();

            var choices = database.EditorsFor(@"ui\portraits\portholes\portrait_settings_x.bin");

            Assert.That(choices, Is.Not.Empty);
            Assert.That(choices[0], Is.EqualTo(PortraitSettingsEditorPlugin.PortraitSettingsEditor));
        }

        [Test]
        public void BattleBin_DoesNotOpenInThisEditor()
        {
            using var runner = Boot();
            var database = runner.ServiceProvider.GetRequiredService<IEditorDatabase>();

            var choices = database.EditorsFor(@"animations\database\battle\bin\x.bin");

            Assert.That(choices, Does.Not.Contain(PortraitSettingsEditorPlugin.PortraitSettingsEditor));
        }

        [Test]
        public void LoadFile_ListsEntries_AndFilterNarrowsThem()
        {
            using var runner = Boot();
            var editor = (PortraitSettingsViewModel)runner.CommandFactory.Create<OpenEditorCommand>().Execute(PortraitSettingsEditorPlugin.PortraitSettingsEditor);

            editor.LoadFile(TwoEntryFile());

            Assert.That(editor.FilteredEntries, Has.Count.EqualTo(2));

            editor.Filter = "karl";

            Assert.That(editor.FilteredEntries.Select(x => x.ArtSetId), Is.EqualTo(new[] { "wh_main_art_set_emp_karl_franz_01" }));
        }

        [Test, Apartment(ApartmentState.STA)]
        public void View_ShowsTheEntriesTheFilterLeaves()
        {
            using var runner = Boot();
            var editor = (PortraitSettingsViewModel)runner.CommandFactory.Create<OpenEditorCommand>().Execute(PortraitSettingsEditorPlugin.PortraitSettingsEditor);
            editor.LoadFile(TwoEntryFile());
            var view = new PortraitSettingsView { DataContext = editor };
            view.Measure(new Size(400, 600));
            view.Arrange(new Rect(0, 0, 400, 600));
            view.UpdateLayout();
            var panel = (StackPanel)view.Content;
            var list = panel.Children.OfType<ListBox>().Single();

            Assert.That(list.Items, Has.Count.EqualTo(2));

            panel.Children.OfType<TextBox>().Single().Text = "volkmar";

            Assert.That(list.Items.Cast<PortraitEntry>().Select(x => x.ArtSetId), Is.EqualTo(new[] { "wh_main_art_set_emp_volkmar_01" }));
        }

        [Test]
        public void LoadFile_BrokenFile_ShowsTheErrorAndLeavesNoDocument()
        {
            using var runner = Boot();
            var editor = (PortraitSettingsViewModel)runner.CommandFactory.Create<OpenEditorCommand>().Execute(PortraitSettingsEditorPlugin.PortraitSettingsEditor);

            editor.LoadFile(PackFile.CreateFromBytes("portrait_settings_x.bin", [1, 2, 3]));

            Assert.That(editor.Document, Is.Null);
            Assert.That(editor.FilteredEntries, Is.Empty);
            runner.Dialogs.Verify(x => x.ShowExceptionWindow(It.IsAny<Exception>(), It.IsAny<string>()), Times.Once);
        }

        [Test]
        public void Save_WritesTheDocumentBackToTheFilesPath()
        {
            using var runner = Boot();
            var pack = runner.CreateOutputPack();
            const string path = @"ui\portraits\portholes\portrait_settings_x.bin";
            runner.PackFileService.AddFilesToPack(pack, [new NewPackFileEntry(@"ui\portraits\portholes", TwoEntryFile())]);
            var editor = runner.CommandFactory.Create<OpenEditorCommand>().Execute<PortraitSettingsViewModel>(runner.PackFileService.FindFile(path)!);

            editor.Document!.Entries[0].ArtSetId = "wh_main_art_set_emp_renamed_01";

            Assert.That(editor.Save(), Is.True);
            var saved = PortraitSettingsFile.Parse(runner.PackFileService.FindFile(path)!.DataSource.ReadData());
            Assert.That(saved.Entries.Select(x => x.ArtSetId), Is.EqualTo(new[] { "wh_main_art_set_emp_renamed_01", "wh_main_art_set_emp_volkmar_01" }));
        }
    }
}
