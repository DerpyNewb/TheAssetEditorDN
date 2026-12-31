using Editors.AnimationMeta;
using System.Text;
using Editors.Ipc;
using Microsoft.Extensions.DependencyInjection;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using GameWorld.Core.Components.Rendering;
using Shared.Core.Editors;
using Shared.Ui.Common;
using Test.TestingUtility.Shared;

namespace Test.Ipc
{
    // open with "openWith", through the handler the pipe calls and the real executor and editor database. A model used to
    // go to Kitbash whatever was asked, so SuperView and the grids could not be driven over the pipe.
    public class OpenWithTests
    {
        const string WsModel = @"variantmeshes\derpy\derpy_test.wsmodel";
        const string Vfx = @"vfx\derpy_fx.xml";

        AssetEditorTestRunner _runner = null!;

        [TearDown]
        public void DisposeRunner() => _runner.Dispose();
        IIpcRequestHandler _handler = null!;

        [SetUp]
        public void Setup()
        {
            _runner = new AssetEditorTestRunner([new IpcPlugin(), new MetaEditorPlugin(), new Editors.SuperView.SuperViewPlugin(), new Editors.VfxEditor.VfxEditorPlugin()], forceValidateServiceScopes: false);
            _runner.CreateCaContainer();
            var pack = _runner.CreateOutputPack();
            _runner.PackFileService.AddFilesToPack(pack, [new NewPackFileEntry(@"variantmeshes\derpy",
                PackFile.CreateFromBytes("derpy_test.wsmodel", Encoding.UTF8.GetBytes("<model version=\"1\"></model>"))),
                new NewPackFileEntry("vfx", PackFile.CreateFromBytes("derpy_fx.xml", Encoding.UTF8.GetBytes("<effect></effect>")))]);
            _handler = _runner.ServiceProvider.GetRequiredService<IIpcRequestHandler>();
        }

        IpcResponse Send(IpcRequest request) => _handler.HandleAsync(request, CancellationToken.None).GetAwaiter().GetResult();
        IList<IEditor> Editors() => _runner.ServiceProvider.GetRequiredService<IEditorManager>().GetAllEditors();

        [Test]
        public void AWsmodel_OpensInTheEditorNamed_NotInKitbash()
        {
            var reply = Send(new IpcRequest { Action = "open", Path = WsModel, OpenWith = "xml", BringToFront = false });

            Assert.That(reply.Ok, Is.True, reply.Error);
            Assert.That(Editors(), Has.Count.EqualTo(1));
            Assert.That(Editors()[0].GetType().Name, Does.StartWith("TextEditorViewModel"));
        }

        [Test]
        public void AnEditorThatCannotOpenTheFile_IsRefused_AndNamesTheOnesThatCan()
        {
            var reply = Send(new IpcRequest { Action = "open", Path = WsModel, OpenWith = "Texture", BringToFront = false });

            Assert.That(reply.Ok, Is.False);
            Assert.That(reply.Error, Does.Contain("Kitbash_Editor").And.Contain("XML_Editor"));
            Assert.That(Editors(), Is.Empty);
        }

        [TestCase("SuperView", "SuperView_Editor")]
        [TestCase("superview_editor", "SuperView_Editor")]
        [TestCase("VariantMesh", "VariantMesh_Editor")]
        [TestCase("XML_VariantMesh_Editor", "XML_VariantMesh_Editor")]
        [TestCase("Kitbash", "Kitbash_Editor")]
        public void EditorNames_ReadWithOrWithoutTheEditorSuffix(string name, string expected)
        {
            var editors = _runner.ServiceProvider.GetRequiredService<IEditorDatabase>().GetEditorInfos().Select(x => x.Id);
            Assert.That(IpcRequestHandler.ParseEditor(name, editors)?.Value, Is.EqualTo(expected));
        }

        [Test]
        public void AFileSeveralEditorsCanOpen_IsRefusedByAHiddenCopy_AndNamesThem()
        {
            using var hidden = BackgroundMode.Start();

            var reply = Send(new IpcRequest { Action = "open", Path = Vfx, BringToFront = false });

            Assert.That(reply.Ok, Is.False);
            Assert.That(reply.Error, Does.Contain("openWith").And.Contain("Vfx_Editor").And.Contain("XML_Editor"));
            Assert.That(Editors(), Is.Empty);
        }

        [Test]
        public void Camera_WorksInTheVfxEditor()
        {
            Assert.That(Send(new IpcRequest { Action = "open", Path = Vfx, OpenWith = "Vfx", BringToFront = false }).Ok, Is.True);

            var reply = Send(new IpcRequest { Action = "camera", Yaw = 180, Zoom = 7 });

            Assert.That(reply.Ok, Is.True, reply.Error);
            var camera = _runner.GetRequiredServiceInCurrentEditorScope<ArcBallCamera>();
            Assert.That((camera.Yaw, camera.Zoom), Is.EqualTo((MathF.PI, 7f)));
        }

        [Test]
        public void AnUnknownEditorName_IsRefused_BeforeAnythingOpens()
        {
            var reply = Send(new IpcRequest { Action = "open", Path = WsModel, OpenWith = "Paint", BringToFront = false });

            Assert.That(reply.Ok, Is.False);
            Assert.That(reply.Error, Does.Contain("No editor \"Paint\"").And.Contain("SuperView_Editor"));
            Assert.That(Editors(), Is.Empty);
        }
    }
}
