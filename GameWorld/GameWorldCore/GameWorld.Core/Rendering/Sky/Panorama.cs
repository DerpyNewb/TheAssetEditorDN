using Microsoft.Xna.Framework;

namespace GameWorld.Core.Rendering.Sky
{
    public readonly record struct HalfColour(Half R, Half G, Half B, Half A)
    {
        public HalfColour(Vector3 c) : this(Hold(c.X), Hold(c.Y), Hold(c.Z), Half.One) { }

        public Vector3 ToVector3() => new((float)R, (float)G, (float)B);

        // An infinite pixel would make every average infinite
        static Half Hold(float x) => x > 0 ? (Half)Math.Min(x, (float)Half.MaxValue) : Half.Zero;
    }

    /// <summary>Linear light all round a model, +Z in the middle. One four times as wide as it is tall stops at the horizon and is
    /// mirrored below it, as CA's skydome_base model does.</summary>
    public sealed class Panorama
    {
        public int Width { get; }
        public int Height { get; }
        public HalfColour[] Pixels { get; }

        public Panorama(int width, int height, HalfColour[] pixels)
        {
            (Width, Height, Pixels) = (width, height, pixels);
        }

        public int VerticalScale => Width >= Height * 3 ? 2 : 1;

        // Shaders/Sky.fx does the same
        public static Vector2 ToUv(Vector3 direction)
        {
            var d = Vector3.Normalize(direction);
            return new Vector2(0.5f + MathF.Atan2(d.X, d.Z) / MathHelper.TwoPi, 0.5f - MathF.Asin(Math.Clamp(d.Y, -1, 1)) / MathHelper.Pi);
        }

        public static Vector3 FromUv(float u, float v)
        {
            var (round, up) = ((u - 0.5f) * MathHelper.TwoPi, (0.5f - v) * MathHelper.Pi);
            return new Vector3(MathF.Sin(round) * MathF.Cos(up), MathF.Sin(up), MathF.Cos(round) * MathF.Cos(up));
        }

        public Vector3 Sample(Vector3 direction)
        {
            var uv = ToUv(direction);
            var (x, y) = (uv.X * Width - 0.5f, uv.Y * VerticalScale * Height - 0.5f);
            var (left, top) = ((int)MathF.Floor(x), (int)MathF.Floor(y));
            return Vector3.Lerp(
                Vector3.Lerp(Pixel(left, top), Pixel(left + 1, top), x - left),
                Vector3.Lerp(Pixel(left, top + 1), Pixel(left + 1, top + 1), x - left), y - top);
        }

        Vector3 Pixel(int x, int y)
        {
            if (y >= Height && VerticalScale == 2)
                y = 2 * Height - 1 - y;
            return Pixels[Math.Clamp(y, 0, Height - 1) * Width + (x + Width) % Width].ToVector3();
        }

        public Panorama Shrink(int width)
        {
            if (width >= Width)
                return this;

            var height = Math.Max(1, (int)MathF.Round((float)width * Height / Width));
            var pixels = new HalfColour[width * height];
            Parallel.For(0, height, y =>
            {
                var (top, bottom) = Covered(y, height, Height);
                for (var x = 0; x < width; x++)
                {
                    var (left, right) = Covered(x, width, Width);
                    var sum = Vector3.Zero;
                    for (var row = top; row < bottom; row++)
                    {
                        for (var column = left; column < right; column++)
                            sum += Pixels[row * Width + column].ToVector3();
                    }
                    pixels[y * width + x] = new HalfColour(sum / ((bottom - top) * (right - left)));
                }
            });
            return new Panorama(width, height, pixels);
        }

        static (int From, int To) Covered(int i, int count, int of)
        {
            var from = (int)((long)i * of / count);
            return (from, Math.Max(from + 1, (int)((long)(i + 1) * of / count)));
        }
    }
}
