using System.Text;
using System.Text.RegularExpressions;

namespace Editors.Ipc
{
    // log: this run's log file, and the warnings and errors in it since the place an earlier reply ended.
    public static partial class IpcLog
    {
        public const int DefaultLimit = 20;

        public record Lines(string File, long Next, List<string> Entries);

        [GeneratedRegex(@"^\[\d\d:\d\d:\d\d (?<level>\w+)\]", RegexOptions.Multiline)]
        private static partial Regex Start();

        public static IpcResponse Read(string file, long since, int limit)
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            stream.Position = Math.Clamp(since, 0, stream.Length);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var text = reader.ReadToEnd();

            // An entry runs to the next one's start, so a stack trace stays with its error.
            var starts = Start().Matches(text);
            var entries = starts
                .Select((x, i) => (Level: x.Groups["level"].Value, Text: text[x.Index..(i + 1 < starts.Count ? starts[i + 1].Index : text.Length)].TrimEnd()))
                .Where(x => x.Level is "Warning" or "Error" or "Fatal")
                .Select(x => x.Text)
                .ToList();
            return new IpcResponse { Ok = true, Truncated = entries.Count > limit ? true : null, Data = new Lines(file, stream.Position, entries.TakeLast(limit).ToList()) };
        }
    }
}
