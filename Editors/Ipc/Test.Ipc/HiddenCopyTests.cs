using Editors.Ipc;
using Moq;
using Shared.Core.Services;
using Shared.Ui.Common;

namespace Test.Ipc
{
    public class HiddenCopyTests
    {
        [Test]
        public async Task AMissingFile_ShowsNoBox_InAHiddenCopy()
        {
            var dialogs = new Mock<IStandardDialogs>();
            var notifier = new IpcUserNotifier(dialogs.Object);

            using (BackgroundMode.Start())
                await notifier.ShowExternalOpenFailedAsync(@"vfx\missing.xml", CancellationToken.None);
            Assert.That(dialogs.Invocations, Is.Empty);

            await notifier.ShowExternalOpenFailedAsync(@"vfx\missing.xml", CancellationToken.None);
            Assert.That(dialogs.Invocations, Has.Count.EqualTo(1), "the user's own copy still says so");
        }

        [TestCase("--background", "--instance=2", "TheAssetEditor.Ipc.Background.2")]
        [TestCase("--background", "--instance=", "TheAssetEditor.Ipc.Background")]
        [TestCase("--background", "x.pack", "TheAssetEditor.Ipc.Background")]
        public void EachInstanceNumber_HasItsOwnPipe(string first, string second, string expected)
        {
            using (BackgroundMode.Start(first, second))
            {
                Assert.That(AssetEditorIpcServer.PipeName, Is.EqualTo(expected));
                Assert.That(AssetEditorIpcServer.OwnershipMutexName, Is.EqualTo($@"Local\{expected}.Owner"));
            }
            Assert.That(AssetEditorIpcServer.PipeName, Is.EqualTo("TheAssetEditor.Ipc"));
        }
    }
}
