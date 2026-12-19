using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;

namespace Island
{
    /// Notices a tap of the Windows key on its own (not Win+E, Win+D and so on), so the dock can
    /// appear the way the taskbar does. The key still does its usual job (the Start menu opens).
    internal static class WinKey
    {
        public static event Action Tapped;
        public static Func<bool> WinE;
        /// (virtual key, Win held) → true to take the key away from Windows. Runs inside the hook: decide fast, act later.
        public static Func<int, bool, bool> Key;
        static readonly System.Collections.Generic.HashSet<int> swallowed = new System.Collections.Generic.HashSet<int>();
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

        delegate IntPtr Proc(int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, Proc fn, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);

        static Proc proc; static IntPtr hook;
        static bool winDown, combo;

        public static void Start()
        {
            if (hook != IntPtr.Zero) return;
            proc = Hook;
            using var m = Process.GetCurrentProcess().MainModule;
            hook = SetWindowsHookEx(13, proc, GetModuleHandle(m.ModuleName), 0);   // WH_KEYBOARD_LL
        }

        public static void Stop() { if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }

        static IntPtr Hook(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                int vk = Marshal.ReadInt32(lParam);
                bool injected = (Marshal.ReadInt32(lParam, 8) & 0x10) != 0;   // keys we (or other apps) simulate
                bool mediaKey = vk >= 0xAD && vk <= 0xB3;   // volume/media keys from volume-wheel tools are fine to take
                if (injected && !mediaKey) return CallNextHookEx(hook, code, wParam, lParam);
                int msg = wParam.ToInt32();
                bool down = msg == 0x100 || msg == 0x104, up = msg == 0x101 || msg == 0x105;
                bool isWin = vk == 0x5B || vk == 0x5C;
                // Win+E opens the Files window instead of File Explorer
                if (down && winDown && vk == 0x45 && WinE != null && WinE())
                {
                    combo = true;
                    keybd_event(0xE8, 0, 0, UIntPtr.Zero); keybd_event(0xE8, 0, 2, UIntPtr.Zero);   // so letting go of Win doesn't open Start
                    return (IntPtr)1;
                }
                // Keys whose Windows popup would duplicate ours (volume/media keys, Win+A, Win+N): if Key takes
                // one, Windows never sees it, so its own flyout doesn't show next to the island.
                if (swallowed.Contains(vk) && up) { swallowed.Remove(vk); return (IntPtr)1; }
                if (down && Key != null && !isWin && Key(vk, winDown))
                {
                    swallowed.Add(vk);
                    if (winDown) { combo = true; keybd_event(0xE8, 0, 0, UIntPtr.Zero); keybd_event(0xE8, 0, 2, UIntPtr.Zero); }
                    return (IntPtr)1;
                }
                if (isWin && down) { if (!winDown) combo = false; winDown = true; }
                else if (down && winDown) combo = true;
                else if (isWin && up)
                {
                    winDown = false;
                    if (!combo) Application.Current?.Dispatcher.BeginInvoke(new Action(() => Tapped?.Invoke()));
                }
            }
            return CallNextHookEx(hook, code, wParam, lParam);
        }
    }
}
