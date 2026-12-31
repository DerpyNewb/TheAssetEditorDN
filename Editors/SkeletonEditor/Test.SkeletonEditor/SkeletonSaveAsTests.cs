using Editor.VisualSkeletonEditor;
using Editor.VisualSkeletonEditor.SkeletonEditor;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.Core.Services;
using Shared.Core.Editors;
using Shared.Core.Commands;
using Shared.GameFormats.Animation;
using Test.TestingUtility.Shared;
using Test.TestingUtility.TestUtility;

namespace Test.SkeletonEditor
{
    // The Skeleton editor saved only over the file it opened: no Save as, and the path was a read-only label.
    internal class SkeletonSaveAsTests
    {
        const string Karl = "animations\\skeletons\\humanoid01.anim";

        static (AssetEditorTestRunner, SkeletonEditorViewModel) Open()
        {
            var runner = new AssetEditorTestRunner([new SkeletonEditorPlugin()], forceValidateServiceScopes: false);
            runner.ServiceProvider.GetRequiredService<LocalizationManager>().LoadLanguage("en");
            runner.CreateCaContainer();
            runner.LoadPackFile(PathHelper.GetDataFile("Karl_and_celestialgeneral.pack"), true);
            runner.CommandFactory.Create<OpenEditorCommand>().Execute(runner.PackFileService.FindFile(Karl)!, EditorEnums.VisualSkeletonEditor);
            return (runner, runner.GetRequiredServiceInCurrentEditorScope<SkeletonEditorViewModel>());
        }

        static PackFile? InEditablePack(AssetEditorTestRunner runner, string path) => runner.PackFileService.FindFile(path, runner.PackFileService.GetActiveContainer());

        [Test]
        public void SaveAs_WritesTheSkeletonAndItsMatricesToThePickedPath_AndCarriesOnThere()
        {
            var (runner, editor) = Open();
            runner.PackFileDialogs.Setup(x => x.DisplaySaveDialog(It.IsAny<IPackFileService>(), It.IsAny<List<string>>())).Returns(new SaveDialogResult(true, null, @"animations\skeletons\derpy_copy"));

            editor.SaveAs();

            var saved = InEditablePack(runner, @"animations\skeletons\derpy_copy.anim");
            Assert.That(saved, Is.Not.Null, "Save as wrote no .anim at the picked path");
            Assert.That(InEditablePack(runner, @"animations\skeletons\derpy_copy.bone_inv_trans_mats"), Is.Not.Null);
            Assert.That(AnimationFile.Create(saved!.DataSource.ReadDataAsChunk()).Bones.Length, Is.EqualTo(72));
            Assert.That(editor.SkeletonName, Is.EqualTo(@"animations\skeletons\derpy_copy.anim"));
            Assert.That(editor.DisplayName, Is.EqualTo("derpy_copy.anim"));
            Assert.That(editor.CurrentFile, Is.SameAs(saved));
            // Every skeleton of the game carries its file's name; the copy kept the name of the one it was made from
            Assert.That(AnimationFile.Create(saved.DataSource.ReadDataAsChunk()).Header.SkeletonName, Is.EqualTo("derpy_copy"));
            Assert.That(editor.SourceSkeletonName, Is.EqualTo("derpy_copy"));
            runner.Dialogs.Verify(x => x.ShowYesNoBox(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Test]
        public void SaveAs_KeepsAHeaderNameThatWasTyped_AndAsksAboutIt()
        {
            var (runner, editor) = Open();
            runner.PackFileDialogs.Setup(x => x.DisplaySaveDialog(It.IsAny<IPackFileService>(), It.IsAny<List<string>>())).Returns(new SaveDialogResult(true, null, @"animations\skeletons\derpy_copy"));
            runner.Dialogs.Setup(x => x.ShowYesNoBox(It.IsAny<string>(), It.IsAny<string>())).Returns(ShowMessageBoxResult.OK);
            editor.SourceSkeletonName = "typed";

            Assert.That(editor.SaveAs(), Is.True);

            var saved = InEditablePack(runner, @"animations\skeletons\derpy_copy.anim")!;
            Assert.That(AnimationFile.Create(saved.DataSource.ReadDataAsChunk()).Header.SkeletonName, Is.EqualTo("typed"));
            runner.Dialogs.Verify(x => x.ShowYesNoBox(It.Is<string>(m => m.Contains("typed") && m.Contains("derpy_copy")), It.IsAny<string>()), Times.Once);
        }

        // The skeleton as each case breaks it, and what the question must name. CA's own files have none of these.
        static readonly object[] Broken =
        [
            new object[] { (SkeletonEditorViewModel e) => { Pick(e, "upperleg_left"); e.SelectedBoneName = "Upperleg_Right"; }, "Upperleg_Right" },
            new object[] { (SkeletonEditorViewModel e) => { Pick(e, "upperleg_left"); e.SelectedBoneName = " "; }, "no name" },
            new object[] { (SkeletonEditorViewModel e) => { e.SourceSkeletonName = "another_name"; }, "another_name" },
            new object[] { (SkeletonEditorViewModel e) => { Pick(e, "upperleg_left"); e.SelectedBoneParent = e.ParentChoices[0]; }, "upperleg_left" },
            new object[] { (SkeletonEditorViewModel e) => { for (var i = 72; i < 257; i++) AddBone(e, $"extra_{i}"); e.HasUnsavedChanges = true; }, "257" },
        ];

        static void Pick(SkeletonEditorViewModel editor, string bone) => editor.SelectedBone = SkeletonToolHelpers.GetSkeletonNodeFromName(bone, editor.Bones);

        static void AddBone(SkeletonEditorViewModel editor, string name)
        {
            var skeleton = editor.SceneObjects.First().Data.Skeleton;
            skeleton.CreateChildBone(0);
            skeleton.BoneNames[^1] = name;
        }

        [TestCaseSource(nameof(Broken))]
        public void Save_OfASkeletonTheGameCannotUse_AsksFirst(Action<SkeletonEditorViewModel> breakIt, string named)
        {
            var (runner, editor) = Open();
            breakIt(editor);

            runner.Dialogs.Setup(x => x.ShowYesNoBox(It.IsAny<string>(), It.IsAny<string>())).Returns(ShowMessageBoxResult.Cancel);
            Assert.That(editor.Save(), Is.False, "answered No");
            Assert.That(InEditablePack(runner, Karl), Is.Null);
            Assert.That(editor.HasUnsavedChanges, Is.True);
            runner.Dialogs.Verify(x => x.ShowYesNoBox(It.Is<string>(m => m.Contains(named)), It.IsAny<string>()), Times.Once);

            runner.Dialogs.Setup(x => x.ShowYesNoBox(It.IsAny<string>(), It.IsAny<string>())).Returns(ShowMessageBoxResult.OK);
            Assert.That(editor.Save(), Is.True, "answered Yes");
            Assert.That(InEditablePack(runner, Karl), Is.Not.Null);
        }

        [Test]
        public void Save_OutsideTheGamesSkeletonFolder_DoesNotMindTheHeaderNameOrASecondRoot()
        {
            var (runner, editor) = Open();
            editor.SkeletonName = @"variantmeshes\test\tech\chariot_01.anim";
            Pick(editor, "upperleg_left");
            editor.SelectedBoneParent = editor.ParentChoices[0];

            Assert.That(editor.Save(), Is.True);

            Assert.That(InEditablePack(runner, @"variantmeshes\test\tech\chariot_01.anim"), Is.Not.Null);
            Assert.That(editor.SourceSkeletonName, Is.EqualTo("humanoid01"));
            runner.Dialogs.Verify(x => x.ShowYesNoBox(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Test]
        public void SaveAs_Cancelled_WritesNothing()
        {
            var (runner, editor) = Open();
            var editableFiles = runner.PackFileService.GetActiveContainer()!.GetFileCount();
            runner.PackFileDialogs.Setup(x => x.DisplaySaveDialog(It.IsAny<IPackFileService>(), It.IsAny<List<string>>())).Returns(new SaveDialogResult(false, null, null));

            editor.SaveAs();

            Assert.That(runner.PackFileService.GetActiveContainer()!.GetFileCount(), Is.EqualTo(editableFiles));
            Assert.That(editor.SkeletonName, Is.EqualTo(Karl));
        }
    }
}
