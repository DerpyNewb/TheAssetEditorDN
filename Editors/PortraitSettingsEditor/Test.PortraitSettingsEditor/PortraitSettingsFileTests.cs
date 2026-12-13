using System.IO;
using System.Text;
using Editors.PortraitSettingsEditor;
using Test.TestingUtility.Shared;

namespace Test.PortraitSettingsEditor
{
    public class PortraitSettingsFileTests
    {
        const string KarlId = "wh_main_art_set_emp_karl_franz_01";
        const string KarlName = "emp_ch_karl_2h_hammer";
        const string KarlPng = "UI/Portraits/Portholes/no_culture/emp_ch_karl_2h_hammer_0.png";

        static readonly float[] KarlBody = [1.0f, 0.03f, 0f, 0f, 30f];
        static readonly float[] KarlHead = [4.5f, 0f, 0f, 0f, 30f];
        static readonly float[] Plain = [1f, 2f, 3f, 4f, 5f];

        static void Str(BinaryWriter w, string s)
        {
            var bytes = Encoding.ASCII.GetBytes(s);
            w.Write((ushort)bytes.Length);
            w.Write(bytes);
        }

        static Action<BinaryWriter> Entry(string id, float[] body, string bodyBone, float[]? head, string headBone, params string[][] variants)
        {
            return w =>
            {
                Str(w, id);
                foreach (var value in body)
                    w.Write(value);
                Str(w, bodyBone);
                w.Write(head == null ? (byte)0 : (byte)1);
                if (head != null)
                {
                    foreach (var value in head)
                        w.Write(value);
                    Str(w, headBone);
                }
                w.Write((uint)variants.Length);
                foreach (var variant in variants)
                    foreach (var s in variant)
                        Str(w, s);
            };
        }

        static byte[] Build(uint version, params Action<BinaryWriter>[] entries)
        {
            using var stream = new MemoryStream();
            using var w = new BinaryWriter(stream);
            w.Write(version);
            w.Write((uint)entries.Length);
            foreach (var entry in entries)
                entry(w);
            w.Flush();
            return stream.ToArray();
        }

        static string[] Variant(string name, string png, string mask1 = "", string mask2 = "", string mask3 = "") => [name, png, mask1, mask2, mask3];

        static byte[] Karl() => Build(4, Entry(KarlId, KarlBody, "", KarlHead, "", Variant(KarlName, KarlPng)));

        static byte[] BoneThenSecond() => Build(4,
            Entry("first", Plain, "shoulder_pad_left", null, "", Variant("a", "UI/Portraits/Portholes/a.png")),
            Entry("second", Plain, "", null, "", Variant("b", "UI/Portraits/Portholes/b.png")));

        static byte[] BareVariants() => Build(4,
            Entry("first", Plain, "", null, "", Variant("a", "UI/Portraits/Portholes/a.png"), Variant("b", "UI/Portraits/Portholes/b.png")),
            Entry("second", Plain, "", KarlHead, "head_bone", Variant("c", "UI/Portraits/Portholes/c.png", "m1.png", "m2.png", "m3.png")));

        static IEnumerable<TestCaseData> SyntheticFiles()
        {
            yield return new TestCaseData(Karl()).SetName("ToBytes_RoundTripsSyntheticFile(Karl)");
            yield return new TestCaseData(BoneThenSecond()).SetName("ToBytes_RoundTripsSyntheticFile(NonEmptyBone)");
            yield return new TestCaseData(BareVariants()).SetName("ToBytes_RoundTripsSyntheticFile(BareVariants)");
        }

        [Test]
        public void Parse_OneEntryWithHeadCamera_ReadsEveryField()
        {
            var file = PortraitSettingsFile.Parse(Karl());

            Assert.That(file.Version, Is.EqualTo(4u));
            Assert.That(file.Entries, Has.Count.EqualTo(1));
            var entry = file.Entries[0];
            Assert.That(entry.ArtSetId, Is.EqualTo(KarlId));
            Assert.That(
                new[] { entry.Body.Value1, entry.Body.Value2, entry.Body.Value3, entry.Body.Value4, entry.Body.Value5 },
                Is.EqualTo(KarlBody));
            Assert.That(entry.Body.Bone, Is.EqualTo(""));
            Assert.That(entry.Head, Is.Not.Null);
            Assert.That(
                new[] { entry.Head!.Value1, entry.Head.Value2, entry.Head.Value3, entry.Head.Value4, entry.Head.Value5 },
                Is.EqualTo(KarlHead));
            Assert.That(entry.Head.Bone, Is.EqualTo(""));
            Assert.That(entry.Variants, Has.Count.EqualTo(1));
            var variant = entry.Variants[0];
            Assert.That(variant.Name, Is.EqualTo(KarlName));
            Assert.That(variant.Png, Is.EqualTo(KarlPng));
            Assert.That(variant.Mask1, Is.EqualTo(""));
            Assert.That(variant.Mask2, Is.EqualTo(""));
            Assert.That(variant.Mask3, Is.EqualTo(""));
        }

        [Test]
        public void Parse_NonEmptyBone_NextEntryStillParses()
        {
            var file = PortraitSettingsFile.Parse(BoneThenSecond());

            Assert.That(file.Entries, Has.Count.EqualTo(2));
            Assert.That(file.Entries[0].Body.Bone, Is.EqualTo("shoulder_pad_left"));
            Assert.That(file.Entries[0].Head, Is.Null);
            Assert.That(file.Entries[1].ArtSetId, Is.EqualTo("second"));
            Assert.That(file.Entries[1].Variants[0].Name, Is.EqualTo("b"));
        }

        [Test]
        public void Parse_VariantWithoutMasks_ReadsAllFiveStrings()
        {
            var file = PortraitSettingsFile.Parse(BareVariants());

            Assert.That(file.Entries[0].Variants.Select(x => x.Name), Is.EqualTo(new[] { "a", "b" }));
            Assert.That(file.Entries[0].Variants.All(x => x.Mask1 == "" && x.Mask2 == "" && x.Mask3 == ""));
            Assert.That(file.Entries[1].ArtSetId, Is.EqualTo("second"));
            Assert.That(file.Entries[1].Head!.Bone, Is.EqualTo("head_bone"));
            Assert.That(file.Entries[1].Variants[0].Mask3, Is.EqualTo("m3.png"));
        }

        [Test]
        public void Parse_TrailingBytes_Throws()
        {
            var data = Karl().Append((byte)0).ToArray();

            Assert.Throws<InvalidDataException>(() => PortraitSettingsFile.Parse(data));
        }

        [Test]
        public void Parse_Truncated_Throws()
        {
            var data = Karl();

            Assert.Throws<InvalidDataException>(() => PortraitSettingsFile.Parse(data[..^1]));
        }

        [Test]
        public void Parse_TruncatedInsideTheLastNonEmptyString_Throws()
        {
            var data = BareVariants();
            Assert.That(Encoding.ASCII.GetString(data[^6..]), Is.EqualTo("m3.png"));

            Assert.Throws<InvalidDataException>(() => PortraitSettingsFile.Parse(data[..^1]));
        }

        [Test]
        public void Parse_UnknownVersion_Throws()
        {
            var data = Build(5, Entry("a", Plain, "", null, ""));

            Assert.Throws<InvalidDataException>(() => PortraitSettingsFile.Parse(data));
        }

        [Test]
        public void Parse_HeadFlagNotZeroOrOne_Throws()
        {
            var data = Karl();
            var flag = 8 + 2 + KarlId.Length + 20 + 2;
            Assert.That(data[flag], Is.EqualTo(1));
            data[flag] = 2;

            Assert.Throws<InvalidDataException>(() => PortraitSettingsFile.Parse(data));
        }

        [Test]
        public void Parse_NonAsciiByte_Throws()
        {
            var data = Karl();
            data[8 + 2] = 0xFC;

            Assert.Throws<InvalidDataException>(() => PortraitSettingsFile.Parse(data));
        }

        [TestCaseSource(nameof(SyntheticFiles))]
        public void ToBytes_RoundTripsSyntheticFile(byte[] bytes)
        {
            Assert.That(PortraitSettingsFile.Parse(bytes).ToBytes(), Is.EqualTo(bytes));
        }

        [Test]
        public void ToBytes_NonAscii_Throws()
        {
            var file = PortraitSettingsFile.Parse(Karl());
            file.Entries[0].Variants[0].Png = "\u00fc.png";

            var ex = Assert.Throws<InvalidDataException>(() => file.ToBytes());
            Assert.That(ex!.Message, Does.Contain(KarlId));
        }

        [Test]
        public void ToBytes_StringOverSixtyFiveThousand_Throws()
        {
            var file = PortraitSettingsFile.Parse(Karl());
            file.Entries[0].Variants[0].Mask1 = new string('a', 65536);

            var ex = Assert.Throws<InvalidDataException>(() => file.ToBytes());
            Assert.That(ex!.Message, Does.Contain(KarlId));
        }

        [Test]
        public void CaFiles_RoundTripByteForByte()
        {
            _ = VanillaPacks.DataFolder;
            using var runner = new AssetEditorTestRunner([new PortraitSettingsEditorPlugin()], forceValidateServiceScopes: false);
            runner.CreateCaContainer();
            VanillaPacks.AddTo(runner, "ui.pack", "ui_3.pack");

            var counts = new Dictionary<string, int>();
            var bytes = new Dictionary<string, byte[]>();
            foreach (var path in new[]
            {
                @"ui\portraits\portholes\portrait_settings__.bin",
                @"ui\portraits\units\portrait_settings__.bin",
                @"ui\portraits\portholes\portrait_settings__3.bin",
                @"ui\portraits\units\portrait_settings__3.bin",
            })
            {
                var packFile = runner.PackFileService.FindFile(path);
                Assert.That(packFile, Is.Not.Null, $"{path} is not in ui.pack or ui_3.pack");
                var data = packFile!.DataSource.ReadData();

                var file = PortraitSettingsFile.Parse(data);
                counts[path] = file.Entries.Count;
                bytes[path] = data;
                Assert.That(file.ToBytes(), Is.EqualTo(data), path);
            }

            foreach (var name in new[] { "portrait_settings__.bin", "portrait_settings__3.bin" })
                Assert.That(bytes[@"ui\portraits\units\" + name], Is.EqualTo(bytes[@"ui\portraits\portholes\" + name]), $"{name} differs between the two folders");

            Assert.That(counts[@"ui\portraits\portholes\portrait_settings__.bin"], Is.EqualTo(1402));
            Assert.That(counts[@"ui\portraits\portholes\portrait_settings__3.bin"], Is.EqualTo(209));

            var vanilla = PortraitSettingsFile.Parse(runner.PackFileService.FindFile(@"ui\portraits\portholes\portrait_settings__.bin")!.DataSource.ReadData());
            Assert.That(vanilla.Entries[258].ArtSetId, Is.EqualTo("wh2_dlc16_art_set_wef_sisters_of_twilight"));
            Assert.That(vanilla.Entries[258].Body.Bone, Is.EqualTo("shoulder_pad_left"));
        }
    }
}
