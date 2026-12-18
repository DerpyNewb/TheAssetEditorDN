using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Octokit;
using Shared.Core.Services;

namespace AssetEditor.Services
{
    public class VersionChecker
    {
        private static readonly ILogger s_logger = Logging.Create<VersionChecker>();

        // This fork's releases, not upstream's: accepting upstream's would install its build over this one.
        private const string GitHubOwner = ForkRelease.Owner;
        private const string GitHubRepository = ForkRelease.Repository;

        public static async Task<List<Release>?> GetNewerReleases()
        {
            var releases = await GetReleasesAsync();
            if (releases == null || releases.Count == 0)
                return null;

            var newerReleases = ForkRelease.Newer(releases.Where(x => !x.Prerelease && !x.Draft), x => x.TagName, ForkRelease.Current);
            return newerReleases.Count > 0 ? newerReleases : null;
        }

        private static async Task<IReadOnlyList<Release>?> GetReleasesAsync()
        {
            try
            {
                var gitHubClient = new GitHubClient(new ProductHeaderValue("AssetEditor"));
                var releases = await gitHubClient.Repository.Release.GetAll(GitHubOwner, GitHubRepository);
                return releases.Count > 0 ? releases : null;
            }
            catch (ApiException exception)
            {
                s_logger.Information($"Unable to retrieve latest release from GitHub: {exception.Message}");
                return null;
            }
        }

        /// <summary>Whether the user skipped this release, or a newer one, in the update window. A skipped version that
        /// can't be read skips nothing.</summary>
        public static bool IsSkipped(Release newestRelease, string? skippedVersion) =>
            Version.TryParse(skippedVersion, out var skipped) && ForkRelease.Parse(newestRelease.TagName) is { } version && version <= skipped;
    }
}
