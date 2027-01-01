using Shared.Core.Services;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using Editors.TextureImportExport.Importing.Importers.PngToDds;
using Editors.TextureImportExport.Misc;
using Shared.Core.Games;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.GameFormats.RigidModel.Types;
using Shared.Ui.Common.DataTemplates;

namespace Editors.TextureImportExport.Importing.Presentation.PngToDds
{
    /// <summary>An image file as a .dds of the same name in the folder it was imported into, in the format the game uses for that kind of texture.</summary>
    public partial class PngToDdsImporterViewModel(IPackFileService packFileService) : ObservableObject, IImporterViewModel, IViewProvider<PngToDdsImporterView>
    {
        public string DisplayName => "Texture (image to DDS)";
        public string OutputExtension => ".dds";
        public string[] InputExtensions => [".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff"];

        public TextureType[] TextureTypes { get; } = [TextureType.BaseColour, TextureType.MaterialMap, TextureType.Normal, TextureType.Mask, TextureType.Diffuse, TextureType.Specular, TextureType.Gloss];

        [ObservableProperty, NotifyPropertyChangedFor(nameof(CanConvertFromBlender))] TextureType _textureType = TextureType.BaseColour;
        [ObservableProperty] bool _convertFromBlender = true;
        [ObservableProperty] bool _overwriteExisting = false;

        // Only material and normal maps have a Blender layout to convert from.
        public bool CanConvertFromBlender => TextureType is TextureType.MaterialMap or TextureType.Normal;

        public ImportSupportEnum CanImportFile(PackFile file) =>
            InputExtensions.Contains(Path.GetExtension(file.Name).ToLowerInvariant()) ? ImportSupportEnum.HighPriority : ImportSupportEnum.NotSupported;

        public void Initialize(PackFile inputFile) => TextureType = GuessTextureType(Path.GetFileNameWithoutExtension(inputFile.Name));

        public ImportResult Execute(PackFile importSource, string outputPath, IPackFileContainer packFileContainer, Game gameType, IProgress<TaskProgress>? progress, CancellationToken cancellationToken)
        {
            try
            {
                // Lower case: since WH3 6.1 an upper-case letter in a pack path crashes the game.
                var name = Path.GetFileNameWithoutExtension(importSource.Name).ToLowerInvariant() + ".dds";
                var dds = PngToDdsImporter.Import(importSource.DataSource.ReadData(), TextureType, gameType, name, CanConvertFromBlender && ConvertFromBlender);
                var path = Path.Combine(outputPath, name);
                var conflicts = PackFileDispatcherWriter.AddFilesToPackIfNoConflicts(packFileService, packFileContainer, [new NewPackFileEntry(outputPath, dds)], [path], OverwriteExisting);
                if (conflicts.Count != 0)
                    return ImportResult.Failure([$"{path} already exists. Tick Overwrite existing file to replace it."]);
                return ImportResult.Success([path]);
            }
            catch (Exception e)
            {
                return ImportResult.Failure(e);
            }
        }

        public ImportResult ExecuteUnattended(PackFile importSource, string outputPath, IPackFileContainer packFileContainer, Game game, bool replace, CancellationToken cancellationToken)
        {
            OverwriteExisting = replace;
            return Execute(importSource, outputPath, packFileContainer, game, null, cancellationToken);
        }

        // From CA's suffixes, and the ones this editor's own exports and Blender's add.
        public static TextureType GuessTextureType(string fileName)
        {
            var name = fileName.ToLowerInvariant();
            return name switch
            {
                _ when name.Contains("normal") => TextureType.Normal,
                _ when name.Contains("material") => TextureType.MaterialMap,
                _ when name.Contains("mask") => TextureType.Mask,
                _ when name.Contains("spec") => TextureType.Specular,
                _ when name.Contains("gloss") => TextureType.Gloss,
                _ when name.Contains("diffuse") => TextureType.Diffuse,
                _ => TextureType.BaseColour,
            };
        }
    }
}
