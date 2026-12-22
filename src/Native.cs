using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Poe2Overlay
{
    static class Native
    {
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hWnd, StringBuilder s, int n);
        [DllImport("user32.dll")] public static extern bool ReleaseCapture();
        [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr w, string l);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);

        public const int WM_HOTKEY = 0x0312;
        public const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_NOREPEAT = 0x4000;
        const uint KEYUP = 2;
        const byte VK_CONTROL = 0x11, VK_MENU = 0x12, VK_C = 0x43;

        public static string ForegroundTitle()
        {
            var sb = new StringBuilder(256);
            GetWindowText(GetForegroundWindow(), sb, sb.Capacity);
            return sb.ToString();
        }

        static bool IsDown(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

        /// <summary>
        /// Sends Ctrl+C (or Ctrl+Alt+C = advanced copy with prefix/suffix, tier and roll ranges) to the
        /// foreground window; the game copies the hovered item as text.
        /// </summary>
        public static void SendCopy(bool advanced)
        {
            bool ctrlHeld = IsDown(VK_CONTROL);
            bool altHeld = IsDown(VK_MENU);
            if (!ctrlHeld) keybd_event(VK_CONTROL, 0, 0, UIntPtr.Zero);
            if (advanced && !altHeld) keybd_event(VK_MENU, 0, 0, UIntPtr.Zero);
            keybd_event(VK_C, 0, 0, UIntPtr.Zero);
            keybd_event(VK_C, 0, KEYUP, UIntPtr.Zero);
            if (advanced && !altHeld) keybd_event(VK_MENU, 0, KEYUP, UIntPtr.Zero);
            if (!ctrlHeld) keybd_event(VK_CONTROL, 0, KEYUP, UIntPtr.Zero);
        }

        public static bool ParseHotkey(string s, out uint mods, out uint vk)
        {
            mods = MOD_NOREPEAT; vk = 0;
            if (string.IsNullOrWhiteSpace(s)) return false;
            foreach (var raw in s.Split('+'))
            {
                var p = raw.Trim();
                switch (p.ToLowerInvariant())
                {
                    case "ctrl": case "control": mods |= MOD_CONTROL; break;
                    case "alt": mods |= MOD_ALT; break;
                    case "shift": mods |= MOD_SHIFT; break;
                    default:
                        Keys k;
                        if (p.Length == 1 && char.IsDigit(p[0])) p = "D" + p;
                        if (!Enum.TryParse(p, true, out k)) return false;
                        vk = (uint)k;
                        break;
                }
            }
            return vk != 0;
        }
    }

    /// <summary>Invisible window that receives WM_HOTKEY.</summary>
    class HotkeyWindow : NativeWindow, IDisposable
    {
        public event Action<int> Pressed;
        public HotkeyWindow() { CreateHandle(new CreateParams()); }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY && Pressed != null) Pressed(m.WParam.ToInt32());
            base.WndProc(ref m);
        }
        public void Dispose() { DestroyHandle(); }
    }

    static class ClipboardCapture
    {
        static string TryGetText()
        {
            for (int i = 0; i < 5; i++)
            {
                try { return Clipboard.ContainsText() ? Clipboard.GetText() : null; }
                catch { Thread.Sleep(30); }
            }
            return null;
        }

        static void TrySetText(string t)
        {
            for (int i = 0; i < 5; i++)
            {
                try
                {
                    if (string.IsNullOrEmpty(t)) Clipboard.Clear(); else Clipboard.SetText(t);
                    return;
                }
                catch { Thread.Sleep(30); }
            }
        }

        /// <summary>
        /// Presses Ctrl+C, waits until the clipboard changes and returns its text.
        /// If nothing changes (e.g. no item under the cursor), returns what is already in the clipboard.
        /// </summary>
        public static string CaptureItem(bool restore, bool advanced)
        {
            var before = TryGetText();
            var seq = Native.GetClipboardSequenceNumber();
            Thread.Sleep(40); // let the user's hotkey keys settle
            Native.SendCopy(advanced);
            var until = DateTime.UtcNow.AddMilliseconds(700);
            while (DateTime.UtcNow < until)
            {
                Thread.Sleep(25);
                if (Native.GetClipboardSequenceNumber() != seq)
                {
                    Thread.Sleep(20);
                    var text = TryGetText();
                    if (restore && before != null && text != before) TrySetText(before);
                    return text;
                }
            }
            return before;
        }

        public static void SetText(string t) { TrySetText(t); }
        public static string GetText() { return TryGetText(); }
    }
}
