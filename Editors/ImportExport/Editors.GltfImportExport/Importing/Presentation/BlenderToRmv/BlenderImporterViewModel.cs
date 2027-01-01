using Shared.Core.Games;
using CommunityToolkit.Mvvm.ComponentModel;
using Editors.GltfImportExport.Importing.Importers.BlenderToRmv;
using Editors.TextureImportExport.Misc;
using Shared.Core.PackFiles.Models;
using Shared.Core.Services;
using Shared.Core.Settings;
using Shared.Ui.Common.DataTemplates;

namespace Editors.GltfImportExport.Importing.Presentation.BlenderToRmv
{
    public partial class BlenderImporterViewModel(BlenderImporter importer, IStandardDialogs dialogs)
        : ObservableObject, IImporterViewModel, IViewProvider<BlenderImporterView>
    {
        public string DisplayName => "Blender or OBJ";
        public string OutputExtension => ".rigid_model_v2";
        public string[] InputExtensions => [".blend", ".obj"];

        public record VersionChoice(int Value, string Label);

        /// <summary>0 keeps each model's own version.</summary>
        public VersionChoice[] Versions { get; } = [new(0, "Keep the model's own"), new(6, "6"), new(7, "7"), new(8, "8")];

        [ObservableProperty] string _skeletonName = "";
        [ObservableProperty] int _version = 0;
        [ObservableProperty] bool _generateLods = false;

        public ImportSupportEnum CanImportFile(PackFile file) =>
            FileExtensionHelper.IsBlenderImportFile(file.Name) ? ImportSupportEnum.HighPriority : ImportSupportEnum.NotSupported;

        public ImportResult Execute(PackFile importSource, string outputPath, IPackFileContainer packFileContainer, Game gameType, IProgress<TaskProgress>? progress, CancellationToken cancellationToken)
        {
            // On the UI thread: Blender asks for blender.exe when it is not found, waits behind its busy window and asks before
            // writing a file back over the one it was exported from. The import window shows what it wrote.
            BlenderImportOutcome Import() => RunImport(importSource, outputPath, packFileContainer, gameType, AskToReplace, true);
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            return Describe(dispatcher == null ? Import() : dispatcher.Invoke(Import));
        }

        // Off the UI thread Blender shows nothing. A model always goes into the folder asked for, never back over its original.
        public ImportResult ExecuteUnattended(PackFile importSource, string outputPath, IPackFileContainer packFileContainer, Game game, bool replace, CancellationToken cancellationToken) =>
            Describe(RunImport(importSource, outputPath, packFileContainer, game, null, replace));

        BlenderImportOutcome RunImport(PackFile source, string folder, IPackFileContainer pack, Game game, Func<string, bool>? replaceOriginal, bool overwrite) =>
            importer.Import(source.Name, pack, folder, string.IsNullOrWhiteSpace(SkeletonName) ? null : SkeletonName.Trim(), Version, GenerateLods, replaceOriginal, game, overwrite);

        static ImportResult Describe(BlenderImportOutcome outcome)
        {
            var result = outcome.Result;
            return result.Ok
                ? ImportResult.Success(outcome.AddedPackPaths, result.Warnings)
                : new ImportResult(false, [], result.Warnings, [result.Error ?? "Blender failed without a message."]);
        }

        bool AskToReplace(string originalPath) =>
            dialogs.ShowYesNoBox(
                $"This file was exported by AssetEditor from {originalPath}.\n\nWrite it back to that path? Any file already there is replaced. Choose No to import it into the folder you picked instead.",
                "Import from Blender") == ShowMessageBoxResult.OK;
    }
}
