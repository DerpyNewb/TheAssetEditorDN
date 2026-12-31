using System.Diagnostics;
using Shared.Core.Games;
using Shared.Core.PackFiles.Models;
using Shared.Core.PackFiles.Models.Containers;
using Shared.Core.PackFiles.Utility;

namespace Shared.CoreTest.PackFiles.Models.Containers
{
    // The game's files are in a database and a mod's in a dictionary; both have to find the same paths.
    internal class SearchPathsTests
    {
        static readonly string[] s_paths = [@"vfx\dlc\wh3_hellcannon_soul.xml", @"vfx\dlc\wh3_hellcannon_soul.xml.bak", @"vfx\hellcannonXsoul.xml", @"audio\hellcannon.wem", @"ui\100%_done.png", @"ui\100x_done.png"];

        static IPackFileContainer Container(bool cached, IEnumerable<string> paths)
        {
            if (cached)
                return CachedPackFileContainer.CreateFromFileList("Game", paths.Select(x => (x, Path.GetFileName(x), 0L, 10L, false, false, CompressionFormat.None, 0u)).ToArray(),
                    useInMemoryDb: true, game: Game.Warhammer3, systemFilePath: @"c:\game\data", sourcePackFilePath: @"c:\game\data\pack1.pack");
            var pack = PackFileContainer.CreateCaPackFile("Mod", Game.Warhammer3, @"c:\mod.pack");
            foreach (var path in paths)
                pack.AddOrUpdateFile(path, PackFile.CreateFromBytes(Path.GetFileName(path), []));
            return pack;
        }

        [TestCase("HELLCANNON", 4)]
        [TestCase(@"dlc\wh3", 2)]
        [TestCase(@"vfx\*hellcannon*.xml", 2)]
        [TestCase(@"*.xml", 2)]
        [TestCase(@"hellcannon?soul.xml", 2)]
        [TestCase("hellcannon_soul", 2)]
        [TestCase("100%_", 1)]
        [TestCase("nothing", 0)]
        public void SearchPaths_FindsTheSamePaths_InTheGamesCacheAndInAMod(string text, int count)
        {
            var game = Container(true, s_paths).SearchPaths(text);
            Assert.That(game, Has.Count.EqualTo(count), string.Join(", ", game));
            Assert.That(Container(false, s_paths).SearchPaths(text), Is.EquivalentTo(game));
        }

        // A search through the pipe took 4.4 to 5.8 s, because it made an object of each of the game's 750,000 files.
        [Test]
        public void SearchPaths_CostsFarLessThanListingEveryFile()
        {
            var game = Container(true, Enumerable.Range(0, 200_000).Select(i => $@"folder{i % 500}\file{i}.dds"));
            game.SearchPaths("warm up");
            var clock = Stopwatch.StartNew();
            var all = game.GetAllFiles();
            var listing = clock.Elapsed;
            clock.Restart();
            var found = game.SearchPaths("file77777.dds");
            Assert.That((all.Count, found.Single()), Is.EqualTo((200_000, @"folder277\file77777.dds")));
            Assert.That(clock.Elapsed, Is.LessThan(listing / 4), $"listing took {listing.TotalMilliseconds:0} ms, the search {clock.Elapsed.TotalMilliseconds:0} ms");
        }
    }
}
