using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Shared.Ui.Common;

namespace Shared.UiTest.Common
{
    internal class BackgroundModeTests
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point point);
        [DllImport("user32.dll")] static extern IntPtr GetWindowDC(IntPtr window);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr item);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc, int x, int y);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

        static IntPtr Handle(Window window) => new WindowInteropHelper(window).Handle;

        static void Pump(int milliseconds)
        {
            var end = DateTime.Now.AddMilliseconds(milliseconds);
            while (DateTime.Now < end)
            {
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
                Dispatcher.PushFrame(frame);
                Thread.Sleep(20);
            }
        }

        // What a screenshot tool gets: the window's own drawing, as PrintWindow with PW_RENDERFULLCONTENT returns it. GDI is BGR.
        static uint Drawn(Window window, int x, int y)
        {
            var windowDc = GetWindowDC(Handle(window));
            var memory = CreateCompatibleDC(windowDc);
            var bitmap = CreateCompatibleBitmap(windowDc, (int)window.ActualWidth, (int)window.ActualHeight);
            SelectObject(memory, bitmap);
            PrintWindow(Handle(window), memory, 2);
            var pixel = GetPixel(memory, x, y);
            DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(Handle(window), windowDc);
            return pixel;
        }

        static bool Cloaked(Window window) => DwmGetWindowAttribute(Handle(window), 14, out var cloaked, sizeof(int)) == 0 && cloaked != 0;

        static Window Red() => new() { Left = 200, Top = 200, Width = 300, Height = 200, Background = Brushes.Red, WindowStartupLocation = WindowStartupLocation.Manual };

        [Test]
        [Apartment(ApartmentState.STA)]
        public void AWindowAndItsDialog_AreHiddenAndInactive_YetStillDrawForAScreenshot_AndOnlyWhileStarted()
        {
            var main = Red();
            var dialog = new Window { Width = 120, Height = 80, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            using (BackgroundMode.Start())
            {
                main.Show();
                dialog.Owner = main;
                dialog.Show();
                main.Activate();
                dialog.Activate();
                Pump(500);

                foreach (var window in new[] { main, dialog })
                {
                    Assert.That(Cloaked(window), Is.True);
                    Assert.That(window.IsActive, Is.False);
                    Assert.That(GetForegroundWindow(), Is.Not.EqualTo(Handle(window)));
                    Assert.That(GetActiveWindow(), Is.Not.EqualTo(Handle(window)));
                }
                Assert.That(WindowFromPoint(new System.Drawing.Point(350, 300)), Is.Not.EqualTo(Handle(main)), "a hidden window must not catch the user's clicks");

                Assert.That(Drawn(main, 150, 120), Is.EqualTo(0x0000FFu));
                main.Background = Brushes.Blue;
                Pump(500);
                Assert.That(Drawn(main, 150, 120), Is.EqualTo(0xFF0000u), "a hidden window keeps drawing");
            }

            Assert.That(BackgroundMode.Enabled, Is.False);
            var after = Red();
            after.ShowActivated = false;
            after.Show();
            Assert.That(Cloaked(after), Is.False);
            foreach (var window in new[] { dialog, main, after })
                window.Close();
        }
    }
}
