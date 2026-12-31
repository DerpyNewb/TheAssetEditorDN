namespace Shared.Core.PackFiles.Models.Containers
{
    public static class PackPathsOnDisk
    {
        /// <summary>The packs on disk a container was read from: its own, or those merged into it, as all of the game's are.</summary>
        public static IEnumerable<string> PathsOnDisk(this IPackFileContainer container)
        {
            IEnumerable<string> merged = container switch
            {
                PackFileContainer pack => pack.SourcePackFilePaths,
                CachedPackFileContainer cached => cached.SourcePackFilePaths,
                _ => []
            };
            return string.IsNullOrEmpty(container.SystemFilePath) ? merged : merged.Prepend(container.SystemFilePath);
        }
    }
}
