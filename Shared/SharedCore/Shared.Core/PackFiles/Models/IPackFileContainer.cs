using Shared.Core.Games;
using Shared.Core.PackFiles.Utility;

namespace Shared.Core.PackFiles.Models
{
    public interface IPackFileContainer
    {
        string Name { get; }
        bool IsReadOnly { get; set; }
        bool IsCaPackFile { get; set; }
        string? SystemFilePath { get; }
        PackFileSettings PackFileSettings { get; }
        PackFileContainerType ContainerType { get; }

        void SaveSettings();

        int GetFileCount();
        PackFile? FindFile(string path);
        bool ContainsFile(string path);
        // Null when this pack doesn't hold the file. Another file with the same name is not a match.
        string? GetFullPath(PackFile file);

        Dictionary<string, PackFile> GetAllFiles();
        SortedDictionary<string, List<string>> GetAllFilesByFolder();

        List<(string Path, PackFile File)> SearchFiles(string? textFilter, IReadOnlyList<string>? extensions);

        /// <summary>The paths that hold the text, ignoring case. With a * or a ? in it, the paths whose end the pattern fits.</summary>
        List<string> SearchPaths(string text) => PackFileListSearch.SearchPaths(GetAllFiles().Keys, text);
    }
}
