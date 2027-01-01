using Editors.Ipc;
using Microsoft.Extensions.DependencyInjection;

namespace Test.Ipc
{
    // A request answered "pending" goes on, with the services of its scope.
    public class PendingScopeTests
    {
        sealed class Scoped : IDisposable
        {
            public TaskCompletionSource Disposed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public void Dispose() => Disposed.SetResult();
        }

        sealed class Handler(IServiceProvider services, PendingReplies replies, TaskCompletionSource go) : IIpcRequestHandler
        {
            public Task<IpcResponse> HandleAsync(IpcRequest request, CancellationToken cancellationToken)
            {
                if (request.Action == "now")
                    return Task.FromResult(new IpcResponse { Ok = true, Data = services.GetRequiredService<Scoped>() });
                async Task<IpcResponse> Work()
                {
                    await go.Task;
                    return new IpcResponse { Ok = true, Data = services.GetRequiredService<Scoped>() };
                }
                return Task.FromResult(new IpcResponse { Ok = true, Pending = true, PendingId = replies.Add("later", Work()) });
            }
        }

        [Test]
        public async Task TheScopeEnds_WithTheWork_NotWithThePendingReply()
        {
            var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var services = new ServiceCollection().AddSingleton(go).AddSingleton<PendingReplies>().AddScoped<Scoped>().AddTransient<IIpcRequestHandler, Handler>().BuildServiceProvider();
            using var server = new AssetEditorIpcServer(services.GetRequiredService<IServiceScopeFactory>());

            var pending = await server.HandleAsync(new IpcRequest { Action = "later" }, CancellationToken.None);
            go.SetResult();
            var reply = await services.GetRequiredService<PendingReplies>().Find(pending.PendingId)!.Value.Work;

            await ((Scoped)reply.Data!).Disposed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var now = await server.HandleAsync(new IpcRequest { Action = "now" }, CancellationToken.None);
            Assert.That(((Scoped)now.Data!).Disposed.Task.IsCompleted, Is.True, "with no work left it ends at once");
        }
    }
}
