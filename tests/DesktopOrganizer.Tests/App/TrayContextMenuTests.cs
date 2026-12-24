using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class TrayContextMenuTests
{
    [TestMethod]
    [DataRow(-1600, -944, PlacementMode.Bottom)]
    [DataRow(-1600, -216, PlacementMode.Top)]
    [DataRow(-1944, -600, PlacementMode.Right)]
    [DataRow(-636, -600, PlacementMode.Left)]
    [DataRow(-1600, -800, PlacementMode.Bottom)]
    [DataRow(-1600, -300, PlacementMode.Top)]
    public void TrayIconOnSecondaryMonitor_OpensTowardItsWorkArea(int x, int y, PlacementMode expectedSide)
    {
        var workArea = new Int32Rect(-1920, -900, 1280, 680);
        var icon = new Int32Rect(x, y, 24, 24);

        Assert.AreEqual(expectedSide, NativeMethods.GetTrayMenuSide(icon, workArea));
    }

    [STATestMethod]
    public void NewTrayMenus_ReadCurrentStateAndShareDesktopMenuStyle()
    {
        using var presenter = new TrayContextMenu(UnexpectedAction, UnexpectedAction, UnexpectedAction,
            UnexpectedAction, UnexpectedAction);
        var reference = DesktopContextMenuAppearance.CreateMenu();
        var theme = reference.Resources.MergedDictionaries.Single(resource =>
            resource.Source?.OriginalString.Contains("PresentationFramework.Fluent;", StringComparison.Ordinal) == true);
        AssertMenu(presenter.CreateMenu(true, false, true), "隐藏控制栏", "暂停整理", true);
        AssertMenu(presenter.CreateMenu(false, true, false), "显示控制栏", "继续整理", false);

        void AssertMenu(ContextMenu menu, string panel, string pause, bool autoStart)
        {
            Assert.IsTrue(menu.Resources.MergedDictionaries.Contains(theme));
            Assert.AreSame(reference.Style, menu.Style);
            CollectionAssert.AreEqual(new[] { panel, pause, "刷新桌面", "|", "开机自动启动", "|", "退出 DesktopOrganizer" },
                menu.Items.Cast<object>().Select(item => item is Separator ? "|" : (string)((MenuItem)item).Header).ToArray());
            var commands = menu.Items.OfType<MenuItem>().ToArray();
            var checkbox = commands.Single(item => item.IsCheckable);
            Assert.AreEqual("开机自动启动", checkbox.Header);
            Assert.AreEqual(autoStart, checkbox.IsChecked);
            foreach (var command in commands.Where(item => !item.IsCheckable))
                Assert.IsInstanceOfType<TextBlock>(command.Icon, command.Header.ToString());
        }
    }

    [STATestMethod]
    public void TrayDoubleClick_TogglesPanelOnceAndIsIgnoredAfterDisposal()
    {
        const int leftButtonDoubleClick = 0x0203;
        int panelToggles = 0;
        using var service = new TrayIconService(IntPtr.Zero, () => false, () => false, () => false,
            () => panelToggles++, UnexpectedAction, UnexpectedAction, UnexpectedAction, UnexpectedAction, UnexpectedAction);
        // Deliver the callback without adding an icon to the user's notification area.
        Assert.IsTrue(service.HandleWindowMessage(TrayIconService.CallbackMessage, (IntPtr)leftButtonDoubleClick));
        Assert.AreEqual(1, panelToggles);
        service.Dispose();
        Assert.IsFalse(service.HandleWindowMessage(TrayIconService.CallbackMessage, (IntPtr)leftButtonDoubleClick));
        Assert.AreEqual(1, panelToggles);
    }

    private static void UnexpectedAction() => Assert.Fail("Unexpected tray command.");
}
