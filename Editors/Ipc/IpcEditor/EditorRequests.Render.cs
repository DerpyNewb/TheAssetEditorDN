using Editors.KitbasherEditor;
using Editors.KitbasherEditor.Core;
using Editors.KitbasherEditor.Core.RootScene;
using Editors.Shared.Core.Common.BaseControl;
using GameWorld.Core.Animation;
using GameWorld.Core.Components;
using GameWorld.Core.Components.Rendering;
using GameWorld.Core.SceneNodes;
using Microsoft.Xna.Framework;
using Shared.Core.Editors;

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
            var playback = PlaybackOf(editor);
            if (views.Any(x => x.Frame != null) && playback == null)
                return IpcResponse.Failure($"{editor.DisplayName} plays no animation, so a view of it has no frame");
            var last = playback?.Player.FrameCount() - 1;
            if (views.FirstOrDefault(x => x.Frame < 0 || x.Frame > last) is { } outside)
                return IpcResponse.Failure($"frame {outside.Frame} is outside the clip, 0 to {last}");

            var lods = new List<Rmv2LodNode>();
            Get<SceneManager>(editor).RootNode.ForeachNodeRecursive(x =>
            {
                if (x is Rmv2LodNode lod)
                    lods.Add(lod);
            });
            if (views.FirstOrDefault(x => x.Lod != null && lods.All(lod => lod.LodValue != x.Lod)) is { } missing)
                return IpcResponse.Failure($"No LOD {missing.Lod} in {editor.DisplayName}; it shows {(lods.Count == 0 ? "no model with LODs" : $"LOD {string.Join(", ", lods.Select(x => x.LodValue).Distinct().Order())}")}");

            if (_editorManager.GetCurrentEditor() != editor)
                _editorManager.SetEditorAsCurrent(editor);

            var camera = Get<ArcBallCamera>(editor);
            var engine = Get<RenderEngineComponent>(editor);
            var folder = Path.Combine(Path.GetTempPath(), "AssetEditor", "render");
            var before = camera.CaptureNavigationState();
            var setsFrames = playback != null && views.Any(x => x.Frame != null);
            var (frameBefore, wasPlaying) = (playback?.Player.CurrentFrame ?? 0, playback?.Player.IsPlaying == true);
            var shownBefore = lods.Where(x => x.IsVisible).ToHashSet();
            var rendered = new List<RenderedView>();
            try
            {
                foreach (var view in views)
                {
                    camera.TryApplyNavigationState(before);
                    Turn(camera, view.Yaw, view.Pitch, view.Zoom, view.LookAt);
                    if (setsFrames)
                        playback!.PauseOn(view.Frame ?? frameBefore);
                    Show(view.Lod);
                    var saving = engine.SaveNextFrame(new SaveRenderImageSettings("view", false, request.Guides == true, 1, folder, request.Size));
                    if (await Task.WhenAny(saving, Task.Delay(FrameTimeout)) != saving)
                        return IpcResponse.Failure($"The 3D view drew no frame in {FrameTimeout.TotalSeconds} s");
                    if (await saving is not { } file)
                        return IpcResponse.Failure("The frame could not be saved; the log says why");
                    rendered.Add(new RenderedView(file, MathHelper.ToDegrees(camera.Yaw), MathHelper.ToDegrees(camera.Pitch), camera.Zoom,
                        [camera.LookAt.X, camera.LookAt.Y, camera.LookAt.Z], playback?.Player.CurrentFrame));
                }
            }
            finally
            {
                camera.TryApplyNavigationState(before);
                Show(null);
                if (setsFrames)
                {
                    playback!.PauseOn(frameBefore);
                    if (wasPlaying)
                        playback.PlayOn();
                }
            }
            return Data(rendered);

            // A model with fewer LODs than the others shows its last one, as in the game. None asked for: as the scene was.
            void Show(int? wanted)
            {
                foreach (var model in lods.GroupBy(x => x.Parent))
                {
                    var last = model.Max(x => x.LodValue);
                    foreach (var lod in model)
                        lod.IsVisible = wanted == null ? shownBefore.Contains(lod) : lod.LodValue == Math.Min(wanted.Value, last);
                }
            }
        }

        /// <summary>The clip a tab plays, driven as its own frame and play buttons drive it, so everything playing with it follows.</summary>
        record Playback(AnimationPlayer Player, Action<int> PauseOn, Action PlayOn);

        Playback? PlaybackOf(IEditor editor)
        {
            var playback = editor switch
            {
                KitbasherViewModel => OfKitbash(Get<KitbasherRootScene>(editor).Player),
                EditorHostBase { Player: { SelectedMainAnimation.Asset.Player: { } main } all } =>
                    new Playback(main, x => all.SetAnimationTime(x * main.AnimationClip.MicrosecondsPerFrame / 1e6), all.ToggleAnimationPausePlay),
                _ => null,
            };
            return playback?.Player is { IsEnabled: true } player && player.FrameCount() > 0 ? playback : null;

            static Playback OfKitbash(AnimationPlayer player) => new(player, x =>
            {
                player.Pause();
                player.CurrentFrame = x;
            }, player.Play);
        }

        /// <param name="Frame">The frame of the clip in the picture; null where nothing plays.</param>
        public record RenderedView(string File, float Yaw, float Pitch, float Zoom, float[] LookAt, int? Frame);
    }
}
