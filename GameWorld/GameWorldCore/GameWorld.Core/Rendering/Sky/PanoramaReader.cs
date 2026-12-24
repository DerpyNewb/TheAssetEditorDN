using System.IO;
using System.Runtime.InteropServices;
using DirectXTexNet;
using Microsoft.Xna.Framework;

namespace GameWorld.Core.Rendering.Sky
{
    public static class PanoramaReader
    {
        public const string FileFilter = "*.hdr;*.dds;*.png;*.jpg;*.jpeg";

        // 256 MB on the graphics card
        const int MaxWidth = 8192;
        const double MaxPixelsRead = 16384.0 * 8192;
        const int CubePanoramaWidth = 2048;

        static readonly float[] s_linear = [.. Enumerable.Range(0, 256).Select(x => x / 255f).Select(x => x <= 0.04045f ? x / 12.92f : MathF.Pow((x + 0.055f) / 1.055f, 2.4f))];

        public static Panorama Read(string fileName, byte[] content)
        {
            try
            {
                return Decode(fileName, content);
            }
            catch (Exception e) when (e is not (InvalidDataException or OutOfMemoryException))
            {
                throw new InvalidDataException($"{Path.GetFileName(fileName)} can't be read. It is damaged, too large, or not the kind of file its name says.", e);
            }
        }

        static Panorama Decode(string fileName, byte[] content)
        {
            var handle = GCHandle.Alloc(content, GCHandleType.Pinned);
            try
            {
                var (source, helper, type) = (handle.AddrOfPinnedObject(), TexHelper.Instance, Path.GetExtension(fileName).ToLowerInvariant());
                CheckSize(fileName, type switch
                {
                    ".hdr" => helper.GetMetadataFromHDRMemory(source, content.Length),
                    ".dds" => helper.GetMetadataFromDDSMemory(source, content.Length, DDS_FLAGS.NONE),
                    _ => helper.GetMetadataFromWICMemory(source, content.Length, WIC_FLAGS.NONE),
                });
                using var file = type switch
                {
                    ".hdr" => helper.LoadFromHDRMemory(source, content.Length),
                    ".dds" => helper.LoadFromDDSMemory(source, content.Length, DDS_FLAGS.NONE),
                    _ => helper.LoadFromWICMemory(source, content.Length, WIC_FLAGS.NONE),
                };
                var about = file.GetMetadata();
                if (about.IsCubemap())
                    return FromCube([.. Enumerable.Range(0, 6).Select(face => ReadPixels(file, about, face))], about.Width);
                return new Panorama(about.Width, about.Height, ReadPixels(file, about, 0)).Shrink(MaxWidth);
            }
            finally
            {
                handle.Free();
            }
        }

        // Before the file is decoded: a few kilobytes can claim to be gigabytes of picture
        static void CheckSize(string fileName, TexMetadata about)
        {
            var size = $"{Path.GetFileName(fileName)} is {about.Width} x {about.Height}";
            if ((double)about.Width * about.Height * about.ArraySize * about.Depth > MaxPixelsRead)
                throw new InvalidDataException($"{size}, which is too large. The most is 16384 x 8192.");

            var shape = (float)about.Width / about.Height;
            if (!about.IsCubemap() && MathF.Abs(shape - 2) > 0.2f && MathF.Abs(shape - 4) > 0.2f)
                throw new InvalidDataException($"{size}, so it isn't a panorama. One is twice as wide as it is tall, or four times when it stops at the horizon.");
        }

        // The game's BC7 skies are sRGB, though their headers say linear
        static HalfColour[] ReadPixels(ScratchImage file, TexMetadata about, int face)
        {
            var helper = TexHelper.Instance;
            var index = file.ComputeImageIndex(0, face, 0);
            var isHdr = IsHdr(about.Format);
            var format = isHdr ? DXGI_FORMAT.R32G32B32A32_FLOAT : helper.IsSRGB(about.Format) ? DXGI_FORMAT.R8G8B8A8_UNORM_SRGB : DXGI_FORMAT.R8G8B8A8_UNORM;
            using var converted = about.Format == format ? null
                : helper.IsCompressed(about.Format) ? file.Decompress(index, format)
                : file.Convert(index, format, TEX_FILTER_FLAGS.DEFAULT, 0.5f);
            var image = converted?.GetImage(0) ?? file.GetImage(index);

            var (width, pixels) = (image.Width, new HalfColour[image.Width * image.Height]);
            Parallel.For(0, image.Height, y =>
            {
                var row = image.Pixels + (nint)(y * image.RowPitch);
                if (isHdr)
                {
                    var values = new float[width * 4];
                    Marshal.Copy(row, values, 0, values.Length);
                    for (var x = 0; x < width; x++)
                        pixels[y * width + x] = new HalfColour(new Vector3(values[x * 4], values[x * 4 + 1], values[x * 4 + 2]));
                }
                else
                {
                    var values = new byte[width * 4];
                    Marshal.Copy(row, values, 0, values.Length);
                    for (var x = 0; x < width; x++)
                        pixels[y * width + x] = new HalfColour(new Vector3(s_linear[values[x * 4]], s_linear[values[x * 4 + 1]], s_linear[values[x * 4 + 2]]));
                }
            });
            return pixels;
        }

        static bool IsHdr(DXGI_FORMAT format) => format is DXGI_FORMAT.BC6H_UF16 or DXGI_FORMAT.BC6H_SF16 or DXGI_FORMAT.R9G9B9E5_SHAREDEXP
            || format.ToString().EndsWith("_FLOAT");

        static Panorama FromCube(HalfColour[][] faces, int size)
        {
            const int height = CubePanoramaWidth / 2;
            var pixels = new HalfColour[CubePanoramaWidth * height];
            Parallel.For(0, height, y =>
            {
                for (var x = 0; x < CubePanoramaWidth; x++)
                    pixels[y * CubePanoramaWidth + x] = new HalfColour(SampleCube(faces, size, Panorama.FromUv((x + 0.5f) / CubePanoramaWidth, (y + 0.5f) / height)));
            });
            return new Panorama(CubePanoramaWidth, height, pixels);
        }

        static Vector3 SampleCube(HalfColour[][] faces, int size, Vector3 d)
        {
            var (x, y, z) = (MathF.Abs(d.X), MathF.Abs(d.Y), MathF.Abs(d.Z));
            var (face, s, t, depth) = x >= y && x >= z ? (d.X > 0 ? (0, -d.Z, -d.Y, x) : (1, d.Z, -d.Y, x))
                : y >= z ? (d.Y > 0 ? (2, d.X, d.Z, y) : (3, d.X, -d.Z, y))
                : d.Z > 0 ? (4, d.X, -d.Y, z) : (5, -d.X, -d.Y, z);
            var (column, row) = ((s / depth + 1) / 2 * size - 0.5f, (t / depth + 1) / 2 * size - 0.5f);
            var (left, top) = ((int)MathF.Floor(column), (int)MathF.Floor(row));
            Vector3 Pixel(int px, int py) => faces[face][Math.Clamp(py, 0, size - 1) * size + Math.Clamp(px, 0, size - 1)].ToVector3();
            return Vector3.Lerp(
                Vector3.Lerp(Pixel(left, top), Pixel(left + 1, top), column - left),
                Vector3.Lerp(Pixel(left, top + 1), Pixel(left + 1, top + 1), column - left), row - top);
        }
    }
}
