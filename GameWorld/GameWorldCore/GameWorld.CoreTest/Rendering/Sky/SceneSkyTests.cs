using System.IO;
using System.Runtime.InteropServices;
using GameWorld.Core.Components.Rendering;
using GameWorld.Core.Rendering;
using GameWorld.Core.Rendering.Materials.Capabilities;
using GameWorld.Core.Rendering.Sky;
using GameWorld.Core.WpfWindow;
using DirectXTexNet;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Test.TestingUtility.Shared;

namespace GameWorld.Core.Test.Rendering.Sky
{
    // Every colour of this sky says which way it lies, x, y and z as red, green and blue, so a pixel can be checked against the
    // way it looks: straight behind the model, and off a mirror.
    public class SceneSkyTests
    {
        const int Size = 64;
        AssetEditorTestRunner _runner;
        IServiceScope _scope;
        RenderEngineComponent _engine;
        ArcBallCamera _camera;
        SceneRenderParametersStore _store;
        ResourceLibrary _library;
        GraphicsDevice _device;
        string _file;
        Panorama _painted;

        [SetUp]
        public void Setup()
        {
            _runner = new AssetEditorTestRunner([]);
            _scope = _runner.ServiceProvider.CreateScope();
            (_engine, _camera, _store) = Open(_scope);
            _library = _runner.ServiceProvider.GetRequiredService<ResourceLibrary>();
            _device = _scope.ServiceProvider.GetRequiredService<IWpfGame>().GraphicsDevice;
            _file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".dds");
            Paint(256);
        }

        static (RenderEngineComponent, ArcBallCamera, SceneRenderParametersStore) Open(IServiceScope scope)
        {
            var game = scope.ServiceProvider.GetRequiredService<IWpfGame>();
            var camera = game.AddComponent(scope.ServiceProvider.GetRequiredService<ArcBallCamera>());
            return (game.AddComponent(scope.ServiceProvider.GetRequiredService<RenderEngineComponent>()), camera, scope.ServiceProvider.GetRequiredService<SceneRenderParametersStore>());
        }

        void Paint(int height)
        {
            _painted = SkyLightingTests.Paint(512, height, d => (d + Vector3.One) / 2);
            Save(_file, _painted);
        }

        static void Save(string file, Panorama sky)
        {
            using var image = TexHelper.Instance.Initialize2D(DXGI_FORMAT.R16G16B16A16_FLOAT, sky.Width, sky.Height, 1, 1, CP_FLAGS.NONE);
            Marshal.Copy(MemoryMarshal.AsBytes(sky.Pixels.AsSpan()).ToArray(), 0, image.GetPixels(), sky.Pixels.Length * 8);
            image.SaveToDDSFile(0, DDS_FLAGS.NONE, file);
        }

        [TearDown]
        public void TearDown()
        {
            _scope.Dispose();
            _runner.Dispose();
            File.Delete(_file);
        }

        int Difference(Color[] a, Color[] b) => a.Zip(b, (x, y) => Math.Max(Math.Abs(x.R - y.R), Math.Max(Math.Abs(x.G - y.G), Math.Abs(x.B - y.B)))).Max();

        IRenderItem Plate(bool metalRough = true, bool matt = false, byte roughness = 0) =>
            new Mirror(_library.GetStaticEffect(metalRough ? ShaderTypes.Pbs_MetalRough : ShaderTypes.Pbr_SpecGloss), _device, metalRough) { Matt = matt, Roughness = roughness };

        // A screenshot leaves out the overlays, which used to put back the sampler the sky's shader leaves on the device.
        [Test]
        public void AScreenshotShowsTheModelAsTheViewDoes()
        {
            _painted = SkyLightingTests.Paint(1024, 512, d => new Vector3(((int)(MathF.Atan2(d.X, d.Z) * 12) & 1) == 0 ? 1 : 0.02f));
            Save(_file, _painted);
            _engine.SetSky(SkySource.OnDisk(_file));
            (_camera.Yaw, _camera.Pitch, _store.DirectLightIntensity) = (0.6f, 0.1f, 0);
            Frame(_engine, Plate(roughness: 32));
            var view = Frame(_engine, Plate(roughness: 32));

            var folder = Directory.CreateTempSubdirectory("sky").FullName;
            _engine.SaveNextFrame(new SaveRenderImageSettings("sky", false, false, 1, folder));
            var screenshot = Frame(_engine, Plate(roughness: 32));
            Directory.Delete(folder, true);
            Assert.That(Difference(view, screenshot), Is.LessThanOrEqualTo(2));
        }

        [Test]
        public void TheBuiltInLightingIsNotTurnedToStartWith()
        {
            (_camera.Yaw, _camera.Pitch) = (0.8f, 0.3f);
            var untouched = Frame(_engine, Plate());
            _store.EnvLightRotationDegrees_Y = 20;
            Assert.That(Frame(_engine, Plate()), Is.Not.EqualTo(untouched));
            _store.EnvLightRotationDegrees_Y = 0;
            Assert.That(Frame(_engine, Plate()), Is.EqualTo(untouched));
        }

        [Test]
        public void AnIntensityBelowNothingIsNothing([Values] bool metalRough, [Values] bool direct)
        {
            Color[] Lit(float intensity)
            {
                (_store.DirectLightIntensity, _store.EnvironmentIntensity) = direct ? (intensity, 1f) : (1f, intensity);
                return Frame(_engine, Plate(metalRough, matt: true));
            }
            _engine.SetSky(SkySource.OnDisk(_file));
            var none = Lit(0);
            Assert.That(Lit(-0.2f), Is.EqualTo(none));
        }

        [Test]
        public void ASkyThatFailsHalfWayFreesWhatItMade()
        {
            var creator = _scope.ServiceProvider.GetRequiredService<IGraphicsResourceCreator>();
            var count = creator.Records.Count;
            var failing = new Mock<IGraphicsResourceCreator>();
            failing.Setup(x => x.CreateTexture2D(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<SurfaceFormat>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>()))
                .Returns((int width, int height, bool mips, SurfaceFormat format, string _, string _, int _) => creator.CreateTexture2D(width, height, mips, format));
            failing.Setup(x => x.Track(It.IsAny<TextureCube>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>())).Throws<OutOfMemoryException>();
            failing.Setup(x => x.DisposeTracked(It.IsAny<Texture2D>())).Returns((Texture2D x) => creator.DisposeTracked(x));
            Assert.That(() => new SceneSky(SkySource.OnDisk(_file), _painted, _device, failing.Object), Throws.InstanceOf<OutOfMemoryException>());
            Assert.That(creator.Records, Has.Count.EqualTo(count));
        }

        Color[] Frame(RenderEngineComponent engine, params IRenderItem[] items)
        {
            using var target = new RenderTarget2D(_device, Size, Size, false, SurfaceFormat.Color, DepthFormat.Depth24);
            _device.SetRenderTarget(target);
            foreach (var item in items)
                engine.AddRenderItem(RenderBuckedId.Normal, item);
            try
            {
                engine.Draw(new GameTime());
                engine.Update(new GameTime());
            }
            finally
            {
                _device.SetRenderTarget(null);
            }
            var pixels = new Color[engine.LastFrame!.Width * engine.LastFrame.Height];
            engine.LastFrame.GetData(pixels);
            return pixels;
        }

        // The sky's light undone back to the way it lies: the shaders' tone curve only ever rises, so their grey ramp finds it
        Vector3 Way(Color pixel)
        {
            var exposure = SkyLighting.Exposure(_painted);
            float Channel(byte value)
            {
                var light = Enumerable.Range(0, 1001).Select(x => x / 1000f).MinBy(x => MathF.Abs(Toned(x * exposure * 0.261f) - value / 255f));
                return light * 2 - 1;
            }
            return new Vector3(Channel(pixel.R), Channel(pixel.G), Channel(pixel.B));
        }

        static float Toned(float light)
        {
            static float Curve(float x) => (x * (0.15f * x + 0.05f) + 0.004f) / (x * (0.15f * x + 0.5f) + 0.06f) - 0.02f / 0.3f;
            var x = Math.Clamp(Curve(light * 2) / Curve(11.2f), 0, 1);
            return x <= 0.0031308f ? x * 12.92f : 1.055f * MathF.Pow(x, 1 / 2.4f) - 0.055f;
        }

        [TestCase(0f, 0f, 0f, false)]
        [TestCase(2.1f, 0.6f, 0f, false)]
        [TestCase(-1.3f, -0.9f, 70f, false)]
        [TestCase(0.4f, 0.1f, 0f, true)]
        public void ThePictureBehindTheModelIsTheWayEachPixelLooks(float yaw, float pitch, float turn, bool halfSky)
        {
            Paint(halfSky ? 128 : 256);
            _engine.SetSky(SkySource.OnDisk(_file));
            _store.EnvLightRotationDegrees_Y = turn;
            (_camera.Yaw, _camera.Pitch) = (yaw, pitch);
            var frame = Frame(_engine);
            Assert.Multiple(() =>
            {
                foreach (var (x, y) in new[] { (32, 32), (4, 6), (60, 10), (20, 58) })
                {
                    var ray = _camera.CreateCameraRay(new Vector2(x + 0.5f, y + 0.5f), new ViewportMetrics(new Vector2(Size), new Viewport(0, 0, Size, Size)));
                    var way = Vector3.TransformNormal(ray.Direction, Matrix.CreateRotationY(MathHelper.ToRadians(turn)));
                    if (halfSky)
                        way.Y = MathF.Abs(way.Y);
                    Assert.That(Vector3.Distance(Way(frame[y * Size + x]), way), Is.LessThan(0.04), $"({x}, {y})");
                    Assert.That(frame[y * Size + x].A, Is.EqualTo(255), "a screenshot has the sky in it");
                }
            });
        }

        // The right of the picture is on the right of the screen, or writing in a panorama would read backwards.
        [Test]
        public void ThePictureIsNotMirrored()
        {
            _camera.Yaw = 1;
            var metrics = new ViewportMetrics(new Vector2(Size), new Viewport(0, 0, Size, Size));
            float U(int x) => Panorama.ToUv(_camera.CreateCameraRay(new Vector2(x, Size / 2), metrics).Direction).X;
            Assert.That(U(40), Is.GreaterThan(U(24)));
        }

        [Test]
        public void AnOrthographicViewStillShowsThePicture()
        {
            _engine.SetSky(SkySource.OnDisk(_file));
            _camera.CurrentProjectionType = ProjectionType.Orthographic;
            var frame = Frame(_engine);
            Assert.That(frame[32 * Size + 2], Is.Not.EqualTo(frame[32 * Size + 61]));
        }

        [Test]
        public void TheSkyCanLightTheModelWithoutBeingShown()
        {
            _engine.SetSky(SkySource.OnDisk(_file));
            _store.ShowSky = false;
            Assert.That(Frame(_engine), Is.All.EqualTo(Color.Transparent));
            Assert.That(Lit(ShaderTypes.Pbs_MetalRough), Is.Not.SameAs(BuiltIn()));
        }

        TextureCube Lit(ShaderTypes shader) => _library.GetStaticEffect(shader).Parameters[shader == ShaderTypes.Particle ? "AmbientCube" : "tex_cube_diffuse"].GetValueTextureCube();

        TextureCube BuiltIn()
        {
            var lit = Lit(ShaderTypes.Pbs_MetalRough);
            _library.UseSky(null);
            var builtIn = Lit(ShaderTypes.Pbs_MetalRough);
            foreach (var shader in new[] { ShaderTypes.Pbs_MetalRough, ShaderTypes.Pbr_SpecGloss, ShaderTypes.Particle })
                _library.GetStaticEffect(shader).Parameters[shader == ShaderTypes.Particle ? "AmbientCube" : "tex_cube_diffuse"].SetValue(lit);
            return builtIn;
        }

        // The shaders are shared by every open editor, so one with a sky must not light another without.
        [Test]
        public void AnotherEditorKeepsItsOwnLighting()
        {
            using var scope = _runner.ServiceProvider.CreateScope();
            var (other, _, _) = Open(scope);
            _engine.SetSky(SkySource.OnDisk(_file));
            ShaderTypes[] shaders = [ShaderTypes.Pbs_MetalRough, ShaderTypes.Pbr_SpecGloss, ShaderTypes.Particle];

            Frame(_engine);
            var builtIn = BuiltIn();
            Assert.That(shaders.Select(Lit), Has.None.SameAs(builtIn));
            Frame(other);
            Assert.That(shaders.Select(Lit), Has.All.SameAs(builtIn));
            Frame(_engine);
            Assert.That(shaders.Select(Lit), Has.None.SameAs(builtIn));
            _engine.SetSky(null);
            Frame(_engine);
            Assert.That(shaders.Select(Lit), Has.All.SameAs(builtIn));
        }

        [Test]
        public void ASkyThatCantBeReadLeavesTheOneThereWas()
        {
            _engine.SetSky(SkySource.OnDisk(_file));
            var before = Frame(_engine);
            Assert.That(() => _engine.SetSky(SkySource.OnDisk(_file + ".missing.hdr")), Throws.Exception);
            Assert.That(_engine.Sky, Is.EqualTo(SkySource.OnDisk(_file)));
            Assert.That(Frame(_engine), Is.EqualTo(before));
        }

        [Test]
        public void ChangingSkiesLeavesNoTexturesBehind()
        {
            var creator = _scope.ServiceProvider.GetRequiredService<IGraphicsResourceCreator>();
            _engine.SetSky(SkySource.OnDisk(_file));
            Frame(_engine);
            var count = creator.Records.Count;
            _engine.SetSky(SkySource.OnDisk(_file));
            Assert.That(creator.Records, Has.Count.EqualTo(count));
            _engine.SetSky(null);
            Assert.That(creator.Records, Has.Count.EqualTo(count - 3));
        }

        // A mirror facing the camera shows what is behind the camera, turned with the sky as the background is; a matt plate takes
        // most of its light from there.
        [Test]
        public void APlateTakesTheSkyBehindTheCamera([Values(0.3f, 2.1f, -1.3f)] float yaw, [Values(0f, 70f)] float turn, [Values] bool metalRough, [Values] bool matt)
        {
            _engine.SetSky(SkySource.OnDisk(_file));
            (_store.DirectLightIntensity, _store.EnvLightRotationDegrees_Y) = (0, turn);
            (_camera.Yaw, _camera.Pitch) = (yaw + MathHelper.Pi, 0);
            var behind = Way(Frame(_engine)[32 * Size + 32]);

            (_camera.Yaw, _camera.Pitch) = (yaw, 0);
            var mirror = Frame(_engine, Plate(metalRough, matt))[32 * Size + 32];
            if (metalRough && !matt)
                Assert.That(Vector3.Distance(Way(mirror), behind), Is.LessThan(0.15), $"{Way(mirror)} for {behind}");
            else
                Assert.That(Order(mirror.ToVector3()), Is.EqualTo(Order(behind)));
        }

        static string Order(Vector3 c) => string.Concat(new[] { ("r", c.X), ("g", c.Y), ("b", c.Z) }.OrderBy(x => x.Item2).Select(x => x.Item1));

        [Test]
        public void TheSunAndTheSkyDimOnTheirOwn([Values] bool metalRough)
        {
            float Brightness(float sun, float sky)
            {
                (_store.DirectLightIntensity, _store.EnvironmentIntensity) = (sun, sky);
                var pixel = Frame(_engine, Plate(metalRough, matt: true))[32 * Size + 32];
                return pixel.R + pixel.G + pixel.B;
            }
            var (both, sun, sky, neither) = (Brightness(1, 1), Brightness(1, 0), Brightness(0, 1), Brightness(0, 0));
            Assert.Multiple(() =>
            {
                Assert.That(neither, Is.Zero);
                Assert.That(sun, Is.GreaterThan(0).And.LessThan(both));
                Assert.That(sky, Is.GreaterThan(0).And.LessThan(both));
                Assert.That(Brightness(0, 2), Is.GreaterThan(sky));
            });
        }

        sealed class Mirror(Effect effect, GraphicsDevice device, bool metalRough) : IRenderItem
        {
            public bool Matt { get; init; }
            public byte Roughness { get; init; }

            Texture2D Plain(Color colour)
            {
                var texture = new Texture2D(device, 1, 1);
                texture.SetData(new[] { colour });
                return texture;
            }

            public void Draw(GraphicsDevice _, CommonShaderParameters parameters, RenderingTechnique technique)
            {
                if (technique != RenderingTechnique.Normal)
                    return;
                var capability = new CommonShaderParametersCapability();
                capability.Assign(parameters, Matrix.Identity);
                capability.Apply(effect, null!);
                var (white, gloss) = (Plain(Color.White), Plain(Matt ? new Color(0, metalRough ? 255 : 0, 0) : new Color(255, metalRough ? Roughness : 0, 0)));
                effect.Parameters["DiffuseTexture"].SetValue(white);
                effect.Parameters["SpecularTexture"]?.SetValue(white);
                effect.Parameters["GlossTexture"].SetValue(gloss);
                foreach (var (name, on) in new[] { ("UseDiffuse", !Matt), ("UseSpecular", !Matt), ("UseGloss", true), ("UseNormal", false), ("UseMask", false), ("UseAlpha", false) })
                    effect.Parameters[name]?.SetValue(on);

                var toCamera = Vector3.Normalize(parameters.CameraPosition - parameters.CameraLookAt);
                var across = Vector3.Normalize(Vector3.Cross(Vector3.Up, toCamera)) * 3;
                VertexPositionNormalTextureCustom Corner(int x, int y) => new()
                {
                    Position = new Vector4(parameters.CameraLookAt + across * x + Vector3.Up * 3 * y, 1), Normal = toCamera, Tangent = across, BiNormal = Vector3.Up,
                };
                (device.RasterizerState, device.BlendState) = (RasterizerState.CullNone, BlendState.Opaque);
                effect.CurrentTechnique = effect.Techniques["BasicColorDrawing"];
                effect.CurrentTechnique.Passes[0].Apply();
                device.DrawUserPrimitives(PrimitiveType.TriangleStrip, [Corner(-1, -1), Corner(-1, 1), Corner(1, -1), Corner(1, 1)], 0, 2);
            }
        }
    }
}
