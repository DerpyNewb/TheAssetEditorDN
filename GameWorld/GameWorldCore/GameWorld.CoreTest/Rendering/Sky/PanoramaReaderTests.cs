using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using DirectXTexNet;
using GameWorld.Core.Rendering.Sky;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Xna.Framework;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.Core.Settings;
using Test.TestingUtility.Shared;

namespace GameWorld.Core.Test.Rendering.Sky
{
    public class PanoramaReaderTests
    {
        static byte[] Hdr(int width, int height, params byte[] pixel) =>
            [.. Encoding.ASCII.GetBytes($"#?RADIANCE\nFORMAT=32-bit_rle_rgbe\n\n-Y {height} +X {width}\n"), .. Enumerable.Repeat(pixel, width * height).SelectMany(x => x)];

        // One colour per face, or one for a flat picture
        static byte[] Dds(DXGI_FORMAT format, int width, int height, params byte[][] colours)
        {
            var helper = TexHelper.Instance;
            using var image = colours.Length == 6 ? helper.InitializeCube(DXGI_FORMAT.R8G8B8A8_UNORM, width, height, 1, 1, CP_FLAGS.NONE)
                : helper.Initialize2D(DXGI_FORMAT.R8G8B8A8_UNORM, width, height, 1, 1, CP_FLAGS.NONE);
            for (var i = 0; i < colours.Length; i++)
            {
                var face = image.GetImage(0, i, 0);
                for (var y = 0; y < height; y++)
                    Marshal.Copy(Enumerable.Repeat(colours[i], width).SelectMany(x => x).ToArray(), 0, face.Pixels + (nint)(y * face.RowPitch), width * 4);
            }
            using var compressed = format == DXGI_FORMAT.R8G8B8A8_UNORM ? null : image.Compress(format, TEX_COMPRESS_FLAGS.PARALLEL, 0.5f);
            using var stream = (compressed ?? image).SaveToDDSMemory(DDS_FLAGS.NONE);
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            return bytes.ToArray();
        }

        // Radiance's shared exponent: (128, 64, 32) at exponent 131 is that over 256, times 8.
        [Test]
        public void AnHdrKeepsLightOverOne()
        {
            var sky = PanoramaReader.Read("sky.HDR", Hdr(4, 2, 128, 64, 32, 131));
            Assert.That((sky.Width, sky.Height), Is.EqualTo((4, 2)));
            Assert.That(Vector3.Distance(sky.Pixels[5].ToVector3(), new Vector3(4, 2, 1)), Is.LessThan(0.05));
        }

        [Test]
        public void AnInfinitelyBrightPixelIsHeldToWhatTheCardTakes()
        {
            var sky = PanoramaReader.Read("sun.hdr", Hdr(4, 2, 255, 0, 0, 200));
            Assert.That((float)sky.Pixels[0].R, Is.EqualTo((float)Half.MaxValue));
        }

        // CA's BC7 skies carry no sRGB flag and are sRGB all the same; mid grey is 0.216 of the light. BC6H is linear already.
        [TestCase("R8G8B8A8_UNORM", 0.2158f)]
        [TestCase("BC7_UNORM", 0.2158f)]
        [TestCase("BC7_UNORM_SRGB", 0.502f, Description = "written as sRGB from linear grey")]
        [TestCase("BC6H_UF16", 0.502f)]
        public void ADdsIsReadAsLight(string format, float expected)
        {
            var sky = PanoramaReader.Read("sky.dds", Dds(Enum.Parse<DXGI_FORMAT>(format), 64, 16, [128, 128, 128, 255]));
            Assert.That(sky.VerticalScale, Is.EqualTo(2));
            Assert.That((float)sky.Pixels[100].G, Is.EqualTo(expected).Within(0.01));
        }

        [Test]
        public void ACubemapsFacesLieTheirOwnWay()
        {
            byte[][] colours = [[255, 0, 0, 255], [0, 255, 0, 255], [0, 0, 255, 255], [255, 255, 0, 255], [255, 0, 255, 255], [0, 255, 255, 255]];
            var sky = PanoramaReader.Read("cube.dds", Dds(DXGI_FORMAT.R8G8B8A8_UNORM, 16, 16, colours));
            Vector3[] ways = [Vector3.Right, Vector3.Left, Vector3.Up, Vector3.Down, Vector3.Backward, Vector3.Forward];
            Assert.Multiple(() =>
            {
                for (var face = 0; face < 6; face++)
                    Assert.That(sky.Sample(ways[face]), Is.EqualTo(new Vector3(colours[face][0] / 255, colours[face][1] / 255, colours[face][2] / 255)), $"face {face}");
            });
        }

        // A cubemap drawn from a panorama and read back is that panorama: the faces are turned and mirrored as Direct3D's are.
        [Test]
        public void ACubemapReadsBackAsThePanoramaItWasMadeFrom()
        {
            var painted = SkyLightingTests.Paint(256, 128, d => (d + Vector3.One) / 2);
            const int size = 64;
            using var cube = TexHelper.Instance.InitializeCube(DXGI_FORMAT.R16G16B16A16_FLOAT, size, size, 1, 1, CP_FLAGS.NONE);
            for (var face = 0; face < 6; face++)
            {
                var image = cube.GetImage(0, face, 0);
                for (var i = 0; i < size * size; i++)
                {
                    var direction = SkyLighting.FaceDirection(face, (i % size + 0.5f) / size * 2 - 1, (i / size + 0.5f) / size * 2 - 1);
                    Marshal.StructureToPtr(new HalfColour(painted.Sample(direction)), image.Pixels + (nint)(i / size * image.RowPitch) + i % size * 8, false);
                }
            }
            using var stream = cube.SaveToDDSMemory(DDS_FLAGS.NONE);
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            var sky = PanoramaReader.Read("cube.dds", bytes);
            foreach (var direction in new[] { new Vector3(1, 0.2f, 0.3f), new Vector3(-1, -0.7f, 0.5f), new Vector3(0.3f, 0.9f, -0.5f), new Vector3(0.2f, -1, 0.4f), new Vector3(0.4f, 0.3f, 1), new Vector3(0.5f, -0.2f, -1) })
                Assert.That(Vector3.Distance(sky.Sample(direction), (Vector3.Normalize(direction) + Vector3.One) / 2), Is.LessThan(0.03), $"{direction}");
        }

        [Test]
        public void APictureThatIsNoPanoramaSaysSo()
        {
            Assert.That(() => PanoramaReader.Read(@"c:\skies\square.dds", Dds(DXGI_FORMAT.R8G8B8A8_UNORM, 16, 16, [0, 0, 0, 255])),
                Throws.InstanceOf<InvalidDataException>().With.Message.Contains("square.dds is 16 x 16"));
        }

        // Only the header is read: the picture itself isn't there.
        [TestCase(16386, 8193)]
        [TestCase(8193, 16386)]
        public void APictureThatWouldFillTheMemoryIsNotDecoded(int width, int height)
        {
            Assert.That(() => PanoramaReader.Read("bomb.hdr", [.. Encoding.ASCII.GetBytes($"#?RADIANCE\nFORMAT=32-bit_rle_rgbe\n\n-Y {height} +X {width}\n"), 1, 2, 3, 4]),
                Throws.InstanceOf<InvalidDataException>().With.Message.Contains("too large"));
        }

        [Test]
        public void AVolumeTexturesDepthCountsToo()
        {
            using var volume = TexHelper.Instance.Initialize3D(DXGI_FORMAT.R8_UNORM, 4, 2, 2, 1, CP_FLAGS.NONE);
            using var stream = volume.SaveToDDSMemory(DDS_FLAGS.NONE);
            var dds = new byte[stream.Length];
            stream.ReadExactly(dds);
            foreach (var (at, value) in new[] { (12, 1024), (16, 2048), (24, 2048) })
                BitConverter.TryWriteBytes(dds.AsSpan(at), value);
            Assert.That(() => PanoramaReader.Read("volume.dds", dds), Throws.InstanceOf<InvalidDataException>().With.Message.Contains("too large"));
        }

        [Test]
        public void AFileThatCantBeReadIsNamed([Values("sky.hdr", "sky.dds", "sky.png")] string name, [Values("", "nothing here", "#?RADIANCE\nFORMAT=32-bit_rle_rgbe\n\n-Y 64 +X 128\n")] string content)
        {
            Assert.That(() => PanoramaReader.Read(@"c:\skies\" + name, Encoding.ASCII.GetBytes(content)),
                Throws.InstanceOf<InvalidDataException>().With.Message.StartsWith(name + " can't be read."));
        }

        [Test]
        public void AnotherGamesSkiesAreNotListed()
        {
            using var runner = new AssetEditorTestRunner([]);
            var settings = runner.ServiceProvider.GetRequiredService<ApplicationSettingsService>().CurrentSettings;
            foreach (var game in new[] { global::Shared.Core.Games.Game.Warhammer2, global::Shared.Core.Games.Game.Warhammer3 })
            {
                settings.CurrentGame = game;
                runner.PackFileService.AddFilesToPack(runner.CreateEmptyPackFile($"{game}", true),
                    [new NewPackFileEntry(@"skyboxes\tex", PackFile.CreateFromBytes($"{game}_diffuse.dds", [0]))]);
            }
            Assert.That(SkySource.InPacks(runner.PackFileService).Select(x => x.Name), Is.EqualTo(new[] { "warhammer3" }));
        }

        [Test]
        public void TheListHasEachSkyOnceAndNoCloudsOrMoons()
        {
            using var runner = new AssetEditorTestRunner([]);
            var packs = runner.PackFileService;
            var pack = runner.CreateEmptyPackFile("skies", true);
            packs.AddFilesToPack(pack, [.. new[] { "sky_b_base_colour.dds", "sky_b_diffuse.dds", "sky_a_diffuse.dds", "cloud_01_base_colour.dds", "moon_green_base_colour.dds", "wh_sky_comets_01_base_colour.dds", "sky_b_normal.dds" }
                .Select(x => new NewPackFileEntry(@"skyboxes\tex", PackFile.CreateFromBytes(x, [0])))]);
            Assert.That(SkySource.InPacks(packs), Is.EqualTo(new[]
            {
                new SkySource("sky_a", @"skyboxes\tex\sky_a_diffuse.dds", false),
                new SkySource("sky_b", @"skyboxes\tex\sky_b_base_colour.dds", false),
            }));
        }
    }
}
