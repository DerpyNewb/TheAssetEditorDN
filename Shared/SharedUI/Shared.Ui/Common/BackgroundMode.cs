using System;
using System.Linq;
using System.Runtime.InteropServices;

namespace Shared.Ui.Common
{
    /// <summary>Started with --background, every window the UI thread makes (main window, dialogs, message boxes, menus) is cloaked,
    /// as Windows hides a window on another virtual desktop, and is never activated, so a tool can drive AssetEditor over its pipe
    /// and UI Automation without it showing, taking the focus or catching a click. A cloaked window still draws, so PrintWindow
    /// pictures it; a window moved off screen instead draws nothing.</summary>
    public static class BackgroundMode
    {
        public const string Argument = "--background";
        public const string InstanceArgument = "--instance=";

        public static bool Enabled { get; private set; }

        /// <summary>What --instance= named this copy, so that several hidden ones each serve a pipe of their own.</summary>
        public static string? Instance { get; private set; }

        delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

        // Windows keeps only the function pointers, so the delegates must outlive the hooks.
        static readonly HookProc Cbt = OnCbt;
        static readonly HookProc Sent = OnSent;

        /// <summary>Hides the windows the calling thread makes until disposed.</summary>
        public static IDisposable Start(params string[] arguments)
        {
            var thread = GetCurrentThreadId();
            var hooks = new[] { SetWindowsHookEx(WH_CBT, Cbt, IntPtr.Zero, thread), SetWindowsHookEx(WH_CALLWNDPROCRET, Sent, IntPtr.Zero, thread) };
            if (hooks.Contains(IntPtr.Zero))
                throw new InvalidOperationException($"SetWindowsHookEx failed: {Marshal.GetLastWin32Error()}");
            Enabled = true;
            var instance = arguments.FirstOrDefault(x => x.StartsWith(InstanceArgument, StringComparison.Ordinal))?[InstanceArgument.Length..];
            Instance = string.IsNullOrWhiteSpace(instance) ? null : instance;
            return new Unhook(hooks);
        }

        sealed class Unhook(IntPtr[] hooks) : IDisposable
        {
            public void Dispose()
            {
                foreach (var hook in hooks)
                    UnhookWindowsHookEx(hook);
                (Enabled, Instance) = (false, null);
            }
        }

        static IntPtr OnCbt(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code == HCBT_ACTIVATE)
                return 1;
            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        // WM_CREATE has been handled and the window is not shown yet.
        static IntPtr OnSent(int code, IntPtr wParam, IntPtr lParam)
        {
            var sent = Marshal.PtrToStructure<CWPRETSTRUCT>(lParam);
            if (code >= 0 && sent.message == WM_CREATE && (GetWindowLong(sent.hwnd, GWL_STYLE) & WS_CHILD) == 0)
            {
                var cloak = 1;
                DwmSetWindowAttribute(sent.hwnd, DWMWA_CLOAK, ref cloak, sizeof(int));
            }
            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        const int WH_CBT = 5, WH_CALLWNDPROCRET = 12, HCBT_ACTIVATE = 5, GWL_STYLE = -16, DWMWA_CLOAK = 13;
        const uint WS_CHILD = 0x40000000, WM_CREATE = 0x1;

        [StructLayout(LayoutKind.Sequential)]
        struct CWPRETSTRUCT
        {
            public IntPtr lResult, lParam, wParam;
            public uint message;
            public IntPtr hwnd;
        }

        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern uint GetWindowLong(IntPtr window, int index);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    }
}
