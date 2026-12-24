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
            app.Resources["CustomWindowStyle"] = new Style(typeof(Window));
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
