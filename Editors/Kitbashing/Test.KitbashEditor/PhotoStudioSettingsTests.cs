using System.IO;
using System.Text;
using System.Text.Json;
using Editors.KitbasherEditor.ChildEditors.PhotoStudio;
using GameWorld.Core.Components.Rendering;
using GameWorld.Core.Rendering.Sky;
using GameWorld.Core.WpfWindow;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Shared.Core.Services;
using Test.TestingUtility.Shared;

namespace Test.KitbashEditor
{
    [Apartment(ApartmentState.STA)]
    public class PhotoStudioSettingsTests
    {
        AssetEditorTestRunner _runner = null!;
        IServiceScope _scope = null!;
        RenderEngineComponent _engine = null!;
        SceneRenderParametersStore _store = null!;
        ArcBallCamera _camera = null!;
        string _file = null!;

        [SetUp]
        public void Setup()
        {
            _runner = new AssetEditorTestRunner([]);
            _scope = _runner.ServiceProvider.CreateScope();
            var game = _scope.ServiceProvider.GetRequiredService<IWpfGame>();
            _camera = game.AddComponent(_scope.ServiceProvider.GetRequiredService<ArcBallCamera>());
            _engine = game.AddComponent(_scope.ServiceProvider.GetRequiredService<RenderEngineComponent>());
            _store = _scope.ServiceProvider.GetRequiredService<SceneRenderParametersStore>();
            _file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".hdr");
            File.WriteAllBytes(_file, [.. Encoding.ASCII.GetBytes("#?RADIANCE\nFORMAT=32-bit_rle_rgbe\n\n-Y 2 +X 4\n"), .. Enumerable.Repeat((byte)128, 32)]);
        }

        [TearDown]
        public void TearDown()
        {
            _scope.Dispose();
            _runner.Dispose();
            File.Delete(_file);
        }

        PhotoStudioViewModel Open() => new(_engine, _store, _camera, Mock.Of<IStandardDialogs>());

        static PhotoStuidoSettings Saved(PhotoStudioViewModel studio) => JsonSerializer.Deserialize<PhotoStuidoSettings>(JsonSerializer.Serialize(studio.GetSettings()))!;

        [Test]
        public void ASetupBringsBackTheLightAndTheSky()
        {
            _engine.SetSky(SkySource.OnDisk(_file));
            (_store.EnvLightRotationDegrees_Y, _store.EnvironmentIntensity, _store.DirectLightIntensity, _store.ShowSky, _store.LightIntensityMult) = (70, 2, 0, false, 1.5f);
            var setup = Saved(Open());

            _engine.SetSky(null);
            (_store.EnvLightRotationDegrees_Y, _store.EnvironmentIntensity, _store.DirectLightIntensity, _store.ShowSky, _store.LightIntensityMult) = (0, 1, 1, true, 1);
            var studio = Open();
            studio.Apply(setup);
            Assert.That((_store.EnvLightRotationDegrees_Y, _store.EnvironmentIntensity, _store.DirectLightIntensity, _store.ShowSky, _store.LightIntensityMult), Is.EqualTo((70f, 2f, 0f, false, 1.5f)));
            Assert.That(_engine.Sky, Is.EqualTo(SkySource.OnDisk(_file)));
            Assert.That((studio.EnvLightRotationY, studio.LightIntensity), Is.EqualTo((70f, 1.5f)));
        }

        // The rotation did nothing when these were saved, and 20 was its default.
        [Test]
        public void AnOldSetupLooksAsItDid()
        {
            Open().Apply(JsonSerializer.Deserialize<PhotoStuidoSettings>("""{ "LightIntensity": 1.5, "EnvLightRotationY": 20, "DirectLightRotationY": 30 }""")!);
            Assert.That((_store.LightIntensityMult, _store.DirLightRotationDegrees_Y), Is.EqualTo((1.5f, 30f)));
            Assert.That((_store.EnvLightRotationDegrees_Y, _store.EnvironmentIntensity, _store.DirectLightIntensity, _store.ShowSky), Is.EqualTo((0f, 1f, 1f, true)));
        }

        [Test]
        public void ASetupDoesNotOpenASkyOnAnotherComputer([Values(@"\\nowhere.invalid\share\sky.hdr", "//nowhere.invalid/share/sky.hdr")] string path)
        {
            var setup = Saved(Open());
            (setup.Sky, setup.LightIntensity) = (SkySource.OnDisk(path), 2);
            Assert.That(() => Open().Apply(setup), Throws.InstanceOf<InvalidDataException>().With.Message.Contains("another computer"));
            Assert.That((_engine.Sky, _store.LightIntensityMult), Is.EqualTo(((SkySource?)null, 2f)), "the rest of the setup still applies");
        }

        [Test]
        public void ChangingOneValueLeavesTheOthersAsTheyAreNow()
        {
            var studio = Open();
            _store.EnvLightRotationDegrees_Y = 45;
            studio.LightIntensity = 3;
            Assert.That((_store.LightIntensityMult, _store.EnvLightRotationDegrees_Y), Is.EqualTo((3f, 45f)));
            Assert.That(studio.GetSettings().EnvironmentRotationY, Is.EqualTo(45));
        }
    }
}
