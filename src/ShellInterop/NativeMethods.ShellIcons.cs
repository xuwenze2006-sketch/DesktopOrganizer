// Explorer 桌面图标与 Shell 图标
// 本文件由 v1.12 Win32 互操作模块拆分；P/Invoke 与行为保持自 v1.11.6 不变。
namespace DesktopOrganizer
{
    internal static partial class NativeMethods
    {
        private static IntPtr FindDesktopListView()
        {
            // 桌面输入判断和图标恢复可能在不同线程上使用同一句柄。
            IntPtr cached = Volatile.Read(ref _cachedDesktopListView);
            if (cached != IntPtr.Zero && IsWindow(cached))
            {
                return cached;
            }

            IntPtr result = IntPtr.Zero;

            IntPtr progman = FindWindow("Progman", null);
            if (progman != IntPtr.Zero)
            {
                IntPtr defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (defView != IntPtr.Zero)
                {
                    result = FindDesktopListViewUnder(defView);
                }
            }

            if (result != IntPtr.Zero)
            {
                Volatile.Write(ref _cachedDesktopListView, result);
                return result;
            }

            EnumWindows((topWindow, _) =>
            {
                IntPtr defView = FindWindowEx(topWindow, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (defView == IntPtr.Zero)
                {
                    return true;
                }

                IntPtr listView = FindDesktopListViewUnder(defView);
                if (listView == IntPtr.Zero)
                {
                    return true;
                }

                result = listView;
                return false;
            }, IntPtr.Zero);

            Volatile.Write(ref _cachedDesktopListView, result);
            return result;
        }


        private static IntPtr FindDesktopListViewUnder(IntPtr defView)
        {
            IntPtr listView = FindWindowEx(defView, IntPtr.Zero, "SysListView32", "FolderView");
            return listView != IntPtr.Zero
                ? listView
                : FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
        }

        /// <summary>通过 Shell 隐藏原生图标；仅本次成功隐藏时返回 true。</summary>
        public static bool HideNativeDesktopIcons(Func<bool> beforeHide)
        {
            return TrySetShellDesktopIconsVisible(visible: false, out bool changed, beforeHide) && changed;
        }

        public static bool TryRestoreNativeDesktopIcons()
        {
            if (!TrySetShellDesktopIconsVisible(visible: true, out _))
                return false;

            // 旧版曾直接隐藏列表窗口。只检查列表自己的可见标志，避免把隐藏的父窗口当成旧版遗留。
            IntPtr listView = FindDesktopListView();
            const long visibleStyle = 0x10000000L; // WS_VISIBLE
            bool ListHasVisibleStyle() => (GetWindowLongPtr(listView, GWL_STYLE).ToInt64() & visibleStyle) != 0;
            if (listView == IntPtr.Zero || ListHasVisibleStyle())
                return true;

            // 向 Explorer 投递显示请求，仅在可见标志已生效后才允许清除恢复标记。
            return ShowWindowAsync(listView, SW_SHOW) &&
                SpinWait.SpinUntil(ListHasVisibleStyle, TimeSpan.FromMilliseconds(200));
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

        /// <summary>返回调用方负责 DestroyIcon 的大尺寸 Shell 图标句柄。</summary>
        public static IntPtr GetLargeShellIconHandle(string path, bool useFileAttributes = false)
        {
            const uint fileAttributeNormal = 0x00000080;
            const uint shgfiUseFileAttributes = 0x000000010;
            uint flags = SHGFI_ICON | SHGFI_LARGEICON;
            uint attributes = 0;
            if (useFileAttributes)
            {
                flags |= shgfiUseFileAttributes;
                attributes = fileAttributeNormal;
            }

            IntPtr result = SHGetFileInfo(
                path,
                attributes,
                out SHFILEINFO info,
                (uint)Marshal.SizeOf<SHFILEINFO>(),
                flags);

            return result == IntPtr.Zero ? IntPtr.Zero : info.hIcon;
        }

    }
}
