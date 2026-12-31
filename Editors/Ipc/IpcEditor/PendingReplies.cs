namespace Editors.Ipc
{
    // The work behind each pending reply, kept so that the result action can give the reply it came to.
    public class PendingReplies
    {
        readonly List<(string Action, Task<IpcResponse> Work)> _replies = [];

        public int Add(string action, Task<IpcResponse> work)
        {
            lock (_replies)
            {
                _replies.Add((action, work));
                return _replies.Count;
            }
        }

        public (int Id, string Action, Task<IpcResponse> Work)? Find(int? id)
        {
            lock (_replies)
            {
                var number = id ?? _replies.Count;
                return number >= 1 && number <= _replies.Count ? (number, _replies[number - 1].Action, _replies[number - 1].Work) : null;
            }
        }
    }
}
