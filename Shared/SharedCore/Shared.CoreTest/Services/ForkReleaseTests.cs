using Shared.Core.Services;

namespace Shared.CoreTest.Services
{
    // The update prompt read upstream's releases, so accepting it replaced this fork with upstream's build. It reads the fork's
    // now, by the DN version in each tag.
    public class ForkReleaseTests
    {
        [TestCase("v0.78-dn-v1", "1.0")]
        [TestCase("v0.78-dn-v1.1", "1.1")]
        [TestCase("v0.79-DN-v2.0.3", "2.0.3")]
        public void ATag_NamesItsDnVersion(string tag, string version) => Assert.That(ForkRelease.Parse(tag), Is.EqualTo(Version.Parse(version)));

        [TestCase("v0.78")]
        [TestCase("v0.78-dn-v")]
        [TestCase("v0.78-dn-v1-beta")]
        public void AnUpstreamOrOddTag_NamesNone(string tag) => Assert.That(ForkRelease.Parse(tag), Is.Null);

        [Test]
        public void Newer_IsTheDnReleasesAfterThisOne_NewestFirst()
        {
            var tags = new[] { "v0.78-dn-v1.1", "v0.80", "v0.79-dn-v1.3", "v0.78-dn-v1", "v0.79-dn-v1.2" };
            Assert.That(ForkRelease.Newer(tags, x => x, new Version(1, 1)), Is.EqualTo(new[] { "v0.79-dn-v1.3", "v0.79-dn-v1.2" }));
            Assert.That(ForkRelease.Newer(tags, x => x, new Version(1, 3)), Is.Empty);
            Assert.That(ForkRelease.Newer(new[] { "v0.78-dn-v1.8.1" }, x => x, new Version(1, 8)), Has.Count.EqualTo(1), "a hotfix is offered to the release it fixes");
            Assert.That(ForkRelease.Newer(new[] { "v0.78-dn-v1.9.1" }, x => x, new Version(1, 9)), Has.Count.EqualTo(1), "a hotfix is offered to the release it fixes");
            Assert.That(ForkRelease.Newer(new[] { "v0.78-dn-v2.0" }, x => x, new Version(1, 9, 1)), Has.Count.EqualTo(1), "2.0 is offered to the hotfix before it");
            Assert.That(ForkRelease.Newer(new[] { "v0.79-dn-v2.1" }, x => x, new Version(2, 0)), Has.Count.EqualTo(1), "2.1 is offered to 2.0, on a new upstream number");
            Assert.That(ForkRelease.Newer(new[] { "v0.79-dn-v2.2" }, x => x, new Version(2, 1)), Has.Count.EqualTo(1), "2.2 is offered to 2.1");
            Assert.That(ForkRelease.Newer(new[] { "v0.79-dn-v2.3" }, x => x, new Version(2, 2)), Has.Count.EqualTo(1), "2.3 is offered to 2.2");
            Assert.That(ForkRelease.Newer(new[] { "v0.79.1-dn-v2.4" }, x => x, new Version(2, 3)), Has.Count.EqualTo(1), "2.4 is offered to 2.3");
            Assert.That(ForkRelease.Newer(new[] { "v0.80-dn-v2.5" }, x => x, new Version(2, 4)), Has.Count.EqualTo(1), "2.5 is offered to 2.4");
            Assert.That(ForkRelease.Newer(new[] { "v0.81-dn-v2.6" }, x => x, new Version(2, 5)), Has.Count.EqualTo(1), "2.6 is offered to 2.5");
        }

        [Test]
        public void ThisBuild_IsNewerThanEveryPublishedRelease() =>
            Assert.That(ForkRelease.Current, Is.GreaterThan(ForkRelease.Parse("v0.78-dn-v1.1")));
    }
}
