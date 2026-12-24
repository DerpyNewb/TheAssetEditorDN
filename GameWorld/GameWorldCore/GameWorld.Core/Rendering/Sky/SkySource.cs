using System.IO;
using Shared.Core.PackFiles;

namespace GameWorld.Core.Rendering.Sky
{
    public record SkySource(string Name, string Path, bool FromDisk)
    {
        const string Folder = @"skyboxes\tex";
        const string InterfaceCubemap = @"ui\3dui\lighting\ui_cubemap_hdr.dds";

        // Parts CA lays over a sky: none of them goes all the way round
        static readonly string[] s_notSkies = ["cloud_", "gobo_", "moon_", "skydome_", "_cloud_", "_clouds_", "_comets_", "_stars_", "_silho_"];

        public static SkySource OnDisk(string path) => new(System.IO.Path.GetFileName(path), path, true);

        public static List<SkySource> InPacks(IPackFileService packs)
        {
            var names = packs.GetActiveGamePackFileContainers()
                .SelectMany(x => x.GetAllFilesByFolder().TryGetValue(Folder, out var files) ? files : [])
                .Select(x => x.ToLowerInvariant())
                .ToHashSet();
            var skies = names.Where(x => IsSky(x, names))
                .Select(x => new SkySource(Trim(x), Folder + "\\" + x, false))
                .OrderBy(x => x.Name, StringComparer.Ordinal)
                .ToList();
            if (packs.FindFile(InterfaceCubemap) != null)
                skies.Insert(0, new SkySource(System.IO.Path.GetFileNameWithoutExtension(InterfaceCubemap), InterfaceCubemap, false));
            return skies;
        }

        // CA kept the older _diffuse copy of most skies beside the _base_colour one it uses
        static bool IsSky(string file, HashSet<string> names) =>
            (file.EndsWith("_base_colour.dds") || file.EndsWith("_diffuse.dds") && !names.Contains(Trim(file) + "_base_colour.dds"))
            && !s_notSkies.Any(x => x.StartsWith('_') ? file.Contains(x) : file.StartsWith(x));

        static string Trim(string file) => file.Replace("_base_colour.dds", "").Replace("_diffuse.dds", "");
    }
}
