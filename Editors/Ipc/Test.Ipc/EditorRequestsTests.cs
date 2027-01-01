using Editors.AnimationMeta;
using Shared.Core.Games;
using System.Text.Json;
using Editors.Ipc;
using Editors.KitbasherEditor.Interactions;
using Editors.KitbasherEditor.UiCommands;
using GameWorld.Core.Components;
using GameWorld.Core.Components.Rendering;
using GameWorld.Core.Components.Selection;
using GameWorld.Core.SceneNodes;
using Editors.KitbasherEditor.Services.SceneSaving;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.Core.PackFiles.Utility;
using Shared.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Xna.Framework;
using Shared.Core.Commands;
using Shared.Core.Editors;
using Shared.Core.Events;
using Test.TestingUtility.Shared;
using Test.TestingUtility.TestUtility;

namespace Test.Ipc
{
    // The editor actions, sent through the handler the pipe calls, against a real Kitbash editor with Karl loaded.
    // Each test checks what changed inside the editor, not only the reply.
    public class EditorRequestsTests
    {
        const string KarlRmv = @"variantmeshes\wh_variantmodels\hu1\emp\emp_karl_franz\emp_karl_franz.rigid_model_v2";

        AssetEditorTestRunner _runner = null!;

        [TearDown]
        public void DisposeRunner() => _runner.Dispose();
        IIpcRequestHandler _handler = null!;
        Rmv2MeshNode _mesh = null!;

        [SetUp]
        public void OpenKarl()
        {
            _runner = new AssetEditorTestRunner([new IpcPlugin(), new MetaEditorPlugin()], forceValidateServiceScopes: false);
            _runner.CreateCaContainer();
            _runner.LoadPackFile(PathHelper.GetDataFile("Karl_and_celestialgeneral.pack"), true);
            _runner.CommandFactory.Create<OpenEditorCommand>().Execute(_runner.PackFileService.FindFile(KarlRmv)!);
            _handler = _runner.ServiceProvider.GetRequiredService<IIpcRequestHandler>();

            var main = Service<SceneManager>().GetNodeByName<MainEditableNode>(SpecialNodes.EditableModel)!;
            _mesh = SceneNodeHelper.GetChildrenOfType<Rmv2MeshNode>(main).First();
        }

        T Service<T>() where T : notnull => _runner.GetRequiredServiceInCurrentEditorScope<T>();
        IpcResponse Send(IpcRequest request) => _handler.HandleAsync(request, CancellationToken.None).GetAwaiter().GetResult();
        List<ISelectable> Selected() => (Service<SelectionManager>().GetState() as ObjectSelectionState)?.CurrentSelection() ?? [];

        [Test]
        public void Editors_ListsTheKitbashTab_AsCurrent()
        {
            var reply = Send(new IpcRequest { Action = "editors" });

            var editors = (List<EditorRequests.EditorInfo>)reply.Data!;
            Assert.That(editors, Has.Count.EqualTo(1));
            Assert.That(editors[0].Type, Is.EqualTo("KitbasherViewModel"));
            Assert.That(editors[0].Current, Is.True);
        }

        [Test]
        public void Scene_ListsEachNodeOnce_WithItsPathAndCounts()
        {
            var reply = Send(new IpcRequest { Action = "scene" });

            var nodes = (List<EditorRequests.SceneNodeInfo>)reply.Data!;
            Assert.That(nodes.Select(x => x.Id).Distinct().Count(), Is.EqualTo(nodes.Count), "an id appears twice");
            var mesh = nodes.Single(x => x.Id == _mesh.Id);
            Assert.That(mesh.Path, Does.StartWith("Root/Editable Model/"));
            Assert.That(mesh.Path, Does.EndWith("/" + _mesh.Name));
            Assert.That(mesh.Vertices, Is.EqualTo(_mesh.Geometry.VertexCount()));
            Assert.That(mesh.Faces, Is.EqualTo(_mesh.Geometry.GetIndexCount() / 3));

            // The Python side reads these names off the wire.
            var json = JsonSerializer.Serialize(reply, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
            Assert.That(json, Does.Contain("\"data\":[{\"id\":"));
            Assert.That(json, Does.Contain("\"vertices\":"));
        }

        [Test]
        public void Scene_ListsOneLod_OrOnlyWhatThePathsHold()
        {
            List<EditorRequests.SceneNodeInfo> Nodes(IpcRequest request) => (List<EditorRequests.SceneNodeInfo>)Send(request).Data!;
            var all = Nodes(new IpcRequest { Action = "scene" });
            Assert.That(all.Count(x => x.Type == "Rmv2LodNode"), Is.GreaterThan(1));

            var first = Nodes(new IpcRequest { Action = "scene", Lod = 0 });
            Assert.That(first.Count(x => x.Type == "Rmv2LodNode"), Is.EqualTo(1));
            Assert.That(first.Select(x => x.Id), Does.Contain(_mesh.Id));
            Assert.That(first, Has.Count.LessThan(all.Count));

            var heads = Nodes(new IpcRequest { Action = "scene", Contains = "KARL_FRANZ_HEAD" });
            Assert.That(heads.Select(x => x.Id), Is.EquivalentTo(all.Where(x => x.Path.Contains("karl_franz_head")).Select(x => x.Id)).And.Not.Empty);
        }

        [TestCase("undo", null)]
        [TestCase("command", "UndoCommand")]
        public void Undo_TakesBackOneStep_AndSaysWhenThereIsNone(string action, string? name)
        {
            var undo = new IpcRequest { Action = action, Name = name };
            Assert.That(Send(undo).Error, Does.StartWith("Nothing to undo"));

            Send(new IpcRequest { Action = "visible", Nodes = [_mesh.Id], Visible = false });
            Assert.That(Send(undo).Ok, Is.True);
            Assert.That(_mesh.IsVisible, Is.True);

            Assert.That(Send(new IpcRequest { Action = "redo" }).Ok, Is.True);
            Assert.That(_mesh.IsVisible, Is.False);
            Assert.That(Send(new IpcRequest { Action = "redo" }).Error, Does.StartWith("Nothing to redo"));
        }

        [Test]
        public void Select_ById_ThenWithNoNodes_Clears()
        {
            Assert.That(Send(new IpcRequest { Action = "select", Nodes = [_mesh.Id] }).Ok, Is.True);
            Assert.That(Selected(), Is.EqualTo(new[] { _mesh }));
            Assert.That(Send(new IpcRequest { Action = "scene" }).Data, Has.Some.Matches<EditorRequests.SceneNodeInfo>(x => x.Id == _mesh.Id && x.Selected));

            Send(new IpcRequest { Action = "select", Nodes = [] });
            Assert.That(Selected(), Is.Empty);
        }

        [Test]
        public void Select_ByAName_SharedByEveryLod_IsRefused_AndNamesTheIds()
        {
            var nodes = (List<EditorRequests.SceneNodeInfo>)Send(new IpcRequest { Action = "scene" }).Data!;
            var shared = nodes.GroupBy(x => x.Path.Split('/').Last()).First(g => g.Count() > 1 && g.All(x => x.Vertices != null));

            var reply = Send(new IpcRequest { Action = "select", Nodes = [shared.Key] });

            Assert.That(reply.Ok, Is.False);
            foreach (var node in shared)
                Assert.That(reply.Error, Does.Contain(node.Id));
            Assert.That(Selected(), Is.Empty);
        }

        [Test]
        public void Visible_HidesAndShows()
        {
            Send(new IpcRequest { Action = "visible", Nodes = [_mesh.Id], Visible = false });
            Assert.That(_mesh.IsVisible, Is.False);
            Send(new IpcRequest { Action = "visible", Nodes = [_mesh.Id], Visible = true });
            Assert.That(_mesh.IsVisible, Is.True);
        }

        [Test]
        public void Visible_IsOneUndoStep_ThatPutsBackWhatEachNodeHad()
        {
            var main = Service<SceneManager>().GetNodeByName<MainEditableNode>(SpecialNodes.EditableModel)!;
            var other = SceneNodeHelper.GetChildrenOfType<Rmv2MeshNode>(main).First(x => x != _mesh);
            other.IsVisible = false;

            Send(new IpcRequest { Action = "visible", Nodes = [_mesh.Id, other.Id], Visible = false });
            Assert.That(_mesh.IsVisible, Is.False);

            Assert.That(Send(new IpcRequest { Action = "command", Name = "UndoCommand" }).Ok, Is.True);
            Assert.That(_mesh.IsVisible, Is.True, "undo did not show the mesh it hid");
            Assert.That(other.IsVisible, Is.False, "undo showed a mesh that was hidden before");
        }

        [Test]
        public void Select_AReferenceMesh_IsRefused_AsTheViewportRefusesIt()
        {
            Service<IUiCommandFactory>().Create<ImportReferenceMeshCommand>(x => x.Configure(KarlRmv)).Execute();
            var references = Service<SceneManager>().GetNodeByName<GroupNode>(SpecialNodes.ReferenceMeshs)!;
            var reference = SceneNodeHelper.GetChildrenOfType<Rmv2MeshNode>(references).First();

            var reply = Send(new IpcRequest { Action = "select", Nodes = [reference.Id] });

            Assert.That(reply.Ok, Is.False);
            Assert.That(reply.Error, Does.Contain(reference.Id));
            Assert.That(Selected(), Is.Empty);
        }

        [Test]
        public void Transform_OfAPartLockedAfterItWasSelected_IsRefused_AndMovesNothing()
        {
            var before = _mesh.Geometry.GetVertexById(0);
            Send(new IpcRequest { Action = "select", Nodes = [_mesh.Id] });
            _mesh.IsSelectable = false;

            var reply = Send(new IpcRequest { Action = "transform", Translate = [1, 0, 0] });

            Assert.That(reply.Ok, Is.False);
            Assert.That(reply.Error, Does.Contain(_mesh.Id));
            Assert.That(_mesh.Geometry.GetVertexById(0), Is.EqualTo(before));
        }

        [Test]
        public void Transform_MovesTheSelection_AndUndoPutsItBack()
        {
            var before = _mesh.Geometry.GetVertexById(0);
            Send(new IpcRequest { Action = "select", Nodes = [_mesh.Id] });

            var reply = Send(new IpcRequest { Action = "transform", Translate = [1, 0, 0] });

            Assert.That(reply.Ok, Is.True, reply.Error);
            Assert.That(Vector3.Distance(_mesh.Geometry.GetVertexById(0), before + Vector3.UnitX), Is.LessThan(1e-4));
            Assert.That(Send(new IpcRequest { Action = "command", Name = "UndoCommand" }).Ok, Is.True);
            Assert.That(Vector3.Distance(_mesh.Geometry.GetVertexById(0), before), Is.LessThan(1e-4));
        }

        [Test]
        public void Transform_WithNothingSelected_IsRefused()
        {
            var before = _mesh.Geometry.GetVertexById(0);
            var reply = Send(new IpcRequest { Action = "transform", Translate = [1, 0, 0] });

            Assert.That(reply.Ok, Is.False);
            Assert.That(reply.Error, Does.Contain("Nothing is selected"));
            Assert.That(_mesh.Geometry.GetVertexById(0), Is.EqualTo(before));
        }

        [Test]
        public void Command_WithNoName_ListsTheToolbar_AndByName_RunsIt()
        {
            var names = (List<string>)Send(new IpcRequest { Action = "command" }).Data!;
            Assert.That(names, Is.SupersetOf(new[] { "DeleteObjectCommand", "OpenUvEditorCommand", "SaveCommand", "UndoCommand" }));

            Send(new IpcRequest { Action = "select", Nodes = [_mesh.Id] });
            Assert.That(Send(new IpcRequest { Action = "command", Name = "deleteobjectcommand" }).Ok, Is.True);

            Assert.That(Service<SceneManager>().GetEnumeratorConditional(x => x == _mesh), Is.Empty, "the mesh is still in the scene");
        }

        [Test]
        public void EditsWhileTheUvEditorOwnsAMesh_AreRefusedRatherThanDropped()
        {
            MoveTheMesh();
            var moved = _mesh.Geometry.GetVertexById(0);

            using (Service<KitbashToolLock>().TryAcquire(_mesh))
            {
                foreach (var request in new[]
                {
                    new IpcRequest { Action = "select", Nodes = [_mesh.Id] },
                    new IpcRequest { Action = "visible", Nodes = [_mesh.Id], Visible = false },
                    new IpcRequest { Action = "transform", Translate = [1, 0, 0] },
                    new IpcRequest { Action = "command", Name = "DeleteObjectCommand" },
                })
                    Assert.That(Send(request).Error, Does.Contain("UV editor"), request.Action);
                Assert.That(Send(new IpcRequest { Action = "command", Name = "FocusCameraCommand" }).Ok, Is.True);
            }

            Assert.That(_mesh.Geometry.GetVertexById(0), Is.EqualTo(moved));
            Assert.That(Send(new IpcRequest { Action = "command", Name = "UndoCommand" }).Ok, Is.True);
        }

        List<EditorRequests.EditorInfo> Editors() => (List<EditorRequests.EditorInfo>)Send(new IpcRequest { Action = "editors" }).Data!;

        void MoveTheMesh()
        {
            Send(new IpcRequest { Action = "select", Nodes = [_mesh.Id] });
            Assert.That(Send(new IpcRequest { Action = "transform", Translate = [1, 0, 0] }).Ok, Is.True);
        }

        [Test]
        public void Close_WithUnsavedChanges_IsRefused_UntilDiscardSaysSo()
        {
            MoveTheMesh();

            var refused = Send(new IpcRequest { Action = "close" });
            Assert.That(refused.Ok, Is.False);
            Assert.That(refused.Error, Does.Contain("unsaved changes"));
            Assert.That(Editors(), Has.Count.EqualTo(1));

            Assert.That(Send(new IpcRequest { Action = "close", Discard = true }).Ok, Is.True);
            Assert.That(Editors(), Is.Empty);
        }

        [Test]
        public void Save_WithNoProjectOrPackOpen_IsRefused()
        {
            MoveTheMesh();
            _runner.PackFileService.SetActiveContainer(null);

            var refused = Send(new IpcRequest { Action = "save" });

            Assert.That((refused.Ok, refused.Error), Is.EqualTo((false, "No project or pack is open to save into")));
        }

        [Test]
        public void Save_SaysWhichFilesItOverwrote()
        {
            var settings = Service<GeometrySaveSettings>();
            settings.IsUserInitialized = true;
            settings.DisplayDialogOnNextSave = false;
            MoveTheMesh();
            Assert.That(Send(new IpcRequest { Action = "save" }).Ok, Is.True);
            var heard = new List<EditorSavedEvent>();
            _runner.ServiceProvider.GetRequiredService<IGlobalEventHub>().Register<EditorSavedEvent>(this, heard.Add);

            MoveTheMesh();
            Assert.That(Send(new IpcRequest { Action = "save" }).Ok, Is.True);

            Assert.That(heard.Single().OverwrittenFiles, Is.Not.Empty);
        }

        [Test]
        public void SaveThenSavePack_PutsTheMovedModelOnDisk_AndTheTabClosesWithoutDiscard()
        {
            var path = Path.Combine(Path.GetTempPath(), $"ipc_savepack_{Guid.NewGuid():N}.pack");
            var pack = _runner.PackFileService.GetActiveContainer()!;
            _runner.PackFileService.SavePackContainer(pack, path);    // gives it its file
            var settings = Service<GeometrySaveSettings>();
            settings.IsUserInitialized = true;     // no dialog, which a test cannot click
            settings.DisplayDialogOnNextSave = false;
            MoveTheMesh();
            try
            {
                var saved = Send(new IpcRequest { Action = "save" });
                Assert.That(saved.Ok, Is.True, saved.Error);
                var inMemory = pack.GetAllFiles().ToDictionary(x => x.Key, x => x.Value.DataSource.ReadData());
                Assert.That(inMemory, Is.Not.Empty, "the save wrote nothing into the active pack");

                var written = Send(new IpcRequest { Action = "savepack" });
                Assert.That(written.Ok, Is.True, written.Error);
                Assert.That(written.Pending, Is.Not.True, "the save stopped at a dialog");

                var loader = _runner.ServiceProvider.GetRequiredService<IPackFileContainerLoader>();
                var onDisk = loader.CreateFromPackFile(PackFileContainerType.Normal, path, true)!.GetAllFiles()
                    .ToDictionary(x => x.Key, x => x.Value.DataSource.ReadData());
                Assert.That(onDisk, Is.EqualTo(inMemory));

                Assert.That(Send(new IpcRequest { Action = "close" }).Ok, Is.True, "a saved tab has nothing to discard");
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void SavePack_WithNoEditablePack_IsRefused()
        {
            _runner.PackFileService.SetActiveContainer(null);

            var reply = Send(new IpcRequest { Action = "savepack" });

            Assert.That(reply.Ok, Is.False);
            Assert.That(reply.Error, Does.Contain("No pack is active"));
        }

        [Test]
        public void Camera_SetsInDegrees_AndReadsBack()
        {
            var reply = Send(new IpcRequest { Action = "camera", Yaw = 90, Zoom = 7, LookAt = [0, 1, 0] });

            var camera = Service<ArcBallCamera>();
            Assert.That(camera.Yaw, Is.EqualTo(MathHelper.PiOver2).Within(1e-5));
            Assert.That(camera.Zoom, Is.EqualTo(7));
            Assert.That(camera.LookAt, Is.EqualTo(new Vector3(0, 1, 0)));
            Assert.That(JsonSerializer.Serialize(reply.Data), Does.Contain("\"yaw\":90"));
        }

        [Test]
        public void AWsmodel_StillOpensInKitbash_InAHiddenCopy()
        {
            using var hidden = Shared.Ui.Common.BackgroundMode.Start();

            var reply = Send(new IpcRequest { Action = "open", Path = KarlRmv.Replace(".rigid_model_v2", ".wsmodel"), BringToFront = false });

            Assert.That(reply.Ok, Is.True, reply.Error);
            Assert.That(((List<EditorRequests.EditorInfo>)Send(new IpcRequest { Action = "editors" }).Data!).Select(x => x.Type), Is.EqualTo(new[] { "KitbasherViewModel", "KitbasherViewModel" }));
        }

        IpcResponse SendAndDraw(IpcRequest request) => Drawn.Send(_handler, Service<GameWorld.Core.WpfWindow.IWpfGame>(), request);

        [Test]
        public void Render_SavesThe3DViewFromEachAngle_AndPutsTheCameraBack()
        {
            var camera = Service<ArcBallCamera>();
            var before = camera.CaptureNavigationState();

            var reply = SendAndDraw(new IpcRequest { Action = "render", Size = 160, Views = [new() { Yaw = 0, Pitch = 10 }, new() { Yaw = 180, Pitch = 10 }, new() { Yaw = 0, Pitch = 10 }] });

            Assert.That(reply.Ok, Is.True, reply.Error);
            var views = (List<EditorRequests.RenderedView>)reply.Data!;
            try
            {
                Assert.That(views.Select(x => (Math.Round(x.Yaw), Math.Round(x.Pitch))), Is.EqualTo(new[] { (0d, 10d), (180d, 10d), (0d, 10d) }));
                var pictures = views.Select(x => Drawn.Pixels(x.File)).ToList();
                Assert.That(pictures.Select(x => (x.Width, x.Bgra.Length)), Is.All.EqualTo((160, 160 * 120 * 4)));
                Assert.That(Drawn.Changed(pictures[0], pictures[1]), Is.GreaterThan(500), "the back is drawn as the front");
                Assert.That(Drawn.Changed(pictures[0], pictures[2]), Is.LessThan(50), "the same angle gives another picture");
                Assert.That(camera.CaptureNavigationState(), Is.EqualTo(before));
            }
            finally
            {
                foreach (var view in views)
                    File.Delete(view.File);
            }
        }

        [Test]
        public void Render_WithNoFrameDrawn_FailsAndPutsTheCameraBack()
        {
            var before = Service<ArcBallCamera>().CaptureNavigationState();
            var requests = _runner.ServiceProvider.GetRequiredService<EditorRequests>();
            requests.FrameTimeout = TimeSpan.FromMilliseconds(50);

            var reply = requests.RenderAsync(new IpcRequest { Action = "render", Views = [new() { Yaw = 90 }] }).GetAwaiter().GetResult();

            Assert.That((reply.Ok, reply.Error), Is.EqualTo((false, "The 3D view drew no frame in 0.05 s")));
            Assert.That(Service<ArcBallCamera>().CaptureNavigationState(), Is.EqualTo(before));
        }

        [Test]
        public void Render_OfAFrame_WhereNothingPlays_IsRefused()
        {
            var reply = Send(new IpcRequest { Action = "render", Views = [new() { Frame = 0 }] });

            Assert.That((reply.Ok, reply.Error), Is.EqualTo((false, "emp_karl_franz.rigid_model_v2 plays no animation, so a view of it has no frame")));
        }

        [Test]
        public void Render_OfAFrame_InKitbash_ShowsItsAnimationThere_AndGoesBack()
        {
            var animation = Service<Editors.KitbasherEditor.Core.Animation.AnimationControllerViewModel>();
            animation.IsEnabled = true;
            animation.SelectedAnimation = animation.AnimationsForCurrentSkeleton.First(x => x.AnimationFile.EndsWith("hu1_2hh_stand_idle_01.anim"));
            var player = Service<Editors.KitbasherEditor.Core.RootScene.KitbasherRootScene>().Player;
            player.Pause();
            player.CurrentFrame = 7;

            var reply = SendAndDraw(new IpcRequest { Action = "render", Size = 64, Views = [new() { Frame = 30 }, new()] });

            Assert.That(reply.Ok, Is.True, reply.Error);
            var views = (List<EditorRequests.RenderedView>)reply.Data!;
            views.ForEach(x => File.Delete(x.File));
            Assert.That(views.Select(x => x.Frame), Is.EqualTo(new int?[] { 30, 7 }), "a view with no frame shows the one the tab was on");
            Assert.That((player.CurrentFrame, player.IsPlaying), Is.EqualTo((7, false)));
        }

        [Test]
        public void Render_OfALod_ShowsThatLod_AndPutsTheSceneBack()
        {
            var root = Service<SceneManager>().RootNode;
            var lods = new List<Rmv2LodNode>();
            root.ForeachNodeRecursive(x => { if (x is Rmv2LodNode lod) lods.Add(lod); });
            Assert.That(lods.Select(x => x.LodValue).Distinct().Count(), Is.GreaterThan(1), "the model has more than one LOD to tell apart");
            var before = lods.Select(x => x.IsVisible).ToList();
            var shown = new List<string>();
            foreach (var lod in lods)
                lod.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ISceneNode.IsVisible)) shown.Add($"{lod.LodValue}:{lod.IsVisible}"); };

            var reply = SendAndDraw(new IpcRequest { Action = "render", Size = 160, Views = [new() { Lod = 0 }, new() { Lod = 3 }, new() { Lod = 0 }] });

            Assert.That(reply.Ok, Is.True, reply.Error);
            var views = (List<EditorRequests.RenderedView>)reply.Data!;
            try
            {
                var pictures = views.Select(x => Drawn.Pixels(x.File)).ToList();
                Assert.That(Drawn.Changed(pictures[0], pictures[1]), Is.GreaterThan(50), "LOD 3 is drawn as LOD 0");
                Assert.That(Drawn.Changed(pictures[0], pictures[2]), Is.LessThan(50), "LOD 0 is drawn two ways");
                Assert.That(shown, Does.Contain("3:True"));
                Assert.That(lods.Select(x => x.IsVisible), Is.EqualTo(before));
                Assert.That(Service<Editors.KitbasherEditor.Core.KitbasherViewModel>().HasUnsavedChanges, Is.False);
            }
            finally
            {
                foreach (var view in views)
                    File.Delete(view.File);
            }
        }

        [Test]
        public void Render_OfALodTheSceneHasNot_IsRefused()
        {
            var reply = Send(new IpcRequest { Action = "render", Views = [new() { Lod = 9 }] });

            Assert.That((reply.Ok, reply.Error), Is.EqualTo((false, "No LOD 9 in emp_karl_franz.rigid_model_v2; it shows LOD 0, 1, 2, 3")));
        }

        [TestCase(63), TestCase(4097)]
        public void Render_RefusesASizeOutOfRange(int size)
        {
            var reply = Send(new IpcRequest { Action = "render", Size = size });

            Assert.That((reply.Ok, reply.Error), Is.EqualTo((false, "size must be 64 to 4096")));
        }

        [Test]
        public void Render_RefusesAViewWhoseLookAtIsNotAPoint()
        {
            var reply = Send(new IpcRequest { Action = "render", Views = [new() { LookAt = [1, 2] }] });

            Assert.That((reply.Ok, reply.Error), Is.EqualTo((false, "lookAt must be [x, y, z]")));
        }

        [Test]
        public void AnEditorThatIsNotOpen_IsNamed()
        {
            var reply = Send(new IpcRequest { Action = "scene", Editor = 3 });

            Assert.That(reply.Ok, Is.False);
            Assert.That(reply.Error, Is.EqualTo("No editor 3; 1 are open, 0 to 0"));
        }

        [Test]
        public void AnEditorWithNoScene_IsRefused_BeforeOneIsBuiltForIt()
        {
            var material = @"variantmeshes\wh_variantmodels\hu1\emp\emp_karl_franz\materials\emp_karl_franz_body_01_weighted2_alpha_off.xml.material";
            _runner.CommandFactory.Create<OpenEditorCommand>().Execute(_runner.PackFileService.FindFile(material)!);
            var editors = (List<EditorRequests.EditorInfo>)Send(new IpcRequest { Action = "editors" }).Data!;
            Assert.That(editors, Has.Count.EqualTo(2));

            foreach (var action in new[] { "scene", "camera", "render" })
            {
                var reply = Send(new IpcRequest { Action = action, Editor = 1 });

                Assert.That(reply.Ok, Is.False, action);
                Assert.That(reply.Error, Does.EndWith("has no 3D scene"), action);
            }
        }

        [Test]
        public async Task ACommandStillRunning_AnswersPending_InsteadOfHoldingThePipe()
        {
            var handler = new IpcRequestHandler(null!, null!, null!, null!, new EditorRequests(null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!), new NeverDispatcher());

            var request = handler.HandleAsync(new IpcRequest { Action = "command", Name = "SaveCommand" }, CancellationToken.None);
            Assert.That(await Task.WhenAny(request, Task.Delay(TimeSpan.FromSeconds(30))), Is.SameAs(request), "the reply waited for the UI thread");

            var reply = await request;
            Assert.That(reply.Ok, Is.True);
            Assert.That(reply.Pending, Is.True);
        }

        // The UI thread busy behind a modal dialog: the work never finishes while the request waits.
        class NeverDispatcher : IUiDispatcher
        {
            public Task<T> InvokeAsync<T>(Func<T> action, CancellationToken cancellationToken) => new TaskCompletionSource<T>().Task;
        }
    }
}
