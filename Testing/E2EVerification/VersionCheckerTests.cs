using AssetEditor.Services;
using Octokit;

namespace E2EVerification
{
    internal class VersionCheckerTests
    {
        static Release CreateRelease(string tagName) =>
            new("", "", "", "", 0, "", tagName, "master", tagName, "", false, false, DateTimeOffset.Now, null, null, "", "", []);

        [TestCase("v0.81-dn-v2.6", null, false)]
        [TestCase("v0.81-dn-v2.6", "2.6", true)]
        [TestCase("v0.81-dn-v2.6", "2.7", true)]
        [TestCase("v0.82-dn-v2.7", "2.6", false)]
        [TestCase("v0.81-dn-v2.6.1", "2.6", false)]
        [TestCase("v0.81-dn-v2.6", "not a version", false)]
        [TestCase("v0.81-dn-v2.6", "0.81", false)]
        [TestCase("v0.81", "0.81", false)]
        public void SkippedVersion_HidesThatReleaseUntilANewerOne(string newestTag, string? skipped, bool isSkipped)
        {
            Assert.That(VersionChecker.IsSkipped(CreateRelease(newestTag), skipped), Is.EqualTo(isSkipped));
        }
    }
}
