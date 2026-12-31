using System.IO.Enumeration;
using Shared.Core.PackFiles.Models;

namespace Shared.Core.PackFiles.Utility
{
    /// <summary>The searches of the containers that hold their files in a dictionary of pack paths.</summary>
    static class PackFileListSearch
    {
        public static List<(string FileName, PackFile Pack)> FindAllWithExtention(Dictionary<string, PackFile> files, string extention)
        {
            extention = extention.ToLower();
            return files.Where(x => Path.GetExtension(x.Key) == extention).Select(x => (x.Key, x.Value)).ToList();
        }

        public static bool IsPattern(string text) => text.AsSpan().ContainsAny('*', '?');

        public static List<string> SearchPaths(IEnumerable<string> paths, string text)
        {
            if (IsPattern(text) == false)
                return paths.Where(x => x.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();

            // A single \ would escape the character after it
            var pattern = "*" + text.Replace(@"\", @"\\");
            return paths.Where(x => FileSystemName.MatchesSimpleExpression(pattern, x)).ToList();
        }

        /// <summary>An extension matches anywhere in the file name. The results come in the order a saved pack has them.</summary>
        public static List<(string Path, PackFile File)> SearchFiles(Dictionary<string, PackFile> files, string? textFilter, IReadOnlyList<string>? extensions)
        {
            return files
                .Where(x => extensions == null || extensions.Count == 0 || extensions.Any(e => x.Value.Name.Contains(e, StringComparison.OrdinalIgnoreCase)))
                .Where(x => string.IsNullOrWhiteSpace(textFilter) || x.Value.Name.Contains(textFilter, StringComparison.OrdinalIgnoreCase))
                .OrderBy(x => x.Key, PackFileSortHelper.PathComparer)
                .Select(x => (x.Key, x.Value))
                .ToList();
        }
    }
}
