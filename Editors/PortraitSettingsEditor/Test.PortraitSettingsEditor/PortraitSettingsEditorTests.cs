using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AssetEditor.Views;
using Editors.PortraitSettingsEditor;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Shared.Core.Commands;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.Core.Services;
using Shared.Core.ToolCreation;
using Test.TestingUtility.Shared;

namespace Test.PortraitSettingsEditor
{
    public class PortraitSettingsEditorTests
    {
        const string FilePath = @"ui\portraits\portholes\portrait_settings_x.bin";
        const string Karl = "wh_main_art_set_emp_karl_franz_01";
        const string Volkmar = "wh_main_art_set_emp_volkmar_01";

        static AssetEditorTestRunner Boot() => new([new PortraitSettingsEditorPlugin()]);

        static PortraitVariant Variant(string stem) => new()
        {
            Name = stem,
            Png = $"ui/portraits/portholes/{stem}.png",
            Mask1 = $"ui/portraits/portholes/{stem}_mask1.png",
            Mask2 = $"ui/portraits/portholes/{stem}_mask2.png",
            Mask3 = $"ui/portraits/portholes/{stem}_mask3.png",
        };

        static PortraitCamera Camera(float first, string bone) => new()
        {
            Value1 = first,
            Value2 = first + 1,
            Value3 = first + 2,
            Value4 = first + 3,
            Value5 = first + 4,
            Bone = bone,
        };

        static PortraitSettingsFile TwoEntryDocument()
        {
            var document = new PortraitSettingsFile();

            var karl = new PortraitEntry { ArtSetId = Karl, Body = Camera(1, "head") };
            karl.Variants.Add(Variant("karl_a"));
            karl.Variants.Add(Variant("karl_b"));
            document.Entries.Add(karl);

            var volkmar = new PortraitEntry { ArtSetId = Volkmar, Body = Camera(6, "neck"), Head = Camera(11, "head") };
            volkmar.Variants.Add(Variant("volkmar_a"));
            document.Entries.Add(volkmar);
            return document;
        }

        static PackFile TwoEntryFile() => PackFile.CreateFromBytes("portrait_settings_x.bin", TwoEntryDocument().ToBytes());

        static PortraitSettingsViewModel OpenInPack(AssetEditorTestRunner runner, PortraitSettingsFile? document = null)
        {
            var pack = runner.CreateOutputPack();
            var file = document == null ? TwoEntryFile() : PackFile.CreateFromBytes("portrait_settings_x.bin", document.ToBytes());
            runner.PackFileService.AddFilesToPack(pack, [new NewPackFileEntry(@"ui\portraits\portholes", file)]);
            return runner.CommandFactory.Create<OpenEditorCommand>().Execute<PortraitSettingsViewModel>(runner.PackFileService.FindFile(FilePath)!);
        }

        static byte[] BytesInPack(AssetEditorTestRunner runner) => runner.PackFileService.FindFile(FilePath)!.DataSource.ReadData();

        static PortraitSettingsFile SavedDocument(AssetEditorTestRunner runner) => PortraitSettingsFile.Parse(BytesInPack(runner));

        static List<string> CaptureMessages(AssetEditorTestRunner runner)
        {
            var said = new List<string>();
            runner.Dialogs.Setup(x => x.ShowDialogBox(It.IsAny<string>(), It.IsAny<string>())).Callback<string, string>((message, _) => said.Add(message));
            return said;
        }

        static byte[] PngBytes()
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, new byte[16], 8)));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        }

        static void AddPicture(AssetEditorTestRunner runner, string name, byte[] bytes) =>
            runner.PackFileService.AddFilesToPack(runner.PackFileService.GetEditablePack()!, [new NewPackFileEntry(@"ui\portraits\portholes", PackFile.CreateFromBytes(name, bytes))]);

        static string Describe(PortraitCamera? camera) => camera == null ? "none" : $"{camera.Value1},{camera.Value2},{camera.Value3},{camera.Value4},{camera.Value5},{camera.Bone}";

        static string Describe(PortraitEntry entry) =>
            $"{Describe(entry.Body)}|{Describe(entry.Head)}|{string.Join(";", entry.Variants.Select(x => $"{x.Name},{x.Png},{x.Mask1},{x.Mask2},{x.Mask3}"))}";

        static void AssertSetsUnsaved(PortraitSettingsViewModel editor, Action edit)
        {
            editor.HasUnsavedChanges = false;
            edit();
            Assert.That(editor.HasUnsavedChanges, Is.True);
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

            Assert.That(editor.FilteredEntries.Select(x => x.ArtSetId), Is.EqualTo(new[] { Karl }));
        }

        [Test]
        public void Filter_KeepsTheSelectedEntryAndVariantWhenTheyMatch_AndDropsThemWhenTheyDoNot()
        {
            using var runner = Boot();
            var editor = OpenInPack(runner);
            var karl = editor.Document!.Entries[0];
            editor.SelectedEntry = karl;
            editor.SelectedVariant = karl.Variants[1];

            editor.Filter = "karl";

            Assert.That(editor.SelectedEntry, Is.SameAs(karl));
            Assert.That(editor.SelectedVariant, Is.SameAs(karl.Variants[1]));

            editor.Filter = "volkmar";

            Assert.That(editor.SelectedEntry, Is.Null);
            Assert.That(editor.SelectedVariant, Is.Null);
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
            var list = view.EntryList;

            Assert.That(list.Items, Has.Count.EqualTo(2));

            view.FilterBox.Text = "volkmar";

            Assert.That(list.Items.Cast<PortraitEntry>().Select(x => x.ArtSetId), Is.EqualTo(new[] { Volkmar }));
        }

        [Test, Apartment(ApartmentState.STA)]
        public void View_FilteringKeepsTheVariantTheUserPicked()
        {
            using var runner = Boot();
            var editor = (PortraitSettingsViewModel)runner.CommandFactory.Create<OpenEditorCommand>().Execute(PortraitSettingsEditorPlugin.PortraitSettingsEditor);
            editor.LoadFile(TwoEntryFile());
            var view = new PortraitSettingsView { DataContext = editor };
            view.Measure(new Size(400, 600));
            view.Arrange(new Rect(0, 0, 400, 600));
            view.UpdateLayout();
            var list = view.EntryList;
            var filter = view.FilterBox;
            var karl = editor.FilteredEntries[0];
            list.SelectedItem = karl;
            editor.SelectedVariant = karl.Variants[1];

            filter.Text = "emp";

            Assert.That(editor.SelectedEntry, Is.SameAs(karl));
            Assert.That(editor.SelectedVariant, Is.SameAs(karl.Variants[1]));

            filter.Text = "karl";

            Assert.That(editor.SelectedEntry, Is.SameAs(karl));
            Assert.That(editor.SelectedVariant, Is.SameAs(karl.Variants[1]));

            filter.Text = "volkmar";

            Assert.That(editor.SelectedEntry, Is.Null);
        }

        [Test, Apartment(ApartmentState.STA)]
        public void View_PickingAnEntryShowsItsFirstVariantSelectedInTheGrid()
        {
            using var runner = Boot();
            var editor = (PortraitSettingsViewModel)runner.CommandFactory.Create<OpenEditorCommand>().Execute(PortraitSettingsEditorPlugin.PortraitSettingsEditor);
            editor.LoadFile(TwoEntryFile());
            var view = new PortraitSettingsView { DataContext = editor };
            var window = new Window { Width = 800, Height = 700, Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Content = view };
            try
            {
                window.Show();
                Pump();

                view.EntryList.SelectedItem = editor.FilteredEntries[0];
                Pump();

                Assert.That(editor.SelectedVariant, Is.SameAs(editor.SelectedEntry!.Variants[0]));
                Assert.That(view.VariantGrid.SelectedItem, Is.SameAs(editor.SelectedVariant));

                view.EntryList.SelectedItem = editor.FilteredEntries[1];
                Pump();

                Assert.That(editor.SelectedVariant, Is.SameAs(editor.SelectedEntry!.Variants[0]));
                Assert.That(view.VariantGrid.SelectedItem, Is.SameAs(editor.SelectedVariant));
                Assert.That(view.VariantGrid.Items, Has.Count.EqualTo(1));
            }
            finally
            {
                window.Close();
            }
        }

        [Test, Apartment(ApartmentState.STA)]
        public void View_EntryListGrowsAndShrinksWithThePanel()
        {
            using var runner = Boot();
            var document = TwoEntryDocument();
            for (var i = 0; i < 200; i++)
                document.Entries.Add(new PortraitEntry { ArtSetId = $"wh_main_art_set_emp_filler_{i:000}" });
            var editor = (PortraitSettingsViewModel)runner.CommandFactory.Create<OpenEditorCommand>().Execute(PortraitSettingsEditorPlugin.PortraitSettingsEditor);
            editor.LoadFile(PackFile.CreateFromBytes("portrait_settings_x.bin", document.ToBytes()));

            double ListHeightIn(double panelHeight)
            {
                var view = new PortraitSettingsView { DataContext = editor };
                var host = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = view };
                for (var pass = 0; pass < 3; pass++)
                {
                    host.Measure(new Size(400, panelHeight));
                    host.Arrange(new Rect(0, 0, 400, panelHeight));
                    host.UpdateLayout();
                }
                return view.EntryList.ActualHeight;
            }

            var small = ListHeightIn(500);
            var large = ListHeightIn(900);

            Assert.That(small, Is.GreaterThan(60));
            Assert.That(large, Is.GreaterThan(small + 100));
        }

        [Test, Apartment(ApartmentState.STA)]
        public void View_VariantCellEditReachesTheVariantBeforeTheCellIsLeft()
        {
            using var runner = Boot();
            var editor = (PortraitSettingsViewModel)runner.CommandFactory.Create<OpenEditorCommand>().Execute(PortraitSettingsEditorPlugin.PortraitSettingsEditor);
            editor.LoadFile(TwoEntryFile());
            var view = new PortraitSettingsView { DataContext = editor };
            var window = new Window { Width = 800, Height = 700, Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Content = view };
            try
            {
                window.Show();
                editor.SelectedEntry = editor.FilteredEntries[0];
                Pump();
                var grid = view.VariantGrid;
                var pngColumn = grid.Columns[1];
                grid.SelectedItem = grid.Items[0];
                grid.CurrentCell = new DataGridCellInfo(grid.Items[0], pngColumn);
                Assert.That(grid.BeginEdit(), Is.True);
                Pump();
                var box = (TextBox)pngColumn.GetCellContent(grid.Items[0]);
                editor.HasUnsavedChanges = false;

                box.Text = "ui/portraits/portholes/typed.png";

                Assert.That(editor.SelectedEntry!.Variants[0].Png, Is.EqualTo("ui/portraits/portholes/typed.png"));
                Assert.That(editor.HasUnsavedChanges, Is.True);
            }
            finally
            {
                window.Close();
            }
        }

        static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                yield return child;
                foreach (var nested in Descendants(child))
                    yield return nested;
            }
        }

        static TextBox BoxBoundTo(PortraitSettingsView view, string path) =>
            Descendants(view).OfType<TextBox>().First(x => BindingOperations.GetBindingExpression(x, TextBox.TextProperty)?.ParentBinding.Path.Path == path);

        static void TypeInto(TextBox box, string text)
        {
            foreach (var character in text)
                TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, box, character.ToString()));
        }

        [TestCase("0.5", 0.5f)]
        [TestCase("0.03", 0.03f)]
        [TestCase("12.25", 12.25f)]
        [Apartment(ApartmentState.STA)]
        public void View_TypingADecimalIntoACameraBoxKeepsEveryKeystroke_AndLeavingTheBoxStoresIt(string typed, float expected)
        {
            using var runner = Boot();
            var editor = (PortraitSettingsViewModel)runner.CommandFactory.Create<OpenEditorCommand>().Execute(PortraitSettingsEditorPlugin.PortraitSettingsEditor);
            editor.LoadFile(TwoEntryFile());
            var view = new PortraitSettingsView { DataContext = editor };
            var window = new Window { Width = 800, Height = 700, Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Content = view };
            try
            {
                window.Show();
                editor.SelectedEntry = editor.FilteredEntries[0];
                Pump();
                var box = BoxBoundTo(view, "Value1");
                box.Focus();
                box.SelectAll();

                TypeInto(box, typed);

                Assert.That(box.Text, Is.EqualTo(typed));

                Keyboard.Focus(view.FilterBox);
                Pump();

                Assert.That(editor.SelectedEntry!.Body.Value1, Is.EqualTo(expected));
                Assert.That(box.Text, Is.EqualTo(typed));
            }
            finally
            {
                window.Close();
            }
        }

        [Test, Apartment(ApartmentState.STA)]
        public void View_SavingByKeyWhileTheCursorIsInACameraBoxWritesWhatWasTyped()
        {
            using var runner = Boot();
            var editor = OpenInPack(runner);
            var view = new PortraitSettingsView { DataContext = editor };
            var window = new Window { Width = 800, Height = 700, Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Content = view };
            try
            {
                window.Show();
                editor.SelectedEntry = editor.FilteredEntries[0];
                Pump();
                var box = BoxBoundTo(view, "Value1");
                box.Focus();
                box.SelectAll();
                TypeInto(box, "0.03");

                MainWindow.CommitTypedText(box);

                Assert.That(editor.Save(), Is.True);
                Assert.That(SavedDocument(runner).Entries[0].Body.Value1, Is.EqualTo(0.03f));
            }
            finally
            {
                window.Close();
            }
        }

        static void Pump()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
            Dispatcher.PushFrame(frame);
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
            var editor = OpenInPack(runner);

            editor.Document!.Entries[0].ArtSetId = "wh_main_art_set_emp_renamed_01";

            Assert.That(editor.Save(), Is.True);
            Assert.That(SavedDocument(runner).Entries.Select(x => x.ArtSetId), Is.EqualTo(new[] { "wh_main_art_set_emp_renamed_01", Volkmar }));
        }

        [Test]
        public void EditVariantPng_ThenSave_WritesTheChange()
        {
            using var runner = Boot();
            var editor = OpenInPack(runner);
            Assert.That(editor.HasUnsavedChanges, Is.False);

            editor.Document!.Entries[0].Variants[0].Png = "ui/portraits/portholes/changed.png";

            Assert.That(editor.HasUnsavedChanges, Is.True);
            Assert.That(editor.Save(), Is.True);
            Assert.That(editor.HasUnsavedChanges, Is.False);
            Assert.That(SavedDocument(runner).Entries[0].Variants[0].Png, Is.EqualTo("ui/portraits/portholes/changed.png"));
        }

        static IEnumerable<TestCaseData> Edits()
        {
            static TestCaseData Edit(string name, Action<PortraitSettingsViewModel> edit) => new TestCaseData(edit).SetName($"Edit_{name}_SetsUnsavedChanges");

            yield return Edit("EntryId", e => e.Document!.Entries[0].ArtSetId = "changed");
            yield return Edit("BodyValue", e => e.Document!.Entries[0].Body.Value3 = 99);
            yield return Edit("BodyBone", e => e.Document!.Entries[0].Body.Bone = "changed");
            yield return Edit("HeadValue", e => e.Document!.Entries[1].Head!.Value5 = 99);
            yield return Edit("HeadBone", e => e.Document!.Entries[1].Head!.Bone = "changed");
            yield return Edit("VariantName", e => e.Document!.Entries[0].Variants[0].Name = "changed");
            yield return Edit("VariantMask3", e => e.Document!.Entries[0].Variants[0].Mask3 = "changed");
            yield return Edit("EntryAddedToTheList", e => e.Document!.Entries.Add(new PortraitEntry { ArtSetId = "added" }));
            yield return Edit("EntryRemovedFromTheList", e => e.Document!.Entries.RemoveAt(0));
            yield return Edit("VariantAddedToTheList", e => e.Document!.Entries[0].Variants.Add(new PortraitVariant()));
            yield return Edit("VariantRemovedFromTheList", e => e.Document!.Entries[0].Variants.RemoveAt(0));
            yield return Edit("HeadCameraSwitchedOn", e => { e.SelectedEntry = e.Document!.Entries[0]; e.HasHeadCamera = true; });
            yield return Edit("HeadCameraSwitchedOff", e => { e.SelectedEntry = e.Document!.Entries[1]; e.HasHeadCamera = false; });
            yield return Edit("CloneEntry", e => { e.SelectedEntry = e.Document!.Entries[0]; e.CloneEntry("cloned"); });
            yield return Edit("DeleteEntry", e => { e.SelectedEntry = e.Document!.Entries[0]; e.DeleteEntry(); });
            yield return Edit("AddVariant", e => { e.SelectedEntry = e.Document!.Entries[0]; e.AddVariant(); });
            yield return Edit("RemoveVariant", e => { e.SelectedEntry = e.Document!.Entries[0]; e.SelectedVariant = e.SelectedEntry.Variants[0]; e.RemoveVariant(); });
        }

        [TestCaseSource(nameof(Edits))]
        public void Edit_SetsUnsavedChanges(Action<PortraitSettingsViewModel> edit)
        {
            using var runner = Boot();
            var editor = OpenInPack(runner);
            Assert.That(editor.HasUnsavedChanges, Is.False);

            edit(editor);

            Assert.That(editor.HasUnsavedChanges, Is.True);
        }

        [Test]
        public void HasUnsavedChanges_NotifiesWhenAnEditSetsIt_AndWhenSaveClearsIt()
        {
            using var runner = Boot();
            var editor = OpenInPack(runner);
            var seen = new List<bool>();
            editor.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(PortraitSettingsViewModel.HasUnsavedChanges))
                    seen.Add(editor.HasUnsavedChanges);
            };

            editor.Document!.Entries[0].Variants[0].Png = "ui/portraits/portholes/changed.png";

            Assert.That(seen, Is.EqualTo(new[] { true }));

            Assert.That(editor.Save(), Is.True);

            Assert.That(seen, Is.EqualTo(new[] { true, false }));
        }

        [Test]
        public void ItemsAddedAfterLoading_AreWatchedToo()
        {
            using var runner = Boot();
            var editor = OpenInPack(runner);
            var entries = editor.Document!.Entries;

            var variant = new PortraitVariant();
            entries[0].Variants.Add(variant);
            AssertSetsUnsaved(editor, () => variant.Png = "changed");

            var added = new PortraitEntry { ArtSetId = "added" };
            entries.Add(added);
            AssertSetsUnsaved(editor, () => added.Body.Value1 = 5);
            AssertSetsUnsaved(editor, () => added.ArtSetId = "renamed");

            editor.SelectedEntry = entries[0];
            editor.CloneEntry("cloned");
            AssertSetsUnsaved(editor, () => editor.SelectedEntry!.Variants[0].Png = "changed");

            editor.HasHeadCamera = true;
            AssertSetsUnsaved(editor, () => editor.SelectedEntry!.Head!.Value2 = 5);

            editor.AddVariant();
            AssertSetsUnsaved(editor, () => editor.SelectedVariant!.Mask1 = "changed");
        }

        [Test]
        public void CloneEntry_CopiesEverythingUnderTheNewId()
        {
            using var runner = Boot();
            var editor = OpenInPack(runner);
            var original = editor.Document!.Entries[1];
            editor.SelectedEntry = original;
            var before = Describe(original);

            var cloned = editor.CloneEntry("wh_main_art_set_emp_volkmar_02");

            Assert.That(cloned, Is.True);
            Assert.That(editor.Document.Entries, Has.Count.EqualTo(3));
            var copy = editor.Document.Entries[2];
            Assert.That(copy.ArtSetId, Is.EqualTo("wh_main_art_set_emp_volkmar_02"));
            Assert.That(editor.SelectedEntry, Is.SameAs(copy));
            Assert.That(Describe(copy), Is.EqualTo(before));

            copy.Variants[0].Png = "ui/portraits/portholes/changed.png";
            copy.Body.Value1 = 99;
            copy.Head!.Bone = "changed";

            Assert.That(Describe(original), Is.EqualTo(before));
        }

        [Test]
        public void CloneEntry_InsertsTheCopyAfterItsSource_AndSavesThatWay()
        {
            using var runner = Boot();
            var editor = OpenInPack(runner);
            editor.SelectedEntry = editor.Document!.Entries[0];

            Assert.That(editor.CloneEntry("wh_main_art_set_emp_karl_franz_02"), Is.True);

            Assert.That(editor.FilteredEntries.Select(x => x.ArtSetId), Is.EqualTo(new[] { Karl, "wh_main_art_set_emp_karl_franz_02", Volkmar }));
            Assert.That(editor.Save(), Is.True);
            Assert.That(SavedDocument(runner).Entries.Select(x => x.ArtSetId), Is.EqualTo(new[] { Karl, "wh_main_art_set_emp_karl_franz_02", Volkmar }));
        }

        [Test]
        public void CloneEntry_UnderAFilterThatHidesIt_ClearsTheFilterSoTheCopyIsShown()
        {
            using var runner = Boot();
            var editor = OpenInPack(runner);
            editor.Filter = "karl";
            editor.SelectedEntry = editor.FilteredEntries[0];

            Assert.That(editor.CloneEntry("wh_main_art_set_emp_other_01"), Is.True);

            Assert.That(editor.FilteredEntries.Select(x => x.ArtSetId), Does.Contain("wh_main_art_set_emp_other_01"));
            Assert.That(editor.SelectedEntry!.ArtSetId, Is.EqualTo("wh_main_art_set_emp_other_01"));
        }

        [TestCase("")]
        [TestCase("   ")]
        [TestCase(Volkmar)]
        public void CloneEntry_EmptyOrExistingId_IsRefused(string newId)
        {
            using var runner = Boot();
            var said = CaptureMessages(runner);
            var editor = OpenInPack(runner);
            editor.SelectedEntry = editor.Document!.Entries[0];

            var cloned = editor.CloneEntry(newId);

            Assert.That(cloned, Is.False);
            Assert.That(editor.Document.Entries, Has.Count.EqualTo(2));
            Assert.That(editor.SelectedEntry, Is.SameAs(editor.Document.Entries[0]));
            Assert.That(editor.HasUnsavedChanges, Is.False);
            Assert.That(said, Has.Count.EqualTo(1));
            if (newId == Volkmar)
                Assert.That(said[0], Does.Contain(Volkmar));
        }

        [Test]
        public void CloneCommand_AsksForTheIdAndClonesUnderIt_AndDoesNothingWhenCancelled()
        {
            using var runner = Boot();
            var editor = OpenInPack(runner);
            editor.SelectedEntry = editor.Document!.Entries[0];
            runner.Dialogs.Setup(x => x.ShowTextInputDialog(It.IsAny<string>(), Karl)).Returns(new TextInputDialogResult(false, "ignored"));

            editor.CloneCommand.Execute(null);

            Assert.That(editor.Document.Entries, Has.Count.EqualTo(2));

            runner.Dialogs.Setup(x => x.ShowTextInputDialog(It.IsAny<string>(), Karl)).Returns(new TextInputDialogResult(true, "wh_main_art_set_emp_karl_franz_02"));

            editor.CloneCommand.Execute(null);

            Assert.That(editor.Document.Entries.Select(x => x.ArtSetId), Is.EqualTo(new[] { Karl, "wh_main_art_set_emp_karl_franz_02", Volkmar }));
        }

        [Test]
        public void DeleteEntry_RemovesTheSelectedEntry_AndSavesWithoutIt()
        {
            using var runner = Boot();
            var editor = OpenInPack(runner);
            editor.SelectedEntry = editor.Document!.Entries[0];

            editor.DeleteEntry();

            Assert.That(editor.Document.Entries.Select(x => x.ArtSetId), Is.EqualTo(new[] { Volkmar }));
            Assert.That(editor.FilteredEntries.Select(x => x.ArtSetId), Is.EqualTo(new[] { Volkmar }));
            Assert.That(editor.SelectedEntry, Is.Null);
            Assert.That(editor.Save(), Is.True);
            Assert.That(SavedDocument(runner).Entries.Select(x => x.ArtSetId), Is.EqualTo(new[] { Volkmar }));
        }

        [Test]
        public void AddVariant_AddsAnEmptyOneAndSelectsIt_AndRemoveVariantTakesTheSelectedOneOut()
        {
            using var runner = Boot();
            var editor = OpenInPack(runner);
            var karl = editor.Document!.Entries[0];
            editor.SelectedEntry = karl;

            editor.AddVariant();

            Assert.That(karl.Variants, Has.Count.EqualTo(3));
            Assert.That(editor.SelectedVariant, Is.SameAs(karl.Variants[2]));
            var added = karl.Variants[2];
            Assert.That(new[] { added.Name, added.Png, added.Mask1, added.Mask2, added.Mask3 }, Is.All.EqualTo(""));

            editor.SelectedVariant = karl.Variants[0];
            editor.RemoveVariant();

            Assert.That(karl.Variants.Select(x => x.Name), Is.EqualTo(new[] { "karl_b", "" }));
            Assert.That(editor.SelectedVariant, Is.Not.Null);
            Assert.That(karl.Variants, Does.Contain(editor.SelectedVariant));
            Assert.That(editor.Save(), Is.True);
            Assert.That(SavedDocument(runner).Entries[0].Variants.Select(x => x.Name), Is.EqualTo(new[] { "karl_b", "" }));
        }

        [Test]
        public void HeadCameraToggle_AddsAndRemovesTheHeadCamera()
        {
            using var runner = Boot();
            var editor = OpenInPack(runner);
            var karl = editor.Document!.Entries[0];
            editor.SelectedEntry = karl;
            Assert.That(editor.HasHeadCamera, Is.False);

            editor.HasHeadCamera = true;

            Assert.That(editor.HasHeadCamera, Is.True);
            Assert.That(karl.Head, Is.Not.Null);
            Assert.That(karl.Head, Is.Not.SameAs(karl.Body));
            Assert.That(Describe(karl.Head), Is.EqualTo(Describe(karl.Body)));
            Assert.That(editor.Save(), Is.True);
            Assert.That(SavedDocument(runner).Entries[0].Head, Is.Not.Null);
            Assert.That(Describe(SavedDocument(runner).Entries[0].Head), Is.EqualTo("1,2,3,4,5,head"));

            editor.HasHeadCamera = false;

            Assert.That(editor.HasHeadCamera, Is.False);
            Assert.That(karl.Head, Is.Null);
            Assert.That(editor.Save(), Is.True);
            Assert.That(SavedDocument(runner).Entries[0].Head, Is.Null);
        }

        [Test]
        public void HeadCameraToggle_FollowsTheSelectedEntry()
        {
            using var runner = Boot();
            var editor = OpenInPack(runner);
            var seen = new List<string?>();
            editor.PropertyChanged += (_, e) => seen.Add(e.PropertyName);

            editor.SelectedEntry = editor.Document!.Entries[1];

            Assert.That(editor.HasHeadCamera, Is.True);
            Assert.That(seen, Does.Contain(nameof(PortraitSettingsViewModel.HasHeadCamera)));

            seen.Clear();
            editor.Document.Entries[1].Head = null;

            Assert.That(editor.HasHeadCamera, Is.False);
            Assert.That(seen, Does.Contain(nameof(PortraitSettingsViewModel.HasHeadCamera)));
        }

        [Test]
        public void Save_NonAsciiField_RefusesAndKeepsUnsaved()
        {
            using var runner = Boot();
            var said = CaptureMessages(runner);
            var editor = OpenInPack(runner);
            var before = BytesInPack(runner);

            editor.Document!.Entries[1].Variants[0].Png = "ui/portraits/portholes/volkm\u00e4r.png";

            Assert.That(editor.Save(), Is.False);
            Assert.That(editor.HasUnsavedChanges, Is.True);
            Assert.That(BytesInPack(runner), Is.EqualTo(before));
            Assert.That(said, Has.Count.EqualTo(1));
            Assert.That(said[0], Does.Contain(Volkmar));
        }

        [Test]
        public void Save_DuplicateOrEmptyId_Refuses()
        {
            using var runner = Boot();
            var said = CaptureMessages(runner);
            var editor = OpenInPack(runner);
            var before = BytesInPack(runner);
            var entries = editor.Document!.Entries;

            entries[0].ArtSetId = Volkmar;

            Assert.That(editor.Save(), Is.False);
            Assert.That(editor.HasUnsavedChanges, Is.True);
            Assert.That(BytesInPack(runner), Is.EqualTo(before));
            Assert.That(said, Has.Count.EqualTo(1));
            Assert.That(said[0], Does.Contain(Volkmar));

            entries[0].ArtSetId = Karl;
            entries[1].ArtSetId = "";

            Assert.That(editor.Save(), Is.False);
            Assert.That(editor.HasUnsavedChanges, Is.True);
            Assert.That(BytesInPack(runner), Is.EqualTo(before));
            Assert.That(said, Has.Count.EqualTo(2));
            Assert.That(said[1], Does.Contain("Entry 2"));

            entries[1].ArtSetId = Volkmar;

            Assert.That(editor.Save(), Is.True);
        }

        [TestCase(" wh_main_art_set_emp_karl_franz_01")]
        [TestCase("wh_main_art_set_emp_karl_franz_01 ")]
        [TestCase("\twh_main_art_set_emp_karl_franz_01")]
        public void Save_IdWithBlankCharactersAtAnEnd_RefusesAndNamesIt(string id)
        {
            using var runner = Boot();
            var said = CaptureMessages(runner);
            var editor = OpenInPack(runner);
            var before = BytesInPack(runner);

            editor.Document!.Entries[0].ArtSetId = id;

            Assert.That(editor.Save(), Is.False);
            Assert.That(editor.HasUnsavedChanges, Is.True);
            Assert.That(BytesInPack(runner), Is.EqualTo(before));
            Assert.That(said, Has.Count.EqualTo(1));
            Assert.That(said[0], Does.Contain($"'{id}'"));

            editor.Document.Entries[0].ArtSetId = id.Trim();

            Assert.That(editor.Save(), Is.True);
        }

        [Test]
        public void EditingThePicturesOfTheSelectedVariant_RefreshesThePreview_ButEditingAnotherVariantDoesNot()
        {
            using var runner = Boot();
            var editor = OpenInPack(runner);
            AddPicture(runner, "fresh.png", PngBytes());
            var karl = editor.Document!.Entries[0];
            editor.SelectedEntry = karl;
            Assert.That(editor.SelectedVariant, Is.SameAs(karl.Variants[0]));
            Assert.That(editor.PortraitImage, Is.Null);
            Assert.That(editor.Mask1Image, Is.Null);
            Assert.That(editor.PreviewStatus, Does.Contain("ui/portraits/portholes/karl_a.png not found"));

            karl.Variants[0].Png = "ui/portraits/portholes/fresh.png";

            Assert.That(editor.PortraitImage, Is.Not.Null);
            Assert.That(editor.PreviewStatus, Does.Not.Contain("karl_a.png"));
            Assert.That(editor.PreviewStatus, Does.Contain("karl_a_mask1.png not found"));

            karl.Variants[0].Mask1 = "ui/portraits/portholes/fresh.png";

            Assert.That(editor.Mask1Image, Is.Not.Null);
            Assert.That(editor.PreviewStatus, Does.Not.Contain("karl_a_mask1.png"));

            karl.Variants[0].Name = "renamed_model";

            Assert.That(editor.PreviewStatus, Does.Contain("variantmeshes/variantmeshdefinitions/renamed_model.variantmeshdefinition not found"));

            var pictureChanges = new List<string?>();
            editor.PropertyChanged += (_, e) => pictureChanges.Add(e.PropertyName);

            karl.Variants[1].Png = "ui/portraits/portholes/fresh.png";
            karl.Body.Value1 = 42;

            Assert.That(pictureChanges, Does.Not.Contain(nameof(PortraitSettingsViewModel.PortraitImage)));
            Assert.That(pictureChanges, Does.Not.Contain(nameof(PortraitSettingsViewModel.PreviewStatus)));
        }

        [Test]
        public void SelectedVariantWhosePictureCannotBeDecoded_SaysSoInTheStatus()
        {
            using var runner = Boot();
            var editor = OpenInPack(runner);
            AddPicture(runner, "broken.png", [1, 2, 3, 4]);
            AddPicture(runner, "fine.png", PngBytes());
            var karl = editor.Document!.Entries[0];
            karl.Variants[0].Png = "ui/portraits/portholes/broken.png";
            karl.Variants[0].Mask1 = "ui/portraits/portholes/fine.png";

            editor.SelectedEntry = karl;

            Assert.That(editor.PortraitImage, Is.Null);
            Assert.That(editor.Mask1Image, Is.Not.Null);
            Assert.That(editor.PreviewStatus, Does.Contain("ui/portraits/portholes/broken.png could not be decoded as a picture"));
            Assert.That(editor.PreviewStatus, Does.Not.Contain("fine.png"));
            Assert.That(editor.PreviewStatus, Does.Not.Contain("broken.png not found"));

            karl.Variants[0].Png = "ui/portraits/portholes/fine.png";

            Assert.That(editor.PortraitImage, Is.Not.Null);
            Assert.That(editor.PreviewStatus, Does.Not.Contain("decoded"));
        }

        const string Overseer = "wh3_dlc23_art_set_chd_overseer_01";
        const string VanillaPortholes = @"ui\portraits\portholes\portrait_settings__.bin";
        const string VanillaUnits = @"ui\portraits\units\portrait_settings__.bin";
        const string MissingModel = "variantmeshes/variantmeshdefinitions/no_such_model.variantmeshdefinition";

        static AssetEditorTestRunner BootWithGame(params string[] packs)
        {
            _ = VanillaPacks.DataFolder;
            var runner = Boot();
            runner.CreateCaContainer();
            VanillaPacks.AddTo(runner, packs.Length == 0 ? ["ui.pack", "variants.pack", "variants2.pack"] : packs);
            return runner;
        }

        static PortraitSettingsViewModel OpenVanilla(AssetEditorTestRunner runner, string path) =>
            runner.CommandFactory.Create<OpenEditorCommand>().Execute<PortraitSettingsViewModel>(runner.PackFileService.FindFile(path)!);

        static void SelectOverseer(PortraitSettingsViewModel editor) => editor.SelectedEntry = editor.Document!.Entries.First(x => x.ArtSetId == Overseer);

        static string OverseerModel(AssetEditorTestRunner runner) =>
            PortraitSettingsFile.Parse(runner.PackFileService.FindFile(VanillaPortholes)!.DataSource.ReadData()).Entries.First(x => x.ArtSetId == Overseer).Variants[0].Name;

        static PortraitSettingsFile ModelOnlyDocument(params string[] models)
        {
            var document = new PortraitSettingsFile();
            for (var i = 0; i < models.Length; i++)
            {
                var entry = new PortraitEntry { ArtSetId = $"test_art_set_{i}" };
                entry.Variants.Add(new PortraitVariant { Name = models[i] });
                document.Entries.Add(entry);
            }
            return document;
        }

        static List<GameWorld.Core.SceneNodes.Rmv2MeshNode> PreviewMeshes(PortraitSettingsViewModel editor)
        {
            var model = editor.SceneObjects.Single().Data.ModelNode;
            return model == null ? [] : GameWorld.Core.SceneNodes.SceneNodeHelper.GetChildrenOfType<GameWorld.Core.SceneNodes.Rmv2MeshNode>(model);
        }

        static System.Windows.Media.Imaging.BitmapSource Bitmap(System.Windows.Media.ImageSource? image) => (System.Windows.Media.Imaging.BitmapSource)image!;

        [Test]
        public void SelectOverseerVariant_LoadsModelAndPictures()
        {
            using var runner = BootWithGame();
            var editor = OpenVanilla(runner, VanillaPortholes);

            SelectOverseer(editor);

            Assert.That(PreviewMeshes(editor), Is.Not.Empty);
            Assert.That(editor.PortraitImage, Is.Not.Null);
            Assert.That(editor.Mask1Image, Is.Not.Null);
            Assert.That(editor.Mask2Image, Is.Not.Null);
            Assert.That(Bitmap(editor.PortraitImage).PixelWidth, Is.EqualTo(300));
            Assert.That(editor.PreviewStatus, Is.Empty);
        }

        [Test]
        public void UnitsFile_PreviewsTheUnitsPicture()
        {
            using var runner = BootWithGame();
            var editor = OpenVanilla(runner, VanillaUnits);

            SelectOverseer(editor);

            Assert.That((Bitmap(editor.PortraitImage).PixelWidth, Bitmap(editor.PortraitImage).PixelHeight), Is.EqualTo((60, 134)));
            Assert.That(editor.PreviewStatus, Is.Empty);
        }

        [Test]
        public void SelectVariantWithMissingMeshes_SaysNoMeshes()
        {
            using var runner = BootWithGame("ui.pack", "variants.pack");
            var editor = OpenVanilla(runner, VanillaPortholes);

            SelectOverseer(editor);

            Assert.That(PreviewMeshes(editor), Is.Empty);
            Assert.That(editor.PreviewStatus, Does.Contain("no meshes were drawn"));
            Assert.That(editor.PreviewStatus, Does.Contain($"variantmeshes/variantmeshdefinitions/{editor.SelectedVariant!.Name}.variantmeshdefinition"));
        }

        [Test]
        public void SelectVariantWithMissingModel_ClearsModelAndSaysSo()
        {
            using var runner = BootWithGame();
            var editor = OpenInPack(runner, ModelOnlyDocument(OverseerModel(runner), "no_such_model"));
            editor.SelectedEntry = editor.Document!.Entries[0];
            Assert.That(PreviewMeshes(editor), Is.Not.Empty);

            editor.SelectedEntry = editor.Document.Entries[1];

            Assert.That(editor.SceneObjects.Single().Data.ModelNode, Is.Null);
            Assert.That(editor.PreviewStatus, Does.Contain(MissingModel));
        }

        [Test]
        public void EditingTheSelectedVariantsPicture_KeepsTheModelOnScreen_AndRenamingItReloadsIt()
        {
            using var runner = BootWithGame();
            var editor = OpenInPack(runner, ModelOnlyDocument(OverseerModel(runner)));
            editor.SelectedEntry = editor.Document!.Entries[0];
            var model = editor.SceneObjects.Single().Data.ModelNode;
            Assert.That(model, Is.Not.Null);
            Assert.That(PreviewMeshes(editor), Is.Not.Empty);

            editor.SelectedVariant!.Png = "ui/portraits/portholes/no_such_picture.png";

            Assert.That(editor.SceneObjects.Single().Data.ModelNode, Is.SameAs(model));
            Assert.That(PreviewMeshes(editor), Is.Not.Empty);
            Assert.That(editor.PreviewStatus, Does.Contain("no_such_picture.png not found"));

            editor.SelectedVariant.Name = "no_such_model";

            Assert.That(editor.SceneObjects.Single().Data.ModelNode, Is.Null);
            Assert.That(editor.PreviewStatus, Does.Contain(MissingModel));

            editor.SelectedVariant.Name = OverseerModel(runner);

            Assert.That(PreviewMeshes(editor), Is.Not.Empty);
            Assert.That(editor.PreviewStatus, Does.Not.Contain(MissingModel));
        }

        [Test]
        public void EditingAPicture_KeepsTheNoMeshesNoteForTheModelThatDrewNothing()
        {
            using var runner = BootWithGame("ui.pack", "variants.pack");
            var editor = OpenVanilla(runner, VanillaPortholes);
            SelectOverseer(editor);
            Assert.That(editor.PreviewStatus, Does.Contain("no meshes were drawn"));
            Assert.That(editor.Mask2Image, Is.Not.Null);

            editor.SelectedVariant!.Mask2 = "";

            Assert.That(editor.Mask2Image, Is.Null);
            Assert.That(editor.PreviewStatus, Does.Contain("no meshes were drawn"));
        }

        [Test]
        public void CheckFiles_ReportsOnlyTheMissing()
        {
            using var runner = BootWithGame();
            var editor = OpenInPack(runner, ModelOnlyDocument(OverseerModel(runner), "no_such_model"));

            editor.CheckFiles();

            Assert.That(editor.Problems, Has.Count.EqualTo(1));
            Assert.That(editor.Problems[0], Does.Contain(MissingModel));
            Assert.That(editor.Problems[0], Does.StartWith("test_art_set_1 / no_such_model: "));
        }

        [Test, Apartment(ApartmentState.STA)]
        public void View_CheckFilesAndStatusStayOutsideTheScrollingDetails()
        {
            using var runner = Boot();
            var editor = OpenInPack(runner);
            editor.SelectedEntry = editor.Document!.Entries[0];
            var view = new PortraitSettingsView { DataContext = editor };
            view.Measure(new Size(400, 700));
            view.Arrange(new Rect(0, 0, 400, 700));
            view.UpdateLayout();

            Assert.That(view.CheckFilesButton.IsDescendantOf(view.DetailsScroller), Is.False);
            Assert.That(view.StatusText.IsDescendantOf(view.DetailsScroller), Is.False);
            Assert.That(view.ProblemList.IsDescendantOf(view.DetailsScroller), Is.False);
            Assert.That(view.CheckFilesButton.TranslatePoint(new Point(0, view.CheckFilesButton.ActualHeight), view).Y, Is.InRange(1, 700));
        }

        [Test, Apartment(ApartmentState.STA)]
        public void View_WheelOverTheVariantGridScrollsTheDetails()
        {
            using var runner = Boot();
            var document = TwoEntryDocument();
            for (var i = 0; i < 40; i++)
                document.Entries[0].Variants.Add(Variant($"karl_extra_{i}"));
            var editor = OpenInPack(runner, document);
            var view = new PortraitSettingsView { DataContext = editor };
            var window = new Window { Width = 400, Height = 700, Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Content = view };
            try
            {
                window.Show();
                editor.SelectedEntry = editor.Document!.Entries[0];
                Pump();
                Assert.That(view.DetailsScroller.ScrollableHeight, Is.GreaterThan(0));

                view.VariantGrid.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
                Pump();

                Assert.That(view.DetailsScroller.VerticalOffset, Is.GreaterThan(0));
            }
            finally
            {
                window.Close();
            }
        }

        [Test, Apartment(ApartmentState.STA)]
        public void View_LongStatusIsCappedAndScrollsOnItsOwn_SoCheckFilesStaysInView()
        {
            using var runner = Boot();
            var document = TwoEntryDocument();
            document.Entries[0].Variants[0] = Variant("a_variant_whose_model_and_pictures_are_in_no_loaded_pack_at_all");
            var editor = OpenInPack(runner, document);
            var view = new PortraitSettingsView { DataContext = editor };
            var window = new Window { Width = 400, Height = 700, Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Content = view };
            try
            {
                window.Show();
                editor.SelectedEntry = editor.Document!.Entries[0];
                Pump();
                Assert.That(editor.PreviewStatus.Split(Environment.NewLine), Has.Length.EqualTo(5));

                Assert.That(view.StatusScroller.ActualHeight, Is.LessThanOrEqualTo(96));
                Assert.That(view.StatusScroller.ScrollableHeight, Is.GreaterThan(0));
                Assert.That(view.CheckFilesButton.TranslatePoint(new Point(0, view.CheckFilesButton.ActualHeight), view).Y, Is.InRange(1, 700));
            }
            finally
            {
                window.Close();
            }
        }
    }
}
