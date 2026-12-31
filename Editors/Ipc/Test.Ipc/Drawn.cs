using System.Windows.Media.Imaging;
using Editors.Ipc;
using GameWorld.Core.WpfWindow;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Test.TestingUtility.Shared;

namespace Test.Ipc
{
    // A render request answered as the running app answers one, and the pictures it gives.
    static class Drawn
    {
        // A frame as the view draws one, with the continuations a dispatcher would run between frames.
        public static IpcResponse Send(IIpcRequestHandler handler, IWpfGame view, IpcRequest request)
        {
            var before = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            try
            {
                var reply = handler.HandleAsync(request, CancellationToken.None);
                var game = (WpfGameMock)view;
                using var target = new RenderTarget2D(game.GraphicsDevice, 80, 60, false, SurfaceFormat.Color, DepthFormat.Depth24);
                for (var clock = System.Diagnostics.Stopwatch.StartNew(); !reply.IsCompleted && clock.Elapsed < TimeSpan.FromSeconds(30);)
                {
                    foreach (var component in game.Components.OfType<IUpdateable>().OrderBy(x => x.UpdateOrder).ToList())
                        component.Update(new GameTime());
                    game.GraphicsDevice.SetRenderTarget(target);
                    foreach (var component in game.Components.OfType<IDrawable>().OrderBy(x => x.DrawOrder).ToList())
                        component.Draw(new GameTime());
                    game.GraphicsDevice.SetRenderTarget(null);
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
                }
                Assert.That(reply.IsCompleted, Is.True, "no reply in 30 s");
                return reply.Result;
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(before);
            }
        }

        public static (int Width, byte[] Bgra) Pixels(string file)
        {
            var frame = BitmapDecoder.Create(new MemoryStream(File.ReadAllBytes(file)), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
            var pixels = new byte[frame.PixelWidth * frame.PixelHeight * 4];
            frame.CopyPixels(pixels, frame.PixelWidth * 4, 0);
            return (frame.PixelWidth, pixels);
        }

        // Two frames of one still scene differ by a few edge pixels.
        public static int Changed((int Width, byte[] Bgra) a, (int Width, byte[] Bgra) b) =>
            Enumerable.Range(0, a.Bgra.Length / 4).Count(p => Enumerable.Range(p * 4, 4).Any(c => Math.Abs(a.Bgra[c] - b.Bgra[c]) > 40));
    }
}
