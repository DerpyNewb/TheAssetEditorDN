using Microsoft.Xna.Framework;

namespace GameWorld.Core.Rendering.Sky
{
    public static class SkyLighting
    {
        public const int DiffuseSize = 32;
        // The shaders pick a mip out of the first seven of a 512 cube (get_env_map_lod)
        public const int ReflectionSize = 512;
        const int ShaderMips = 7;
        const int BlurFromSize = 32;
        const int BlurSourceWidth = 128;

        // Three times the built-in cubemaps' average: at theirs the direct light hides which sky was picked
        public const float Brightness = 1.15f;

        public static Vector3 FaceDirection(int face, float s, float t) => Vector3.Normalize(face switch
        {
            0 => new Vector3(1, -t, -s),
            1 => new Vector3(-1, -t, s),
            2 => new Vector3(s, 1, t),
            3 => new Vector3(s, -1, -t),
            4 => new Vector3(s, -t, 1),
            _ => new Vector3(-s, -t, -1),
        });

        public static float Exposure(Panorama panorama)
        {
            var (sum, area) = (Vector3.Zero, 0f);
            foreach (var light in Lights(panorama, 1))
                (sum, area) = (sum + light.Colour * light.Area, area + light.Area);
            var average = Vector3.Dot(sum / area, new Vector3(0.2126f, 0.7152f, 0.0722f));
            return average > 0 ? Brightness / average : 1;
        }

        public static HalfColour[][] Diffuse(Panorama panorama, float exposure)
        {
            var lights = Lights(panorama, exposure);
            return Faces(DiffuseSize, normal => Gather(lights, normal, facing => facing));
        }

        public static HalfColour[][][] Reflections(Panorama panorama, float exposure)
        {
            var lights = Lights(panorama, exposure);
            var picture = panorama;
            var mips = new List<HalfColour[][]>();
            for (var size = ReflectionSize; size > 0; size /= 2)
            {
                if (size > BlurFromSize)
                {
                    var sharp = picture = picture.Shrink(size * 4);
                    mips.Add(Faces(size, direction => sharp.Sample(direction) * exposure));
                    continue;
                }
                // get_env_map_lod the other way round: the roughness the shader reads this mip for
                var share = Math.Min(1, mips.Count / (ShaderMips - 1f));
                var roughness = 1 - MathF.Pow(1 - share, 0.25f);
                var spread = MathF.Pow(roughness, 4);
                mips.Add(Faces(size, direction => Gather(lights, direction, facing => Ggx(facing, spread) * facing)));
            }
            return [.. mips];
        }

        static float Ggx(float facing, float spread)
        {
            var half = (1 + facing) / 2;
            var d = half * (spread - 1) + 1;
            return spread / (d * d);
        }

        readonly record struct Light(Vector3 Direction, Vector3 Colour, float Area);

        static Light[] Lights(Panorama panorama, float exposure)
        {
            var small = panorama;
            for (var width = ReflectionSize * 2; width >= BlurSourceWidth; width /= 2)
                small = small.Shrink(width);

            const int rows = BlurSourceWidth / 2;
            var lights = new Light[BlurSourceWidth * rows];
            for (var i = 0; i < lights.Length; i++)
            {
                var v = (i / BlurSourceWidth + 0.5f) / rows;
                var direction = Panorama.FromUv((i % BlurSourceWidth + 0.5f) / BlurSourceWidth, v);
                lights[i] = new Light(direction, small.Sample(direction) * exposure, MathF.Sin(v * MathHelper.Pi));
            }
            return lights;
        }

        static Vector3 Gather(Light[] lights, Vector3 towards, Func<float, float> weigh)
        {
            var (sum, weights) = (Vector3.Zero, 0f);
            foreach (var light in lights)
            {
                var facing = Vector3.Dot(light.Direction, towards);
                if (facing <= 0)
                    continue;
                var weight = weigh(facing) * light.Area;
                sum += light.Colour * weight;
                weights += weight;
            }
            return sum / weights;
        }

        static HalfColour[][] Faces(int size, Func<Vector3, Vector3> colour)
        {
            var faces = Enumerable.Range(0, 6).Select(_ => new HalfColour[size * size]).ToArray();
            Parallel.For(0, 6 * size, row =>
            {
                var (face, y) = (row / size, row % size);
                for (var x = 0; x < size; x++)
                    faces[face][y * size + x] = new HalfColour(colour(FaceDirection(face, (x + 0.5f) / size * 2 - 1, (y + 0.5f) / size * 2 - 1)));
            });
            return faces;
        }
    }
}
