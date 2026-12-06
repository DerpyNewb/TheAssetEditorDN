using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Editors.PortraitSettingsEditor
{
    public partial class PortraitCamera : ObservableObject
    {
        [ObservableProperty] float _value1;
        [ObservableProperty] float _value2;
        [ObservableProperty] float _value3;
        [ObservableProperty] float _value4;
        [ObservableProperty] float _value5;
        [ObservableProperty] string _bone = "";

        public PortraitCamera Clone() => new()
        {
            Value1 = Value1,
            Value2 = Value2,
            Value3 = Value3,
            Value4 = Value4,
            Value5 = Value5,
            Bone = Bone,
        };
    }

    public partial class PortraitVariant : ObservableObject
    {
        [ObservableProperty] string _name = "";
        [ObservableProperty] string _png = "";
        [ObservableProperty] string _mask1 = "";
        [ObservableProperty] string _mask2 = "";
        [ObservableProperty] string _mask3 = "";

        public PortraitVariant Clone() => new()
        {
            Name = Name,
            Png = Png,
            Mask1 = Mask1,
            Mask2 = Mask2,
            Mask3 = Mask3,
        };
    }

    public partial class PortraitEntry : ObservableObject
    {
        [ObservableProperty] string _artSetId = "";
        [ObservableProperty] PortraitCamera _body = new();
        [ObservableProperty] PortraitCamera? _head;

        public ObservableCollection<PortraitVariant> Variants { get; } = [];

        public PortraitEntry Clone(string newArtSetId)
        {
            var copy = new PortraitEntry
            {
                ArtSetId = newArtSetId,
                Body = Body.Clone(),
                Head = Head?.Clone(),
            };
            foreach (var variant in Variants)
                copy.Variants.Add(variant.Clone());
            return copy;
        }
    }

    public class PortraitSettingsFile
    {
        const uint SupportedVersion = 4;

        static readonly Encoding StrictAscii = Encoding.GetEncoding("us-ascii", EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);

        public uint Version { get; set; } = SupportedVersion;
        public ObservableCollection<PortraitEntry> Entries { get; } = [];

        public static PortraitSettingsFile Parse(byte[] data)
        {
            using var stream = new MemoryStream(data);
            using var reader = new BinaryReader(stream);
            try
            {
                var version = reader.ReadUInt32();
                if (version != SupportedVersion)
                    throw new InvalidDataException($"Portrait settings version {version} is not supported; only version {SupportedVersion} is read.");

                var file = new PortraitSettingsFile { Version = version };
                var entryCount = reader.ReadUInt32();
                for (uint i = 0; i < entryCount; i++)
                    file.Entries.Add(ReadEntry(reader));

                if (stream.Position != stream.Length)
                    throw new InvalidDataException($"{stream.Length - stream.Position} bytes remain after the last entry.");
                return file;
            }
            catch (EndOfStreamException)
            {
                throw new InvalidDataException("The portrait settings file ends before its last entry does.");
            }
        }

        public byte[] ToBytes()
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(Version);
            writer.Write((uint)Entries.Count);
            foreach (var entry in Entries)
            {
                var id = entry.ArtSetId;
                WriteString(writer, id, id, "the art set id");
                WriteCamera(writer, entry.Body, id, "body");
                writer.Write(entry.Head == null ? (byte)0 : (byte)1);
                if (entry.Head != null)
                    WriteCamera(writer, entry.Head, id, "head");

                writer.Write((uint)entry.Variants.Count);
                for (var i = 0; i < entry.Variants.Count; i++)
                {
                    var variant = entry.Variants[i];
                    var at = $"variant {i + 1}";
                    WriteString(writer, variant.Name, id, $"{at} name");
                    WriteString(writer, variant.Png, id, $"{at} png");
                    WriteString(writer, variant.Mask1, id, $"{at} mask 1");
                    WriteString(writer, variant.Mask2, id, $"{at} mask 2");
                    WriteString(writer, variant.Mask3, id, $"{at} mask 3");
                }
            }
            writer.Flush();
            return stream.ToArray();
        }

        static PortraitEntry ReadEntry(BinaryReader reader)
        {
            var entry = new PortraitEntry { ArtSetId = ReadString(reader) };
            entry.Body = ReadCamera(reader);

            var hasHead = reader.ReadByte();
            if (hasHead > 1)
                throw new InvalidDataException($"{entry.ArtSetId}: the head camera flag is {hasHead}, and only 0 and 1 are valid.");
            if (hasHead == 1)
                entry.Head = ReadCamera(reader);

            var variantCount = reader.ReadUInt32();
            for (uint i = 0; i < variantCount; i++)
            {
                entry.Variants.Add(new PortraitVariant
                {
                    Name = ReadString(reader),
                    Png = ReadString(reader),
                    Mask1 = ReadString(reader),
                    Mask2 = ReadString(reader),
                    Mask3 = ReadString(reader),
                });
            }
            return entry;
        }

        static PortraitCamera ReadCamera(BinaryReader reader) => new()
        {
            Value1 = reader.ReadSingle(),
            Value2 = reader.ReadSingle(),
            Value3 = reader.ReadSingle(),
            Value4 = reader.ReadSingle(),
            Value5 = reader.ReadSingle(),
            Bone = ReadString(reader),
        };

        static string ReadString(BinaryReader reader)
        {
            var length = reader.ReadUInt16();
            var bytes = reader.ReadBytes(length);
            if (bytes.Length != length)
                throw new EndOfStreamException();

            try
            {
                return StrictAscii.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                throw new InvalidDataException($"A string at byte {reader.BaseStream.Position - length} holds a byte that is not ASCII, and saving would change it.");
            }
        }

        static void WriteCamera(BinaryWriter writer, PortraitCamera camera, string artSetId, string which)
        {
            writer.Write(camera.Value1);
            writer.Write(camera.Value2);
            writer.Write(camera.Value3);
            writer.Write(camera.Value4);
            writer.Write(camera.Value5);
            WriteString(writer, camera.Bone, artSetId, $"the {which} camera bone");
        }

        static void WriteString(BinaryWriter writer, string value, string artSetId, string field)
        {
            if (!Ascii.IsValid(value))
                throw new InvalidDataException($"{artSetId}: {field} is not ASCII, and the game's files hold ASCII only.");
            if (value.Length > ushort.MaxValue)
                throw new InvalidDataException($"{artSetId}: {field} is {value.Length} characters long, and the file stores at most {ushort.MaxValue}.");

            writer.Write((ushort)value.Length);
            writer.Write(Encoding.ASCII.GetBytes(value));
        }
    }
}
