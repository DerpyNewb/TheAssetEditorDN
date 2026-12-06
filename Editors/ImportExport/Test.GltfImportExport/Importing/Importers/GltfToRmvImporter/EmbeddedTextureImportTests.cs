using Shared.Core.PackFiles.Models.FileSources;
using Editors.TextureImportExport.Importing.Importers.PngToDds;
using Shared.Core.Settings;
using Shared.GameFormats.RigidModel.Types;
using System.Drawing;
using System.Drawing.Imaging;

namespace Test.GltfImportExport.Importing.Importers.GltfImporterTest;

public class EmbeddedTextureImportTests
{
    [Test]
    public void Import_MemoryImage_CreatesDdsWithoutSourcePath()
    {
        using var bitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
        bitmap.SetPixel(0, 0, Color.White);
        using var imageStream = new MemoryStream();
        bitmap.Save(imageStream, ImageFormat.Png);
        imageStream.Position = 0;

        var packFile = PngToDdsImporter.Import(
            imageStream,
            TextureType.Diffuse,
            GameTypeEnum.Warhammer3,
            "embedded.dds");

        // Read from the stream: a DDS named for the pack, with nothing on disk behind it
        var bytes = packFile.DataSource.ReadData();
        Assert.Multiple(() =>
        {
            Assert.That(packFile.Name, Is.EqualTo("embedded.dds"));
            Assert.That(packFile.DataSource, Is.Not.InstanceOf<FileSystemSource>());
            Assert.That(bytes.Take(4), Is.EqualTo("DDS "u8.ToArray()));
        });
    }
}
