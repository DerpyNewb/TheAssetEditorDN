using GameWorld.Core.Components.Rendering;
using Microsoft.Xna.Framework;

namespace Editors.Ipc
{
    public partial class EditorRequests
    {
        internal TimeSpan FrameTimeout { get; set; } = TimeSpan.FromSeconds(10);

        public async Task<IpcResponse> RenderAsync(IpcRequest request)
        {
            if (FindEditor(request, out var editor) is { } error)
                return error;
            if (Has3DView(editor) == false)
                return NoScene(editor);
            if (request.Size is < 64 or > 4096)
                return IpcResponse.Failure("size must be 64 to 4096");
            var views = request.Views is { Count: > 0 } asked ? asked : [new IpcView()];
            if (views.Any(x => x.LookAt is { Length: not 3 }))
                return IpcResponse.Failure(LookAtIsNoPoint);

            if (_editorManager.GetCurrentEditor() != editor)
                _editorManager.SetEditorAsCurrent(editor);

            var camera = Get<ArcBallCamera>(editor);
            var engine = Get<RenderEngineComponent>(editor);
            var folder = Path.Combine(Path.GetTempPath(), "AssetEditor", "render");
            var before = camera.CaptureNavigationState();
            var rendered = new List<RenderedView>();
            try
            {
                foreach (var view in views)
                {
                    camera.TryApplyNavigationState(before);
                    Turn(camera, view.Yaw, view.Pitch, view.Zoom, view.LookAt);
                    var saving = engine.SaveNextFrame(new SaveRenderImageSettings("view", false, request.Guides == true, 1, folder, request.Size));
                    if (await Task.WhenAny(saving, Task.Delay(FrameTimeout)) != saving)
                        return IpcResponse.Failure($"The 3D view drew no frame in {FrameTimeout.TotalSeconds} s");
                    if (await saving is not { } file)
                        return IpcResponse.Failure("The frame could not be saved; the log says why");
                    rendered.Add(new RenderedView(file, MathHelper.ToDegrees(camera.Yaw), MathHelper.ToDegrees(camera.Pitch), camera.Zoom,
                        [camera.LookAt.X, camera.LookAt.Y, camera.LookAt.Z]));
                }
            }
            finally
            {
                camera.TryApplyNavigationState(before);
            }
            return Data(rendered);
        }

        public record RenderedView(string File, float Yaw, float Pitch, float Zoom, float[] LookAt);
    }
}
