using Shared.Core.Services;
using Shared.Core.Games;
using Shared.Core.PackFiles.Models;

namespace Editors.Shared.Core.ImportExport
{
    /// <summary>
    /// One choice in the Import window: a way to turn a file on disk into pack files. A plugin adds one by
    /// registering it as IImporterViewModel. <see cref="InputExtensions"/> fill the file picker's filter, and the
    /// window lists those whose <see cref="CanImportFile"/> isn't NotSupported for the picked file.
    /// </summary>
    public interface IImporterViewModel
    {
        public string DisplayName { get; }
        string OutputExtension { get; }
        string[] InputExtensions { get; }
        bool SupportsCancellation => false;

        /// <summary>
        /// Called once the input file is known, so the importer can fill in defaults from it.
        /// </summary>
        void Initialize(PackFile inputFile) { }

        /// <summary>
        /// Runs on a background thread. Progress and cancellation are optional for importers that don't support them.
        /// </summary>
        ImportResult Execute(PackFile importSource, string outputPath, IPackFileContainer packFileContainer, Game game, IProgress<TaskProgress>? progress, CancellationToken cancellationToken);

        /// <summary>
        /// Execute for a caller with nobody at the screen, such as the pipe: it asks nothing and shows nothing. An
        /// importer that does either, or that can write over files of the pack, overrides this. Its files go into the pack in one
        /// call of <see cref="PackFileDispatcherWriter"/>, which makes the undo step; written another way, they get none.
        /// </summary>
        /// <param name="replace">Whether files already in the pack may be replaced.</param>
        ImportResult ExecuteUnattended(PackFile importSource, string outputPath, IPackFileContainer packFileContainer, Game game, bool replace, CancellationToken cancellationToken) =>
            Execute(importSource, outputPath, packFileContainer, game, null, cancellationToken);

        public ImportSupportEnum CanImportFile(PackFile file);
    }
}
