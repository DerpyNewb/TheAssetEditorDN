using Editors.GltfImportExport.Blender;
using Editors.Shared.Core.ImportExport;
using Editors.GltfImportExport.Exporting.Exporters.RmvToBlender;
using Editors.TextureImportExport.Misc;
using Shared.Core.PackFiles.Models;
using Shared.Ui.Common.DataTemplates;

namespace Editors.GltfImportExport.Exporting.Presentation.RmvToBlender
{
    public class RmvToObjExporterViewModel(RmvToBlenderExporter exporter) : IExporterViewModel, IViewProvider<BlenderNoteView>
    {
        public string DisplayName => "OBJ (.obj, LOD0 only)";
        public string OutputExtension => ".obj";
        public string OutputFilter => "Wavefront OBJ (*.obj)|*.obj";
        public string Note => "The best LOD only, with textures, through Blender. An OBJ has no LODs, skeleton, weights or pivot, so use Blender (.blend) for a model you will bring back.";

        public ExportSupportEnum CanExportFile(PackFile file) =>
            FileExtensionHelper.IsRmvFile(file.Name) ? ExportSupportEnum.Supported : ExportSupportEnum.NotSupported;

        public void Execute(PackFile exportSource, string outputPath, bool generateImporter) =>
            BlenderResultReport.Show("Export to OBJ", exporter.ExportObj(exportSource, outputPath));

        public IReadOnlyList<string> ExecuteUnattended(PackFile exportSource, string outputPath, IReadOnlyList<string> animations)
        {
            if (animations.Count != 0)
                throw new NotSupportedException($"{OutputExtension} files are exported without animations; glb and gltf take them");
            var result = exporter.ExportObj(exportSource, outputPath);
            return result.Ok ? result.Warnings : throw new InvalidOperationException(result.Error ?? "Blender failed without a message.");
        }
    }
}
