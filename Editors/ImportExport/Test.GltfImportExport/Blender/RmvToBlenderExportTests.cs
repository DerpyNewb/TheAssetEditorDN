using Shared.Core.Games;
using System.IO;
using System.Text;
using Editors.GltfImportExport.Blender;
using Editors.GltfImportExport.Exporting.Exporters.RmvToBlender;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.Core.PackFiles.Models.Containers;
using Shared.Core.Settings;
using Shared.GameFormats.RigidModel;
using Shared.TestUtility;
using Test.TestingUtility.TestUtility;

namespace Test.GltfImportExport.Blender;

public class RmvToBlenderExportTests
{
    internal const string KarlBody = @"variantmeshes\wh_variantmodels\hu1\emp\emp_karl_franz\emp_karl_franz.rigid_model_v2";
    internal const string KarlHammer = @"variantmeshes\wh_variantmodels\hu1\emp\emp_props\emp_karl_franz_hammer_2h_01.rigid_model_v2";

    internal static IPackFileService KarlPack() =>
        PackFileServiceTestHelper.CreateFromPackFile(PathHelper.GetDataFile("Karl_and_celestialgeneral.pack"));

    internal static string OutFolder(string name) => Directory.CreateTempSubdirectory($"ae_{name}_").FullName;

    internal static uint LodCount(byte[] rmv2) => ModelFactory.Create().LoadOnlyHeaders(rmv2).Header.LodCount;

    [Test]
    [CancelAfter(180_000)]
    public void ExportsKarlBodyWithAllLodsAndSkeleton()
    {
        var runner = BlenderRunnerTests.RealRunner();
        var pfs = KarlPack();
        var input = pfs.FindFile(KarlBody)!;
        var output = Path.Combine(OutFolder("karl"), "emp_karl_franz.blend");

        var result = new RmvToBlenderExporter(pfs, runner).Export(input, output);

        Assert.That(result.Ok, Is.True, result.Error);
        Assert.That(File.Exists(output), Is.True);
        Assert.That(result.Files[0].Lods, Is.EqualTo(LodCount(input.DataSource.ReadData())));
        Assert.That(result.Files[0].PackPath, Is.EqualTo(pfs.GetFullPath(input)));
        Assert.That(result.Warnings, Has.None.Contains("skeleton"));
        var skeleton = Shared.GameFormats.Animation.AnimationFile.Create(pfs.FindFile(@"animations\skeletons\humanoid01.anim")!);
        Assert.That(result.Files[0].Bones, Is.EqualTo(skeleton.Bones.Length), "the .blend's armature does not carry the skeleton");
    }

    [Test]
    [CancelAfter(180_000)]
    public void ExportsStaticHammerWithNoSkeleton()
    {
        var runner = BlenderRunnerTests.RealRunner();
        var pfs = KarlPack();
        var input = pfs.FindFile(KarlHammer)!;
        var output = Path.Combine(OutFolder("hammer"), "hammer.blend");

        var result = new RmvToBlenderExporter(pfs, runner).Export(input, output);

        Assert.That(result.Ok, Is.True, result.Error);
        Assert.That(File.Exists(output), Is.True);
        Assert.That(result.Files[0].Lods, Is.EqualTo(LodCount(input.DataSource.ReadData())));
        Assert.That(result.Warnings, Has.None.Contains("skeleton"));
        Assert.That(result.Files[0].Bones, Is.EqualTo(0));
    }

    [Test]
    [CancelAfter(180_000)]
    public void ExportWarnsOnMissingTexturesAndStillWritesBlend()
    {
        var runner = BlenderRunnerTests.RealRunner();
        var bytes = KarlPack().FindFile(KarlBody)!.DataSource.ReadData();
        var pfs = PackFileServiceTestHelper.Create();
        var container = pfs.CreateNewPackFileContainer("bare", PackFileType.MOD);
        pfs.AddFilesToPack(container, [new NewPackFileEntry(Path.GetDirectoryName(KarlBody)!, PackFile.CreateFromBytes("emp_karl_franz.rigid_model_v2", bytes))]);
        var input = pfs.FindFile(KarlBody)!;
        var output = Path.Combine(OutFolder("bare"), "karl.blend");

        var result = new RmvToBlenderExporter(pfs, runner).Export(input, output);

        Assert.That(result.Ok, Is.True, result.Error);
        Assert.That(File.Exists(output), Is.True);
        Assert.That(result.Warnings, Has.Some.Contains(".dds"));
        Assert.That(result.Warnings, Has.Some.Contains("skeleton"), "the bare pack has no humanoid01.anim either");
    }

    [TestCase(@"..\..\", "")]
    [TestCase(@"x\c:", "c:")]   // a drive without a folder is the current one there
    public void AModelWhosePathsLeadOutOfTheFolderWritesNothingThere(string before, string beforeModel)
    {
        var name = $"ae_out_{Guid.NewGuid():N}";
        var texture = $"{before}{name}.dds";
        var skeleton = $"{before}{name}";
        var model = $"{beforeModel}{name}.rigid_model_v2";
        var bytes = KarlPack().FindFile(KarlBody)!.DataSource.ReadData();
        Overwrite(bytes, "humanoid01", skeleton);
        Overwrite(bytes, "emp_karl_franz_body_01_base_colour.dds", texture);
        var pfs = PackFileServiceTestHelper.Create();
        var container = pfs.CreateNewPackFileContainer("downloaded", PackFileType.MOD);
        ((PackFileContainer)container).AddOrUpdateFile($@"test\{model}", PackFile.CreateFromBytes(model, bytes));
        ((PackFileContainer)container).AddOrUpdateFile(texture, PackFile.CreateFromBytes(name + ".dds", [1]));
        ((PackFileContainer)container).AddOrUpdateFile($@"animations\skeletons\{skeleton}.anim", PackFile.CreateFromBytes(name + ".anim", [1]));
        var folder = OutFolder("out");
        var settings = new ApplicationSettingsService(Game.Warhammer3);
        settings.CurrentSettings.BlenderPath = Path.Combine(folder, "blender.exe");
        File.WriteAllText(settings.CurrentSettings.BlenderPath, "not a program");

        var result = new RmvToBlenderExporter(pfs, new BlenderRunner(settings)).Export(pfs.FindFile($@"test\{model}")!, Path.Combine(folder, "a", "b", "karl.blend"));

        Assert.That(result.Warnings, Has.Some.Contains(texture).And.Some.Contains("not exported"));
        Assert.That(result.Warnings, Has.None.Contains("without its rig"), "the skeleton was not found, so the test proves nothing about it");
        Assert.That(Directory.GetFiles(folder, name + "*", SearchOption.AllDirectories), Is.Empty);
        Assert.That(Directory.GetFiles(Path.Combine(Path.GetTempPath(), "AssetEditor"), name + "*"), Is.Empty);
        Assert.That(Directory.GetFileSystemEntries(Path.GetFullPath("c:"), name + "*"), Is.Empty);
    }

    // The whole zero-ended text that holds "old"
    static void Overwrite(byte[] bytes, string old, string replacement)
    {
        var found = bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(old));
        Assert.That(found, Is.GreaterThan(0), old);
        var start = Array.LastIndexOf(bytes, (byte)0, found) + 1;
        bytes.AsSpan(start, Array.IndexOf(bytes, (byte)0, start) - start).Clear();
        Encoding.ASCII.GetBytes(replacement).CopyTo(bytes, start);
    }
}
