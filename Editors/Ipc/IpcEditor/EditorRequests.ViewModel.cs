using System.Reflection;

namespace Editors.Ipc
{
    // vm: any editor's view model by path (ViewModelPaths), so the editors with no 3D scene and no actions of their own (the
    // meta, audio, VFX, texture, twui, pack and text editors among them) can be read and driven over the pipe too.
    public partial class EditorRequests
    {
        public const int VmLimit = 400;

        static IpcResponse ViewModel(object editor, IpcRequest request)
        {
            try
            {
                switch (request.Name?.Trim().ToLowerInvariant())
                {
                    case null or "" or "tree":
                        var (members, truncated) = ViewModelPaths.Tree(editor, request.Path, request.Depth ?? 1, request.Limit ?? VmLimit, request.Contains);
                        return new IpcResponse { Ok = true, Data = members, Truncated = truncated ? true : null };
                    case "get":
                        return Data(string.IsNullOrWhiteSpace(request.Path)
                            ? new ViewModelPaths.Member("", "object", editor.GetType().Name)
                            : ViewModelPaths.Get(editor, request.Path));
                    case "set" when request.Values is { Count: > 0 } values:
                        return SetAll(editor, values);
                    case "set":
                        return Data(ViewModelPaths.Set(editor, request.Path ?? "", request.Value));
                    case "invoke":
                        return Data(ViewModelPaths.Invoke(editor, request.Path ?? "", request.Value));
                    default:
                        return IpcResponse.Failure($"vm has no \"{request.Name}\"; one of tree, get, set, invoke");
                }
            }
            // Anything thrown, the editor's own exceptions included, is the reply: one bad path must not take the pipe down.
            catch (Exception e)
            {
                return IpcResponse.Failure(Message(e));
            }
        }

        static string Message(Exception e) => (e as TargetInvocationException)?.InnerException?.Message ?? e.Message;

        static IpcResponse SetAll(object editor, Dictionary<string, string?> values)
        {
            var set = new List<ViewModelPaths.Member>();
            foreach (var (path, value) in values)
            {
                try
                {
                    set.Add(ViewModelPaths.Set(editor, path, value));
                }
                catch (Exception e)
                {
                    return IpcResponse.Failure($"{path}: {Message(e)}; {set.Count} of {values.Count} were set before it");
                }
            }
            return Data(set);
        }
    }
}
