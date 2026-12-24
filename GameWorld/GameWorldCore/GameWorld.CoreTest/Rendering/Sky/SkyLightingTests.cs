using GameWorld.Core.Rendering.Sky;
using Microsoft.Xna.Framework;

namespace GameWorld.Core.Test.Rendering.Sky
{
    public class SkyLightingTests
    {
        internal static Panorama Paint(int width, int height, Func<Vector3, Vector3> colour)
        {
            var scale = width >= height * 3 ? 2 : 1;
            return new Panorama(width, height, [.. Enumerable.Range(0, width * height)
                .Select(i => new HalfColour(colour(Panorama.FromUv((i % width + 0.5f) / width, (i / width + 0.5f) / height / scale))))]);
        }

        static readonly Vector3[] s_ways = [Vector3.Right, Vector3.Left, Vector3.Up, Vector3.Down, Vector3.Backward, Vector3.Forward];

        static float Middle(HalfColour[] face)
        {
            var size = (int)MathF.Sqrt(face.Length);
            return face[size / 2 * size + size / 2].ToVector3().X;
        }

        [Test]
        public void ADirectionComesBackFromItsPlaceOnThePanorama()
        {
            foreach (var direction in new[] { new Vector3(1, 0.2f, 0.3f), new Vector3(-1, -0.7f, 0.1f), new Vector3(0.1f, 0.9f, -1), Vector3.Backward })
            {
                var uv = Panorama.ToUv(direction);
                Assert.That(Vector3.Distance(Panorama.FromUv(uv.X, uv.Y), Vector3.Normalize(direction)), Is.LessThan(0.001));
            }
        }

        // CA's skydome_base puts the texture's bottom edge on the horizon and runs it backwards below.
        [Test]
        public void AHalfSkyIsMirroredBelowTheHorizon()
        {
            var sky = Paint(256, 64, d => new Vector3(d.Y));
            Assert.Multiple(() =>
            {
                Assert.That(sky.Sample(new Vector3(0, 1, 1)).X, Is.EqualTo(0.707).Within(0.02));
                Assert.That(sky.Sample(new Vector3(0, -1, 1)).X, Is.EqualTo(0.707).Within(0.02));
                Assert.That(sky.Sample(new Vector3(0, 0, 1)).X, Is.EqualTo(0).Within(0.02));
            });
        }

        [Test]
        public void ShrinkingAverages()
        {
            var stripes = new Panorama(8, 4, [.. Enumerable.Range(0, 32).Select(i => new HalfColour(new Vector3(i % 2 * 4)))]);
            var small = stripes.Shrink(4);
            Assert.That((small.Width, small.Height), Is.EqualTo((4, 2)));
            Assert.That(small.Pixels.Select(x => x.ToVector3().X), Is.All.EqualTo(2));
        }

        // An even sky lights every side the same, reflects the same at every roughness, and is as bright as any other.
        [TestCase(256, 128, 2f)]
        [TestCase(256, 64, 0.01f)]
        public void AnEvenSkyIsEvenLightHoweverItWasExposed(int width, int height, float brightness)
        {
            var sky = Paint(width, height, _ => new Vector3(brightness));
            var exposure = SkyLighting.Exposure(sky);
            var light = SkyLighting.Diffuse(sky, exposure).Concat(SkyLighting.Reflections(sky, exposure).SelectMany(x => x)).SelectMany(x => x);
            Assert.That(light.Select(x => (float)x.G), Is.All.EqualTo(1.15f).Within(0.006f));
        }

        // Each face is lit by, and reflects, what lies its way.
        [Test]
        public void EachFaceTakesTheLightOnItsSide([Range(0, 5)] int face)
        {
            var sky = Paint(256, 128, d => new Vector3(Vector3.Dot(d, s_ways[face]) > 0.9f ? 10 : 0));
            var diffuse = SkyLighting.Diffuse(sky, 1);
            var reflections = SkyLighting.Reflections(sky, 1);
            Assert.Multiple(() =>
            {
                Assert.That(Enumerable.Range(0, 6).MaxBy(i => Middle(diffuse[i])), Is.EqualTo(face));
                Assert.That(Middle(diffuse[face ^ 1]), Is.EqualTo(0).Within(0.001));
                Assert.That(reflections.Take(5).Select(mip => Middle(mip[face])), Is.All.EqualTo(10).Within(0.6));
                Assert.That(reflections.Take(5).Select(mip => Middle(mip[face ^ 1])), Is.All.EqualTo(0).Within(0.1));
            });
        }

        // A sky as bright as it is high gives a floor the integral of cos^2 over that of cos, two thirds.
        [Test]
        public void MattLightFallsOffWithTheAngleItComesInAt()
        {
            var up = SkyLighting.Diffuse(Paint(256, 128, d => new Vector3(MathF.Max(d.Y, 0))), 1)[2];
            Assert.That(Middle(up), Is.EqualTo(2 / 3f).Within(0.005));
        }

        // A small bright sun is a point in a mirror and spreads as the surface roughens.
        [Test]
        public void ARougherReflectionSpreadsTheSun()
        {
            var sky = Paint(1024, 512, d => new Vector3(d.Z > 0.999f ? 1000 : 0));
            var mips = SkyLighting.Reflections(sky, 1);
            Assert.That(mips.Select(x => x[0].Length), Is.EqualTo(new[] { 512, 256, 128, 64, 32, 16, 8, 4, 2, 1 }.Select(x => x * x)));
            var peaks = mips.Take(7).Select(mip => mip[4].Max(x => (float)x.R)).ToList();
            Assert.That(peaks, Is.Ordered.Descending);
            Assert.That(peaks[6], Is.GreaterThan(0).And.LessThan(peaks[0] / 50));
        }
    }
}
