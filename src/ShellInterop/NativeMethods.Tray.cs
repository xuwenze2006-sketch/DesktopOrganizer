// 通知区域图标、屏幕像素定位与键盘焦点。
namespace DesktopOrganizer
{
    internal static partial class NativeMethods
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NotifyIconData
        {
            public uint cbSize;
            public IntPtr hWnd;
            public uint uID;
            public uint uFlags;
            public uint uCallbackMessage;
            public IntPtr hIcon;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szTip;

            public uint dwState;
            public uint dwStateMask;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string szInfo;

            public uint uTimeoutOrVersion;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
            public string szInfoTitle;

            public uint dwInfoFlags;
            public Guid guidItem;
            public IntPtr hBalloonIcon;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NotifyIconIdentifier
        {
            public uint Size;
            public IntPtr Window;
            public uint Id;
            public Guid GuidItem;
        }

        [DllImport("shell32.dll", ExactSpelling = true)]
        private static extern int Shell_NotifyIconGetRect(ref NotifyIconIdentifier identifier, out NativeRect bounds);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool Shell_NotifyIcon(uint dwMessage, ref NotifyIconData lpData);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint RegisterWindowMessage(string lpString);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string? lpModuleName);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out NativePoint lpPoint);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        private const uint NimAdd = 0x00000000;
        private const uint NimModify = 0x00000001;
        private const uint NimDelete = 0x00000002;
        private const uint NimSetFocus = 0x00000003;
        private const uint NifMessage = 0x00000001;
        private const uint NifIcon = 0x00000002;
        private const uint NifTip = 0x00000004;
        private const int IdiApplication = 32512;

        internal static uint GetTaskbarCreatedMessage()
        {
            return RegisterWindowMessage("TaskbarCreated");
        }

        internal static bool AddTrayIcon(IntPtr windowHandle, uint iconId, uint callbackMessage, string toolTip)
        {
            NotifyIconData data = CreateNotifyIconData(windowHandle, iconId, callbackMessage, toolTip);
            return Shell_NotifyIcon(NimAdd, ref data);
        }

        internal static bool UpdateTrayIcon(IntPtr windowHandle, uint iconId, uint callbackMessage, string toolTip)
        {
            NotifyIconData data = CreateNotifyIconData(windowHandle, iconId, callbackMessage, toolTip);
            return Shell_NotifyIcon(NimModify, ref data);
        }

        internal static void RemoveTrayIcon(IntPtr windowHandle, uint iconId)
            => NotifyTrayIcon(NimDelete, windowHandle, iconId);

        internal static void RestoreTrayIconFocus(IntPtr windowHandle, uint iconId)
            => NotifyTrayIcon(NimSetFocus, windowHandle, iconId);

        private static void NotifyTrayIcon(uint message, IntPtr windowHandle, uint iconId)
        {
            var data = new NotifyIconData
            {
                cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
                hWnd = windowHandle,
                uID = iconId,
                szTip = string.Empty,
                szInfo = string.Empty,
                szInfoTitle = string.Empty
            };

            _ = Shell_NotifyIcon(message, ref data);
        }

        private static NotifyIconData CreateNotifyIconData(
            IntPtr windowHandle,
            uint iconId,
            uint callbackMessage,
            string toolTip)
        {
            return new NotifyIconData
            {
                cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
                hWnd = windowHandle,
                uID = iconId,
                uFlags = NifMessage | NifIcon | NifTip,
                uCallbackMessage = callbackMessage,
                hIcon = GetApplicationIconHandle(),
                szTip = Truncate(toolTip, 127),
                szInfo = string.Empty,
                szInfoTitle = string.Empty
            };
        }

        private static IntPtr GetApplicationIconHandle()
        {
            IntPtr moduleHandle = GetModuleHandle(null);
            IntPtr iconHandle = moduleHandle != IntPtr.Zero
                ? LoadIcon(moduleHandle, new IntPtr(IdiApplication))
                : IntPtr.Zero;

            return iconHandle != IntPtr.Zero
                ? iconHandle
                : LoadIcon(IntPtr.Zero, new IntPtr(IdiApplication));
        }

        internal static void ActivateTrayMenuHost(IntPtr host)
        {
            _ = ShowWindow(host, 4); // SW_SHOWNOACTIVATE; only the temporary menu host may take focus.
            _ = SetForegroundWindow(host);
        }

        internal static bool TryGetTrayMenuAnchor(IntPtr window, uint iconId, out Int32Rect anchor, out PlacementMode side)
        {
            var identifier = new NotifyIconIdentifier { Size = (uint)Marshal.SizeOf<NotifyIconIdentifier>(), Window = window, Id = iconId };
            side = PlacementMode.Top;
            if (Shell_NotifyIconGetRect(ref identifier, out var bounds) == 0 &&
                bounds.Right > bounds.Left && bounds.Bottom > bounds.Top)
            {
                anchor = new Int32Rect(bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
            }
            else if (GetCursorPos(out var cursor))
            {
                anchor = new Int32Rect(cursor.X, cursor.Y, 1, 1);
            }
            else
            {
                anchor = default;
                return false;
            }

            var center = new NativePoint { X = anchor.X + anchor.Width / 2, Y = anchor.Y + anchor.Height / 2 };
            var monitor = MonitorFromPoint(center, 2); // MONITOR_DEFAULTTONEAREST
            var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>(), DeviceName = string.Empty };
            if (GetMonitorInfo(monitor, ref info))
            {
                var work = info.Work;
                side = GetTrayMenuSide(anchor, new Int32Rect(work.Left, work.Top, work.Right - work.Left, work.Bottom - work.Top));
            }
            return true;
        }

        internal static PlacementMode GetTrayMenuSide(Int32Rect anchor, Int32Rect workArea)
        {
            int x = anchor.X + anchor.Width / 2;
            int y = anchor.Y + anchor.Height / 2;
            if (y < workArea.Y) return PlacementMode.Bottom;
            if (y >= workArea.Y + workArea.Height) return PlacementMode.Top;
            if (x < workArea.X) return PlacementMode.Right;
            if (x >= workArea.X + workArea.Width) return PlacementMode.Left;
            // Overflow panels and auto-hidden taskbars can place the icon inside the work area.
            return y < workArea.Y + workArea.Height / 2 ? PlacementMode.Bottom : PlacementMode.Top;
        }

        private static string Truncate(string value, int maxLength)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
            {
                return value ?? string.Empty;
            }

            return value[..maxLength];
        }

    }
}
