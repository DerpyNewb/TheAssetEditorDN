using Microsoft.Xna.Framework;
using Shared.ByteParsing;
using Shared.GameFormats.RigidModel;
using Shared.GameFormats.RigidModel.MaterialHeaders;
using Shared.GameFormats.RigidModel.Vertex;
using Test.TestingUtility.TestUtility;

namespace GameWorld.Core.Test.GameFormats;

public class RigidModelFormatTests
{
    static readonly string s_dataFolder = PathHelper.GetDataFolder("Data");

    static IEnumerable<string> ModelsOfVersion(params uint[] versions) => Directory
        .GetFiles(s_dataFolder, "*.rigid_model_v2", SearchOption.AllDirectories)
        .Where(path => versions.Contains(ReadVersion(path)))
        .Select(path => Path.GetRelativePath(s_dataFolder, path))
        .OrderBy(path => path);

    // The version sits after the 4-byte signature; only the header is read while the tests are being found
    static uint ReadVersion(string path)
    {
        using var stream = File.OpenRead(path);
        Span<byte> header = stackalloc byte[8];
        stream.ReadExactly(header);
        return BitConverter.ToUInt32(header[4..]);
    }

    public static IEnumerable<string> PreV8Models => ModelsOfVersion(6, 7);
    public static IEnumerable<string> V8Models => ModelsOfVersion(8);
    public static IEnumerable<string> V9Models => ModelsOfVersion(9);

    // A source that finds nothing runs no cases and passes quietly
    [Test]
    public void TheTestDataHasModelsOfEachVersion()
    {
        Assert.That(PreV8Models, Is.Not.Empty, "v6/v7 models");
        Assert.That(V8Models, Is.Not.Empty, "v8 models");
        Assert.That(V9Models, Is.Not.Empty, "v9 models");
    }

    // V9 stores halves like v6/v7, with the W of the full detail LODs a scale, and for the static LODs whatever the
    // game wrote there. It is not known that the game ignores it, so it has to come back as it was.
    [TestCaseSource(nameof(V9Models))]
    public void V9Model_LoadAndSave_IsByteIdentical(string relativePath)
    {
        var original = File.ReadAllBytes(Path.Combine(s_dataFolder, relativePath));

        var saved = ModelFactory.Create().Save(ModelFactory.Create().Load(original));

        Assert.That(saved, Is.EqualTo(original));
    }

    // Before v8, CA writes positions as plain halves, so every field of a vanilla file can be
    // reproduced exactly: static vertex colour, the material's alignment bytes and position W.
    [TestCaseSource(nameof(PreV8Models))]
    public void PreV8Model_LoadAndSave_IsByteIdentical(string relativePath)
    {
        var original = File.ReadAllBytes(Path.Combine(s_dataFolder, relativePath));

        var saved = ModelFactory.Create().Save(ModelFactory.Create().Load(original));

        Assert.That(saved, Is.EqualTo(original));
    }

    // v8 positions use the W-scale precision trick, where more than one W can give the same
    // position, so the bytes may differ from CA's. Everything decoded from them must not.
    [TestCaseSource(nameof(V8Models))]
    public void V8Model_LoadAndSave_KeepsEveryVertex(string relativePath)
    {
        var original = ModelFactory.Create().Load(File.ReadAllBytes(Path.Combine(s_dataFolder, relativePath)));

        var reloaded = ModelFactory.Create().Load(ModelFactory.Create().Save(original));

        for (var lodIndex = 0; lodIndex < original.ModelList.Length; lodIndex++)
        {
            for (var modelIndex = 0; modelIndex < original.ModelList[lodIndex].Length; modelIndex++)
            {
                var expected = original.ModelList[lodIndex][modelIndex].Mesh.VertexList;
                var actual = reloaded.ModelList[lodIndex][modelIndex].Mesh.VertexList;
                Assert.That(actual.Select(x => x.Position), Is.EqualTo(expected.Select(x => x.Position)), $"Lod {lodIndex} mesh {modelIndex} positions");
                Assert.That(actual.Select(x => x.Colour), Is.EqualTo(expected.Select(x => x.Colour)), $"Lod {lodIndex} mesh {modelIndex} colours");
                Assert.That(actual.Select(x => x.Uv), Is.EqualTo(expected.Select(x => x.Uv)), $"Lod {lodIndex} mesh {modelIndex} uvs");
            }
        }
    }

    // The V9 static LODs (4 and 5) have garbage in the position W (0x0001-0x0014, ~1e-7 as a half). Treating
    // it as a scale collapsed those LODs to the origin; they must keep the size and place of the full detail LOD.
    [Test]
    public void IonV9Model_LowLodsKeepTheirPositions()
    {
        var path = Path.Combine(s_dataFolder, "Ion_Pack", "ION_head.rigid_model_v2");

        var file = ModelFactory.Create().Load(File.ReadAllBytes(path));

        static (Vector3 Min, Vector3 Max) Bounds(RmvFile file, int lod)
        {
            var positions = file.ModelList[lod].SelectMany(x => x.Mesh.VertexList).Select(x => x.GetPosistionAsVec3()).ToList();
            return (positions.Aggregate(Vector3.Min), positions.Aggregate(Vector3.Max));
        }

        var full = Bounds(file, 0);
        var fullSize = full.Max - full.Min;
        var fullCentre = (full.Max + full.Min) / 2;
        TestContext.Out.WriteLine($"lod 0: {full.Min} - {full.Max}");
        Assert.That(fullSize.Length(), Is.GreaterThan(0.1f));
        foreach (var lod in new[] { 4, 5 })
        {
            var bounds = Bounds(file, lod);
            TestContext.Out.WriteLine($"lod {lod}: {bounds.Min} - {bounds.Max}");
            Assert.That((bounds.Max - bounds.Min).Length(), Is.EqualTo(fullSize.Length()).Within(fullSize.Length() * 0.5f), $"lod {lod} size");
            Assert.That(((bounds.Max + bounds.Min) / 2 - fullCentre).Length(), Is.LessThan(fullSize.Length() * 0.5f), $"lod {lod} centre");
        }
    }

    [TestCase(RmvVersionEnum.RMV2_V6, false, 1)]
    [TestCase(RmvVersionEnum.RMV2_V7, false, 1)]
    [TestCase(RmvVersionEnum.RMV2_V6, true, 0)]
    [TestCase(RmvVersionEnum.RMV2_V7, true, 0)]
    public void PreV8Position_IsWrittenWithCasW(RmvVersionEnum version, bool isSkinned, float expectedW)
    {
        var position = new Vector4(0.123f, 1.7f, -0.42f, 1);

        var encoded = VertexLoadHelper.CreatePositionForVersion(position, version, isSkinned);

        Assert.That((float)encoded.W, Is.EqualTo(expectedW));
        Assert.That((float)encoded.Y, Is.EqualTo((float)Shared.ByteParsing.HalfConversion.FromFloat(position.Y)));
    }

    [TestCase(RmvVersionEnum.RMV2_V6, 70000f)]
    [TestCase(RmvVersionEnum.RMV2_V7, -70000f)]
    [TestCase(RmvVersionEnum.RMV2_V7, float.NaN)]
    public void PreV8Position_OutsideHalf_Throws(RmvVersionEnum version, float x)
    {
        Assert.Throws<Exception>(() => VertexLoadHelper.CreatePositionForVersion(new Vector4(x, 0, 0, 1), version, false));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void V8Position_UsesTheWScaleTrick(bool isSkinned)
    {
        var encoded = VertexLoadHelper.CreatePositionForVersion(new Vector4(0.123f, 1.7f, -0.42f, 1), RmvVersionEnum.RMV2_V8, isSkinned);

        Assert.That((float)encoded.W, Is.InRange(1.0f, 2.0f));
    }

    [TestCase(float.NaN)]
    [TestCase(float.PositiveInfinity)]
    [TestCase(-1e6f)]
    [TestCase(1e6f)]
    public void V8Position_NoHalfCanHold_Throws(float x)
    {
        Assert.Throws<Exception>(() => VertexLoadHelper.CreatePositionForVersion(new Vector4(x, 0, 0, 1), RmvVersionEnum.RMV2_V8, false));
    }

    // Past half's 65504, W carries the rest, on either side of zero
    [TestCase(-70000f)]
    [TestCase(70000f)]
    public void V8Position_PastHalfRange_IsKeptByW(float x)
    {
        var encoded = VertexLoadHelper.CreatePositionForVersion(new Vector4(x, 0, 0, 1), RmvVersionEnum.RMV2_V8, false);

        Assert.That((float)encoded.X * (float)encoded.W, Is.EqualTo(x));
    }

    [Test]
    public void Weights_ThatSumToOne_StillSumTo255()
    {
        Assert.That(VertexLoadHelper.CreateWeightBytes([0.5f, 0.5f]).Sum(b => b), Is.EqualTo(255));
        Assert.That(VertexLoadHelper.CreateWeightBytes([0.7f, 0.1f, 0.1f, 0.1f]).Sum(b => b), Is.EqualTo(255));
        Assert.That(VertexLoadHelper.CreateWeightBytes([0.2f, 0.2f]), Is.EqualTo(new byte[] { 51, 51 }), "a sum other than one is written as it is");
    }

    [Test]
    public void Weights_ReadFromBytes_SaveBackUnchanged()
    {
        for (var b = 0; b < 256; b++)
        {
            Assert.That(VertexLoadHelper.CreateWeightBytes([b / 255.0f, (255 - b) / 255.0f]), Is.EqualTo(new[] { (byte)b, (byte)(255 - b) }));
            Assert.That(VertexLoadHelper.CreateWeightBytes([b / 255.0f, 0, 0, 0]), Is.EqualTo(new[] { (byte)b, (byte)0, (byte)0, (byte)0 }));
        }
    }

    [Test]
    public void FixLengthString_CutsAtACharacter()
    {
        var bytes = ByteHelper.CreateFixLengthString("aé", 3);

        Assert.That(bytes, Is.EqualTo(new byte[] { (byte)'a', 0, 0 }));
    }

    [Test]
    public void FixLengthString_KeepsItsTerminator()
    {
        Assert.That(ByteHelper.CreateFixLengthString("abc", 3), Is.EqualTo(new byte[] { (byte)'a', (byte)'b', 0 }));
        Assert.That(ByteHelper.CreateFixLengthString("ab", 3), Is.EqualTo(new byte[] { (byte)'a', (byte)'b', 0 }));
    }

    [TestCase(-1)]
    [TestCase(int.MaxValue)]
    [TestCase(1)]
    public void ByteArrayToStructure_OutsideTheBuffer_Throws(int offset)
    {
        var e = Assert.Throws<Exception>(() => ByteHelper.ByteArrayToStructure<uint>(new byte[4], offset));
        Assert.That(e!.Message, Does.Contain("does not fit"));
    }

    [Test]
    public void Save_WithRawAndDecodedVertices_Throws()
    {
        var file = ModelFactory.Create().Load(File.ReadAllBytes(Path.Combine(s_dataFolder, V8Models.First())));
        var mesh = file.ModelList[0][0].Mesh;
        Assert.That(mesh.VertexList, Is.Not.Empty, "precondition: decoded vertices");
        mesh.RawVertexData = new byte[16];

        var e = Assert.Throws<Exception>(() => ModelFactory.Create().Save(file));
        Assert.That(e!.Message, Does.Contain("both raw vertex bytes and decoded vertices"));
    }

    [Test]
    public void Load_VertexBlockEndingBeforeItStarts_Throws()
    {
        var bytes = File.ReadAllBytes(Path.Combine(s_dataFolder, V8Models.First()));
        var file = ModelFactory.Create().Load(bytes);
        var header = file.ModelList[0][0].CommonHeader;
        Assert.That(header.VertexOffset, Is.GreaterThan(header.VertexCount), "precondition: room to move the index offset back");
        // A negative block of exactly one byte per vertex divides evenly, which the old size check let through
        header.IndexOffset = header.VertexOffset - header.VertexCount;
        ByteHelper.GetBytes(header).CopyTo(bytes, (int)file.LodHeaders[0].FirstMeshOffset);

        var e = Assert.Throws<Exception>(() => ModelFactory.Create().Load(bytes));
        Assert.That(e!.Message, Does.Contain("outside"));
    }

    [Test]
    public void VertexColour_IsUnormBytes()
    {
        var colour = VertexLoadHelper.CreateColourFromBytes(255, 0, 128, 191);
        var bytes = VertexLoadHelper.CreateColourBytes(colour);

        Assert.That(colour, Is.EqualTo(new Vector4(1, 0, 128 / 255.0f, 191 / 255.0f)));
        Assert.That((bytes.X, bytes.Y, bytes.Z, bytes.W), Is.EqualTo(((byte)255, (byte)0, (byte)128, (byte)191)));
    }

    [TestCase(ModelMaterialEnum.cloth)]
    [TestCase(ModelMaterialEnum.weighted_cloth)]
    [TestCase(ModelMaterialEnum.collision_shape)]
    [TestCase(ModelMaterialEnum.rope)]
    public void PhysicsMaterial_KeepsItsTrailingBlock(ModelMaterialEnum materialId)
    {
        var factory = MaterialFactory.Create();
        var material = (WeightedMaterial)factory.CreateMaterial(materialId);
        material.BinaryVertexFormat = VertexFormat.Static;
        material.PhysicsBlock = [1, 2, 3, 4, 5, 6, 7, 8, 9];
        material.AlignmentPadding = [0xAB, 0xCD];
        var bytes = factory.Save(materialId, material);

        var loaded = (WeightedMaterial)factory.LoadMaterial(bytes, 0, RmvVersionEnum.RMV2_V8, materialId, bytes.Length);

        Assert.That(loaded.PhysicsBlock, Is.EqualTo(material.PhysicsBlock));
        Assert.That(loaded.AlignmentPadding, Is.EqualTo(material.AlignmentPadding));
        Assert.That(factory.Save(materialId, loaded), Is.EqualTo(bytes));
    }

    [Test]
    public void MaterialWithNoCreatorOfItsOwn_SavesLikeItLoads()
    {
        var factory = MaterialFactory.Create();
        var material = (WeightedMaterial)factory.CreateMaterial(ModelMaterialEnum.default_type);
        material.BinaryVertexFormat = VertexFormat.Static;
        var bytes = factory.Save(ModelMaterialEnum.default_type, material);

        var loaded = factory.LoadMaterial(bytes, 0, RmvVersionEnum.RMV2_V8, ModelMaterialEnum.ship_ambientmap, bytes.Length);

        Assert.That(factory.Save(ModelMaterialEnum.ship_ambientmap, loaded), Is.EqualTo(bytes));
    }

    [Test]
    public void ParamListClone_CopiesTheValues()
    {
        var list = new ParamList<int>();
        list.Set(WeightedParamterIds.IntParams_Alpha_index, 1);
        list.Set(WeightedParamterIds.IntParams_Dirt_index, 2);

        var clone = list.Clone();
        clone.Set(WeightedParamterIds.IntParams_Alpha_index, 5);

        Assert.That(clone.Values, Is.EqualTo(new[] { (0, 5), (2, 2) }));
        Assert.That(list.Get(WeightedParamterIds.IntParams_Alpha_index), Is.EqualTo(1));
    }
}
