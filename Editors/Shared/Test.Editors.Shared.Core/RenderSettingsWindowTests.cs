using System.IO;
using System.Text;
using System.Windows;
using Editors.Shared.Core;
using Editors.Shared.Core.Common.RenderSettingsDialog;
using GameWorld.Core.Components.Grid;
using GameWorld.Core.Components.Rendering;
using GameWorld.Core.Rendering.Sky;
using GameWorld.Core.WpfWindow;
using Microsoft.Extensions.DependencyInjection;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Test.TestingUtility.Shared;

namespace Test.Editors.Shared.Core
{
    [Apartment(ApartmentState.STA)]
    public class RenderSettingsWindowTests
    {
        AssetEditorTestRunner _runner = null!;
        IServiceScope _scope = null!;
        RenderEngineComponent _engine = null!;
        string _folder = null!;

        [SetUp]
        public void Setup()
        {
            _runner = new AssetEditorTestRunner([new SharedEditorsPlugin()]);
            _runner.CreateCaContainer();
            var pack = _runner.CreateEmptyPackFile("skies", true);
            _runner.PackFileService.AddFilesToPack(pack, [.. new[] { "sky_a", "sky_b", "sky_c" }
                .Select(x => new NewPackFileEntry(@"skyboxes\tex", PackFile.CreateFromBytes(x + "_base_colour.dds", [1, 2, 3])))]);

            _scope = _runner.ServiceProvider.CreateScope();
            var game = _scope.ServiceProvider.GetRequiredService<IWpfGame>();
            game.AddComponent(_scope.ServiceProvider.GetRequiredService<ArcBallCamera>());
            _engine = game.AddComponent(_scope.ServiceProvider.GetRequiredService<RenderEngineComponent>());
            var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources["CustomWindowStyle"] = new Style(typeof(Window))
                { Setters = { new Setter(Window.ShowActivatedProperty, false), new Setter(Window.ShowInTaskbarProperty, false), new Setter(Window.LeftProperty, -10000.0) } };
            _folder = Directory.CreateTempSubdirectory("skies").FullName;
        }

        [TearDown]
        public void TearDown()
        {
            _scope.Dispose();
            _runner.Dispose();
            Directory.Delete(_folder, true);
        }

        string Hdr(string name)
        {
            var path = Path.Combine(_folder, name);
            File.WriteAllBytes(path, [.. Encoding.ASCII.GetBytes("#?RADIANCE\nFORMAT=32-bit_rle_rgbe\n\n-Y 2 +X 4\n"), .. Enumerable.Repeat((byte)128, 32)]);
            return path;
        }

        (RenderSettingsWindow, RenderSettingsModel) Open()
        {
            var services = _scope.ServiceProvider;
            var window = new RenderSettingsWindow(_engine, services.GetRequiredService<SceneRenderParametersStore>(), services.GetRequiredService<GridComponent>());
            return (window, (RenderSettingsModel)window.DataContext);
        }

        Window ShowOwner()
        {
            var owner = new Window { ShowActivated = false, ShowInTaskbar = false, Left = -10000 };
            owner.Show();
            return owner;
        }

        void OpenFrom(Window owner, RenderEngineComponent engine)
        {
            var services = _scope.ServiceProvider;
            RenderSettingsWindow.Open(owner, engine, services.GetRequiredService<SceneRenderParametersStore>(), services.GetRequiredService<GridComponent>());
        }

        static void Raise(Window window, string method) =>
            typeof(Window).GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(window, [EventArgs.Empty]);

        [Test]
        public void TheEditorBehindItStaysUsable()
        {
            var owner = ShowOwner();
            bool? isModal = null;
            owner.Dispatcher.BeginInvoke(() =>
            {
                isModal = System.Windows.Interop.ComponentDispatcher.IsThreadModal;
                if (isModal == true)
                    owner.OwnedWindows[0].Close();
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            try
            {
                OpenFrom(owner, _engine);
                Pump(owner);
                Assert.That((isModal, owner.OwnedWindows.Count), Is.EqualTo(((bool?)false, 1)));
            }
            finally
            {
                owner.Close();
            }
        }

        [Test]
        public void EachSceneHasOneWindow()
        {
            var owner = ShowOwner();
            try
            {
                OpenFrom(owner, _engine);
                var window = owner.OwnedWindows[0];
                window.WindowState = WindowState.Minimized;
                OpenFrom(owner, _engine);
                Assert.That((owner.OwnedWindows.Count, window.WindowState), Is.EqualTo((1, WindowState.Normal)));

                using var other = _runner.ServiceProvider.CreateScope();
                OpenFrom(owner, other.ServiceProvider.GetRequiredService<RenderEngineComponent>());
                Assert.That(owner.OwnedWindows.Count, Is.EqualTo(2));
                other.Dispose();
                Assert.That(owner.OwnedWindows.OfType<Window>(), Is.EqualTo(new[] { window }), "it closes with its editor");
            }
            finally
            {
                owner.Close();
            }
        }

        [Test]
        public void ComingBackToItShowsWhatChangedInTheScene()
        {
            var (window, model) = Open();
            var services = _scope.ServiceProvider;
            var (store, grid) = (services.GetRequiredService<SceneRenderParametersStore>(), services.GetRequiredService<GridComponent>());
            (store.LightIntensityMult, store.EnvLightRotationDegrees_Y, store.LightColour, grid.ShowGrid) = (3, 45, new(1, 0, 0), false);
            _engine.SetSky(SkySource.OnDisk(Hdr("studio.hdr")));

            Raise(window, "OnActivated");
            Assert.That((model.LightIntensity, model.EnvLightRotationY, model.LightColour.SelectedColour, model.ShowGrid, model.Environment!.Name),
                Is.EqualTo((3f, 45f, new Microsoft.Xna.Framework.Vector3(1, 0, 0), false, "studio.hdr")));

            model.ShowSky = false;
            Assert.That((store.ShowSky, store.LightIntensityMult, store.EnvLightRotationDegrees_Y, grid.ShowGrid, _engine.Sky!.Name), Is.EqualTo((false, 3f, 45f, false, "studio.hdr")));
        }

        [Test]
        public void ATypedNumberCountsOnceYouClickTheScene()
        {
            var (window, _) = Open();
            window.Show();
            try
            {
                var box = Find<System.Windows.Controls.TextBox>(window);
                System.Windows.Input.FocusManager.SetFocusedElement(window, box);
                box.Text = "2.5";
                Raise(window, "OnDeactivated");
                Assert.That(_scope.ServiceProvider.GetRequiredService<SceneRenderParametersStore>().LightIntensityMult, Is.EqualTo(2.5f));
            }
            finally
            {
                window.Close();
            }
        }

        static IEnumerable<string> Names(RenderSettingsModel model) => model.Environments.Skip(1).Select(x => x.Name);

        [Test]
        public async Task TheListHasTheSkiesInThePacks()
        {
            var (window, model) = Open();
            Assert.That((model.Environments.Count, model.Environment!.Sky, model.HasSky), Is.EqualTo((1, (SkySource?)null, false)));
            await window.ListSkies();
            Assert.That(Names(model), Is.EqualTo(new[] { "sky_a", "sky_b", "sky_c" }));
            Assert.That(model.Environment!.Sky, Is.Null, "listing them picks none");
        }

        [Test]
        public async Task AFileOfYoursIsPickedAndStillThereNextTime()
        {
            var (window, model) = Open();
            await window.ListSkies();
            var file = Hdr("studio.hdr");
            window.OpenSky(file);
            Assert.That(_engine.Sky, Is.EqualTo(SkySource.OnDisk(file)));
            Assert.That((model.Environment!.Name, model.HasSky), Is.EqualTo(("studio.hdr", true)));

            var (again, next) = Open();
            await again.ListSkies();
            Assert.That(next.Environment!.Name, Is.EqualTo("studio.hdr"));
            Assert.That(Names(next), Is.EqualTo(new[] { "studio.hdr", "sky_a", "sky_b", "sky_c" }));

            next.Environment = next.Environments[0];
            Assert.That(_engine.Sky, Is.Null);
        }

        [Test]
        public void AFileThatIsNoPanoramaSaysWhyAndChangesNothing()
        {
            var (window, model) = Open();
            var file = Hdr("studio.hdr");
            window.OpenSky(file);
            var broken = Path.Combine(_folder, "broken.hdr");
            File.WriteAllText(broken, "nothing");
            window.OpenSky(broken);
            Pump(window);
            Assert.Multiple(() =>
            {
                Assert.That(model.EnvironmentError, Does.StartWith("broken.hdr can't be read."));
                Assert.That(model.Environment!.Name, Is.EqualTo("studio.hdr"));
                Assert.That(Names(model), Is.EqualTo(new[] { "studio.hdr" }));
                Assert.That(_engine.Sky, Is.EqualTo(SkySource.OnDisk(file)));
            });
            window.OpenSky(Hdr("other.hdr"));
            Assert.That((model.EnvironmentError, _engine.Sky!.Name), Is.EqualTo(("", "other.hdr")));
        }

        [Test]
        public void TheListGoesBackAfterASkyThatCantBeRead()
        {
            var (window, model) = Open();
            (window.ShowActivated, window.ShowInTaskbar, window.Left) = (false, false, -10000);
            window.Show();
            try
            {
                Assert.That(() => { Pump(window); return model.Environments.Count; }, Is.EqualTo(4).After(5000, 20), "the window lists the skies itself");
                var list = Find<System.Windows.Controls.ComboBox>(window);
                list.SelectedIndex = 2;
                Pump(window);
                Assert.That(model.EnvironmentError, Is.Not.Empty);
                Assert.That(list.SelectedIndex, Is.Zero);
            }
            finally
            {
                window.Close();
            }
        }

        [Test]
        public void OpeningTheSameFileAgainReadsItAgain()
        {
            var (window, model) = Open();
            var file = Hdr("studio.hdr");
            window.OpenSky(file);
            File.WriteAllText(file, "nothing");
            window.OpenSky(file);
            Pump(window);
            Assert.Multiple(() =>
            {
                Assert.That(model.EnvironmentError, Does.StartWith("studio.hdr can't be read."));
                Assert.That((model.Environment!.Name, _engine.Sky!.Name), Is.EqualTo(("studio.hdr", "studio.hdr")), "the scene still has the picture it read before");
                Assert.That(Names(model), Is.EqualTo(new[] { "studio.hdr" }));
            });
            Hdr("studio.hdr");
            window.OpenSky(file);
            Assert.That(model.EnvironmentError, Is.Empty);
        }

        static void Pump(Window window) => window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);

        static T Find<T>(DependencyObject parent) where T : DependencyObject
        {
            foreach (var i in Enumerable.Range(0, System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent)))
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                if ((child as T ?? Find<T>(child)) is { } found)
                    return found;
            }
            return null!;
        }

        [Test]
        public void TheSkysSettingsReachTheScene()
        {
            var (_, model) = Open();
            (model.ShowSky, model.EnvironmentIntensity, model.DirectLightIntensity, model.EnvLightRotationY) = (false, 2, 0.5f, 90);
            var store = _scope.ServiceProvider.GetRequiredService<SceneRenderParametersStore>();
            Assert.That((store.ShowSky, store.EnvironmentIntensity, store.DirectLightIntensity, store.EnvLightRotationDegrees_Y), Is.EqualTo((false, 2f, 0.5f, 90f)));
        }
    }
}
