using Shared.Core.PackFiles.Models;

namespace Editors.Shared.Core.ImportExport
{
    /// <summary>
    /// One choice in the Export window: a way to turn a pack file into a file on disk. A plugin adds one by
    /// registering it as IExporterViewModel. The window lists those whose <see cref="CanExportFile"/> isn't
    /// NotSupported, and shows the one that also implements IViewProvider with its view as its settings.
    /// </summary>
    public interface IExporterViewModel
    {
        public string DisplayName { get; }
        string OutputExtension { get; }
        string OutputFilter => $"File ({OutputExtension})|*{OutputExtension}";

        /// <summary>
        /// Gives an exporter view model the source file before its view is
        /// displayed or Execute is called. Existing exporters do not need
        /// source-specific setup, so the default implementation is a no-op.
        /// </summary>
        void Initialize(PackFile exportSource) { }

        public void Execute(PackFile exportSource, string outputPath, bool generateImporter);

        /// <summary>
        /// Execute for a caller with nobody at the screen, such as the pipe: it asks nothing and shows nothing. An
        /// exporter that does either overrides this. Returns what the user would have been told, and throws when
        /// nothing was exported.
        /// </summary>
        /// <param name="animations">Pack paths of the animations to put in the file; none by default.</param>
        IReadOnlyList<string> ExecuteUnattended(PackFile exportSource, string outputPath, IReadOnlyList<string> animations)
        {
            if (animations.Count != 0)
                throw new NotSupportedException($"{DisplayName} exports no animations");
            Execute(exportSource, outputPath, false);
            return [];
        }

        public ExportSupportEnum CanExportFile(PackFile file);
    }
}
