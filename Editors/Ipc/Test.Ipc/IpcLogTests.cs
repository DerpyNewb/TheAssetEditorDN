using Editors.Ipc;
using Shared.CoreLog;

namespace Test.Ipc
{
    public class IpcLogTests
    {
        string _file = null!;

        [SetUp] public void Start() => _file = Path.GetTempFileName();
        [TearDown] public void End() => File.Delete(_file);

        static IpcLog.Lines Lines(IpcResponse reply) => (IpcLog.Lines)reply.Data!;

        // The app keeps the file open for writing while the pipe reads it.
        [Test]
        public void Read_GivesTheWarningsAndErrors_WrittenSinceTheLastTime()
        {
            using var writer = new StreamWriter(new FileStream(_file, FileMode.Create, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
            writer.WriteLine("[21:00:00 Information] [1] [] A::B : started ");
            writer.WriteLine("[21:00:01 Warning] [1] [] A::B : odd ");
            writer.WriteLine("[21:00:02 Error] [1] [] A::B : broke System.Exception: why");
            writer.WriteLine("   at A.B()");
            writer.WriteLine("[21:00:03 Information] [1] [] A::B : an Error in name only ");

            var first = Lines(IpcLog.Read(_file, 0, 20));
            Assert.That(first.Entries, Has.Count.EqualTo(2));
            Assert.That(first.Entries[0], Is.EqualTo("[21:00:01 Warning] [1] [] A::B : odd"));
            Assert.That(first.Entries[1], Does.EndWith("at A.B()"), "the stack trace belongs to its line");

            Assert.That(Lines(IpcLog.Read(_file, first.Next, 20)).Entries, Is.Empty);
            writer.WriteLine("[21:00:04 Fatal] [1] [] A::B : gone ");
            Assert.That(Lines(IpcLog.Read(_file, first.Next, 20)).Entries, Is.EqualTo(new[] { "[21:00:04 Fatal] [1] [] A::B : gone" }));

            var last = IpcLog.Read(_file, 0, 1);
            Assert.That((Lines(last).Entries.Single(), last.Truncated), Is.EqualTo(("[21:00:04 Fatal] [1] [] A::B : gone", (bool?)true)));
        }

        // Copies started in the same second all asked for the first free name, and only one of them got a log.
        [Test]
        public void ClaimFileName_NeverGivesTwoRunsTheSameFile()
        {
            var folder = Directory.CreateTempSubdirectory("ipc_logs_").FullName;
            try
            {
                var names = new string[64];
                Parallel.For(0, names.Length, i => names[i] = Logging.ClaimFileName(Path.Combine(folder, "logs", "2026_1_1.log")));
                Assert.That(names.Distinct().Count(), Is.EqualTo(names.Length));
                Assert.That(names, Does.Contain(Path.Combine(folder, "logs", "2026_1_1.log")).And.Contain(Path.Combine(folder, "logs", "2026_1_1(63).log")));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
