using AssetEditor.UiCommands;
using Moq;
using Shared.Core.Events;
using Shared.Core.Games;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.Core.PackFiles.Utility;
using Shared.Core.Services;
using Shared.Ui.BaseDialogs.PackFileTree;

namespace E2EVerification
{
    // Upstream's PackEditingTests for the pack tree's Make Editable, Make Read-Only and Create project from Packfile, on the
    // fork's packs edited in place. Upstream's others test the temporary project it edits a pack through, which the fork doesn't use.
    public class PackContextMenuTests
    {
        private string _dataDir = null!;
        private string _packPath = null!;
        private Mock<IPackFileService> _packFileService = null!;
        private Mock<IPackFileContainerLoader> _loader = null!;
        private Mock<IStandardDialogs> _dialogs = null!;

        [SetUp]
        public void Setup()
        {
            _dataDir = Path.Combine(Path.GetTempPath(), "PackContextMenu_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dataDir);
            _packPath = Path.Combine(_dataDir, "mymod.pack");
            File.WriteAllBytes(_packPath, [1, 2, 3]);

            _packFileService = new Mock<IPackFileService>();
            _loader = new Mock<IPackFileContainerLoader>();
            _dialogs = new Mock<IStandardDialogs>();
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_dataDir, true);

        // The factory hands out the command for opening a pack for editing, configured as the caller asks
        private Mock<IUiCommandFactory> CreateUiCommandFactory()
        {
            var uiCommandFactory = new Mock<IUiCommandFactory>();
            uiCommandFactory.Setup(x => x.Create(It.IsAny<Action<OpenPackForEditingCommand>?>())).Returns((Action<OpenPackForEditingCommand>? configure) =>
            {
                var command = new OpenPackForEditingCommand(_packFileService.Object, _loader.Object, _dialogs.Object, new LocalizationManager());
                configure?.Invoke(command);
                return command;
            });
            return uiCommandFactory;
        }

        private Mock<IPackFileContainer> OpenReadOnly(bool isCaPackFile = false, PackFileContainerType containerType = PackFileContainerType.Normal)
        {
            var container = new Mock<IPackFileContainer>();
            container.SetupGet(x => x.Name).Returns("mymod");
            container.SetupGet(x => x.IsReadOnly).Returns(true);
            container.SetupGet(x => x.IsCaPackFile).Returns(isCaPackFile);
            container.SetupGet(x => x.ContainerType).Returns(containerType);
            container.SetupGet(x => x.SystemFilePath).Returns(_packPath);
            return container;
        }

        private SetPackAsEditableCommand CreateSetPackAsEditableCommand()
        {
            return new SetPackAsEditableCommand(_packFileService.Object, _loader.Object, CreateUiCommandFactory().Object, new LocalizationManager());
        }

        [Test]
        public void SetAsEditable_OfferedOnAReadOnlyModPack()
        {
            var root = new RootTreeNode("mymod", OpenReadOnly().Object);

            Assert.That(CreateSetPackAsEditableCommand().ShouldAdd(root), Is.True);
        }

        [Test]
        public void SetAsEditable_NotOfferedOnAGamePack()
        {
            var root = new RootTreeNode("mymod", OpenReadOnly(isCaPackFile: true).Object);

            Assert.That(CreateSetPackAsEditableCommand().ShouldAdd(root), Is.False);
        }

        [Test]
        public void SetAsEditable_NotOfferedOnAPackTheGameManifestLists()
        {
            _loader.Setup(x => x.IsCaPack(_packPath)).Returns(true);
            var root = new RootTreeNode("mymod", OpenReadOnly().Object);

            Assert.That(CreateSetPackAsEditableCommand().ShouldAdd(root), Is.False);
        }

        [Test]
        public void SetAsEditable_NotOfferedOnAPackAlreadyEditable()
        {
            var container = OpenReadOnly();
            container.SetupGet(x => x.IsReadOnly).Returns(false);
            var root = new RootTreeNode("mymod", container.Object);

            Assert.That(CreateSetPackAsEditableCommand().ShouldAdd(root), Is.False);
        }

        [Test]
        public void SetAsEditable_NotOfferedOnAProject()
        {
            var root = new RootTreeNode("mymod", OpenReadOnly(containerType: PackFileContainerType.SystemFolder).Object);

            Assert.That(CreateSetPackAsEditableCommand().ShouldAdd(root), Is.False);
        }

        [Test]
        public void SetAsEditable_NotOfferedOnAFolder()
        {
            var root = new RootTreeNode("mymod", OpenReadOnly().Object);
            var folder = new TreeNode("db", NodeType.Directory, root);
            root.AddChild(folder);

            Assert.That(CreateSetPackAsEditableCommand().ShouldAdd(folder), Is.False);
        }

        private SetPackAsReadOnlyCommand CreateSetPackAsReadOnlyCommand()
        {
            var uiCommandFactory = new Mock<IUiCommandFactory>();
            uiCommandFactory.Setup(x => x.Create(It.IsAny<Action<ImportReferencePackCommand>?>())).Returns((Action<ImportReferencePackCommand>? configure) =>
            {
                var command = new ImportReferencePackCommand(_packFileService.Object, _loader.Object, _dialogs.Object, new LocalizationManager());
                configure?.Invoke(command);
                return command;
            });
            return new SetPackAsReadOnlyCommand(_packFileService.Object, uiCommandFactory.Object, _dialogs.Object, new LocalizationManager());
        }

        private Mock<IPackFileContainer> OpenEditable()
        {
            var container = OpenReadOnly();
            container.SetupGet(x => x.IsReadOnly).Returns(false);
            return container;
        }

        [Test]
        public void SetAsReadOnly_OfferedOnAPackBeingEditedDirectly()
        {
            Assert.That(CreateSetPackAsReadOnlyCommand().ShouldAdd(new RootTreeNode("mymod", OpenEditable().Object)), Is.True);
        }

        [Test]
        public void SetAsReadOnly_NotOfferedOnAReadOnlyPack()
        {
            Assert.That(CreateSetPackAsReadOnlyCommand().ShouldAdd(new RootTreeNode("mymod", OpenReadOnly().Object)), Is.False);
        }

        [Test]
        public void SetAsReadOnly_NotOfferedOnANewPackWithoutAFile()
        {
            var container = OpenEditable();
            container.SetupGet(x => x.SystemFilePath).Returns((string)null!);

            Assert.That(CreateSetPackAsReadOnlyCommand().ShouldAdd(new RootTreeNode("mymod", container.Object)), Is.False);
        }

        [Test]
        public void SetAsReadOnly_NotOfferedOnAProject()
        {
            var container = OpenEditable();
            container.SetupGet(x => x.ContainerType).Returns(PackFileContainerType.SystemFolder);

            Assert.That(CreateSetPackAsReadOnlyCommand().ShouldAdd(new RootTreeNode("mymod", container.Object)), Is.False);
        }

        [Test]
        public void SetAsReadOnly_ClosesThePack_OpensItReadOnly()
        {
            var readOnly = new Mock<IPackFileContainer>().Object;
            _loader.Setup(x => x.CreateFromPackFile(PackFileContainerType.Normal, _packPath, true)).Returns(readOnly);
            var container = OpenEditable();
            var command = CreateSetPackAsReadOnlyCommand();
            command.Configure(new RootTreeNode("mymod", container.Object));

            command.Execute();

            _packFileService.Verify(x => x.UnloadPackContainer(container.Object), Times.Once);
            _packFileService.Verify(x => x.AddContainer(readOnly, false), Times.Once);
        }

        [Test]
        public void SetAsReadOnly_KeptOpenWhenTheUserCancels_OpensNothing()
        {
            var container = OpenEditable();
            _packFileService.Setup(x => x.IsPackFileLoaded(_packPath)).Returns(true);
            var command = CreateSetPackAsReadOnlyCommand();
            command.Configure(new RootTreeNode("mymod", container.Object));

            command.Execute();

            _loader.VerifyNoOtherCalls();
            _packFileService.Verify(x => x.AddContainer(It.IsAny<IPackFileContainer>(), It.IsAny<bool>(), It.IsAny<bool>()), Times.Never);
        }

        [TestCase(ShowMessageBoxResult.OK, 1)]
        [TestCase(ShowMessageBoxResult.Cancel, 0)]
        public void MakeReadOnly_AsksBeforeUnsavedChangesAreDropped(ShowMessageBoxResult answer, int unloaded)
        {
            var container = OpenEditable();
            _packFileService.Setup(x => x.HasUnsavedChanges(container.Object)).Returns(true);
            _dialogs.Setup(x => x.ShowYesNoBox(It.IsAny<string>(), It.IsAny<string>())).Returns(answer);
            var command = CreateSetPackAsReadOnlyCommand();
            command.Configure(new RootTreeNode("mymod", container.Object));

            command.Execute();

            _dialogs.Verify(x => x.ShowYesNoBox("EditorManager.UnsavedChanges", It.IsAny<string>()), Times.Once);
            _packFileService.Verify(x => x.UnloadPackContainer(container.Object), Times.Exactly(unloaded));
            _packFileService.Verify(x => x.AddContainer(It.IsAny<IPackFileContainer>(), It.IsAny<bool>(), It.IsAny<bool>()), Times.Exactly(unloaded));
        }

        private CreateProjectFromPackCommand CreateProjectFromPackCommand() => new(CreateUiCommandFactory().Object, new LocalizationManager());

        [TestCase(true)]
        [TestCase(false)]
        public void CreateProjectFromPack_OfferedOnAnOpenPack(bool isReadOnly)
        {
            var container = OpenReadOnly();
            container.SetupGet(x => x.IsReadOnly).Returns(isReadOnly);

            Assert.That(CreateProjectFromPackCommand().ShouldAdd(new RootTreeNode("mymod", container.Object)), Is.True);
        }

        [Test]
        public void CreateProjectFromPack_NotOfferedOnTheGameFiles()
        {
            Assert.That(CreateProjectFromPackCommand().ShouldAdd(new RootTreeNode("mymod", OpenReadOnly(isCaPackFile: true).Object)), Is.False);
        }

        [Test]
        public void CreateProjectFromPack_NotOfferedOnAProject()
        {
            Assert.That(CreateProjectFromPackCommand().ShouldAdd(new RootTreeNode("mymod", OpenReadOnly(containerType: PackFileContainerType.SystemFolder).Object)), Is.False);
        }

        [Test]
        public void CreateProjectFromPack_NotOfferedOnANewPackWithoutAFile()
        {
            var container = OpenReadOnly();
            container.SetupGet(x => x.SystemFilePath).Returns((string)null!);

            Assert.That(CreateProjectFromPackCommand().ShouldAdd(new RootTreeNode("mymod", container.Object)), Is.False);
        }

        [Test]
        public void CreateProjectFromPack_NotOfferedOnAFolder()
        {
            var root = new RootTreeNode("mymod", OpenReadOnly().Object);
            var folder = new TreeNode("db", NodeType.Directory, root);
            root.AddChild(folder);

            Assert.That(CreateProjectFromPackCommand().ShouldAdd(folder), Is.False);
        }

        [Test]
        public void SetAsEditable_ClosesTheReadOnlyPack_OpensItForEditing()
        {
            var editable = new Mock<IPackFileContainer>().Object;
            _loader.Setup(x => x.CreateFromPackFile(PackFileContainerType.Normal, _packPath, false)).Returns(editable);
            var container = OpenReadOnly();
            var command = CreateSetPackAsEditableCommand();
            command.Configure(new RootTreeNode("mymod", container.Object));

            command.Execute();

            _packFileService.Verify(x => x.UnloadPackContainer(container.Object), Times.Once);
            _packFileService.Verify(x => x.AddContainer(editable, true), Times.Once);
        }

        [Test]
        public void SetAsEditable_KeptOpenWhenTheUserKeepsItsFiles_OpensNothing()
        {
            var container = OpenReadOnly();
            _packFileService.Setup(x => x.IsPackFileLoaded(_packPath)).Returns(true);
            var command = CreateSetPackAsEditableCommand();
            command.Configure(new RootTreeNode("mymod", container.Object));

            command.Execute();

            _loader.VerifyNoOtherCalls();
            _packFileService.Verify(x => x.AddContainer(It.IsAny<IPackFileContainer>(), It.IsAny<bool>(), It.IsAny<bool>()), Times.Never);
        }
    }
}
