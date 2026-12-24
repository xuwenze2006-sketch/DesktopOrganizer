// 回收站专属小组件：状态、拖动、打开、清空与持久化
namespace DesktopOrganizer
{
    public partial class MainWindow
    {
        private static readonly string RecycleBinWidgetLocation = ShellItemLocation.Encode(
            ShellDesktopItemPolicy.RecycleBinParsingName,
            isFolder: true);

        private void InitializeRecycleBinWidget()
        {
            EnsureRecycleBinWidgetIcon();

            RecycleBinWidgetToggle.IsChecked = _appLayout.RecycleBinWidget.IsVisible;
            ApplyRecycleBinWidgetPosition();
            UpdateRecycleBinWidgetVisibility();
            ApplyRecycleBinStatus(new RecycleBinStatus(false, 0, 0, 0));
            RequestRecycleBinStatusRefresh();
            _recycleBinStatusTimer.Start();
        }

        private void EnsureRecycleBinWidgetIcon(bool forceReload = false)
        {
            if (forceReload)
            {
                RecycleBinWidgetIconHost.Content = null;
            }

            if (RecycleBinWidgetIconHost.Content == null)
            {
                RecycleBinWidgetIconHost.Content = CreateAsyncIconElement(
                    RecycleBinWidgetLocation,
                    "回收站",
                    parentGroup: null,
                    iconSize: 42,
                    shellPlaceholder: "♻");
            }
        }

        private void RecycleBinStatusTimer_Tick(object? sender, EventArgs e)
        {
            if (!_organizerPaused && _appLayout.RecycleBinWidget.IsVisible)
            {
                RequestRecycleBinStatusRefresh();
            }
        }

        private void InitializeRecycleBinContextMenu()
        {
            var menu = RecycleBinWidget.ContextMenu;
            DesktopContextMenuAppearance.Apply(menu);
            DesktopContextMenuAppearance.SetIcon(RecycleBinContextOpenMenuItem, "\uE8DA");
            DesktopContextMenuAppearance.SetIcon(RecycleBinContextEmptyMenuItem, "\uE74D");
            DesktopContextMenuAppearance.SetIcon(RecycleBinContextHideMenuItem, "\uE890");
            TrackGroupContextMenu(menu);
        }

        private void RecycleBinMenuButton_Click(object sender, RoutedEventArgs e)
        {
            DesktopContextMenuAppearance.OpenBelow(RecycleBinWidget.ContextMenu, (FrameworkElement)sender);
            e.Handled = true;
        }

        // 轮询只合并请求。文件变化后必须丢弃旧读数并再查一次，所有状态切换均在 UI 线程。
        private bool _recycleBinStatusInvalidated;

        private void RequestRecycleBinStatusRefresh(bool changed = false)
        {
            if (_isClosing || _lifetimeCts.IsCancellationRequested) return;
            if (_recycleBinStatusRefreshRunning != 0)
            {
                _recycleBinStatusInvalidated |= changed;
                return;
            }

            _ = RefreshRecycleBinStatusAsync(NativeMethods.QueryRecycleBinStatus);
        }

        private async Task RefreshRecycleBinStatusAsync(Func<RecycleBinStatus> query)
        {
            _recycleBinStatusRefreshRunning = 1;
            try
            {
                do
                {
                    _recycleBinStatusInvalidated = false;
                    var token = _lifetimeCts.Token;
                    RecycleBinStatus status;
                    try
                    {
                        status = await Task.Run(query, token);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception exception)
                    {
                        _diagnostics.Log($"RECYCLE_WIDGET query failed: {exception.Message}");
                        status = new RecycleBinStatus(false, 0, 0, exception.HResult);
                    }
                    if (_isClosing || token.IsCancellationRequested || Dispatcher.HasShutdownStarted) return;
                    if (!_recycleBinStatusInvalidated) ApplyRecycleBinStatus(status);
                }
                while (_recycleBinStatusInvalidated);
            }
            catch (Exception exception)
            {
                _diagnostics.Log($"RECYCLE_WIDGET refresh failed: {exception.Message}");
            }
            finally
            {
                _recycleBinStatusRefreshRunning = 0;
            }
        }

        private void ApplyRecycleBinStatus(RecycleBinStatus status)
        {
            if (_isClosing)
            {
                return;
            }

            bool previousStatusWasAvailable = _recycleBinStatus.IsAvailable;
            bool previousStatusWasEmpty = previousStatusWasAvailable &&
                _recycleBinStatus.ItemCount == 0;
            _recycleBinStatus = status;
            UpdateEmptyRecycleBinCommands();
            if (!status.IsAvailable)
            {
                RecycleBinWidgetCountText.Text = "状态暂不可用";
                RecycleBinWidgetSizeText.Text = "仍可打开回收站";
                RecycleBinWidgetStatusDot.Background = RecycleBinUnavailableBrush;
                return;
            }

            bool isEmpty = status.ItemCount == 0;
            if (!previousStatusWasAvailable || previousStatusWasEmpty != isEmpty)
            {
                // Explorer 的回收站图标会区分空/非空。只在状态跨越空与非空时
                // 失效这一项缓存，避免四秒轮询不断重新提取 Shell 图标。
                InvalidateIconCacheLocations([RecycleBinWidgetLocation]);
                EnsureRecycleBinWidgetIcon(forceReload: true);
            }

            RecycleBinWidgetCountText.Text = isEmpty
                ? "回收站为空"
                : $"{status.ItemCount:N0} 项待清理";
            RecycleBinWidgetSizeText.Text = isEmpty
                ? "桌面保持清爽"
                : $"占用 {FormatRecycleBinSize(status.SizeBytes)}";
            RecycleBinWidgetStatusDot.Background = isEmpty
                ? RecycleBinEmptyBrush
                : RecycleBinOccupiedBrush;
        }

        private static string FormatRecycleBinSize(long bytes)
        {
            if (bytes < 1024)
            {
                return $"{bytes} B";
            }

            string[] units = ["KB", "MB", "GB", "TB"];
            double value = bytes;
            int unitIndex = -1;
            do
            {
                value /= 1024;
                unitIndex++;
            }
            while (value >= 1024 && unitIndex < units.Length - 1);

            return value >= 100
                ? $"{value:0} {units[unitIndex]}"
                : $"{value:0.#} {units[unitIndex]}";
        }

        private void RecycleBinOpenButton_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            OpenDesktopItem(RecycleBinWidgetLocation);
        }

        private void RecycleBinWidget_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left ||
                e.ClickCount < 2 ||
                IsPointerOverButton(e.OriginalSource as DependencyObject))
            {
                return;
            }

            e.Handled = true;
            OpenDesktopItem(RecycleBinWidgetLocation);
        }

        private bool CanEmptyRecycleBin =>
            !_isClosing && !_isRecycleBinEmptying && !HasPendingFileOperations &&
            !_fileOperationJournalProtected && _recycleBinStatus.IsAvailable && _recycleBinStatus.ItemCount > 0;

        private void UpdateEmptyRecycleBinCommands()
        {
            bool enabled = CanEmptyRecycleBin;
            RecycleBinEmptyButton.IsEnabled = enabled;
            RecycleBinContextEmptyMenuItem.IsEnabled = enabled;
            RecycleBinEmptyButton.Content = _isRecycleBinEmptying ? "清理中…" : "清空";
        }

        private void RecycleBinEmptyButton_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (!CanEmptyRecycleBin) return;

            var confirmed = _recycleBinStatus;
            var confirmation = MessageBox.Show(
                $"确定永久删除回收站中的 {confirmed.ItemCount:N0} 个项目（{FormatRecycleBinSize(confirmed.SizeBytes)}）吗？\n\n此操作无法撤销。",
                "清空回收站", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (confirmation != MessageBoxResult.Yes || _isClosing) return;

            // 确认对话框仍会处理桌面刷新和其他任务的完成消息。
            if (!CanEmptyRecycleBin || !RecycleBinOperations.MatchesConfirmation(confirmed, _recycleBinStatus))
            {
                StatusText.Text = "回收站或文件任务状态已变化，未清空，请重新确认。";
                RequestRecycleBinStatusRefresh();
                return;
            }

            var entry = new FileOperationJournalEntry
            {
                Kind = FileOperationJournalKind.EmptyRecycleBin,
                DisplayName = $"回收站中的 {confirmed.ItemCount:N0} 个项目",
                IsAggregate = true
            };
            IntPtr owner = new WindowInteropHelper(this).Handle;
            TryQueueFileOperation(
                [entry], [RecycleBinWidgetLocation],
                "已有文件操作正在进行，请完成后再清空回收站", "清空回收站",
                token => DispatchJournaledOperation(entry, () => RecycleBinOperations.Empty(
                    confirmed, NativeMethods.QueryRecycleBinStatus, () => NativeMethods.EmptyRecycleBin(owner), token)),
                CompleteEmptyRecycleBin,
                () => StatusText.Text = "回收站清理任务已排队");
        }

        private void CompleteEmptyRecycleBin(FileOperationDispatchResult result)
        {
            string message;
            if (!result.Executed)
                message = $"未执行清空回收站：{result.ErrorMessage}";
            else if (result.Entry.State == FileOperationJournalState.Succeeded)
            {
                ApplyRecycleBinStatus(new RecycleBinStatus(true, 0, 0, 0));
                message = "回收站已清空，该操作不可撤销";
            }
            else
                message = result.Entry.ErrorMessage ?? "回收站未能清空";

            if (result.Executed && !result.JournalPersisted)
                message += "，结果未写入账本，请人工核对";
            StatusText.Text = message;
            _diagnostics.Log($"RECYCLE_WIDGET empty executed={result.Executed} state={result.Entry.State} persisted={result.JournalPersisted}");
            RequestRecycleBinStatusRefresh(changed: true);
            if (!result.Executed || result.Entry.State == FileOperationJournalState.Failed || !result.JournalPersisted)
                MessageBox.Show(message, "清空回收站需要核对", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void RecycleBinWidgetToggle_Click(object sender, RoutedEventArgs e)
        {
            _appLayout.RecycleBinWidget.IsVisible = RecycleBinWidgetToggle.IsChecked == true;
            UpdateRecycleBinWidgetVisibility();
            SaveLayout();
            StatusText.Text = _appLayout.RecycleBinWidget.IsVisible
                ? "回收站组件已显示"
                : "回收站组件已隐藏；可在整理面板中恢复";
        }

        private void HideRecycleBinWidgetMenuItem_Click(object sender, RoutedEventArgs e)
        {
            _appLayout.RecycleBinWidget.IsVisible = false;
            RecycleBinWidgetToggle.IsChecked = false;
            UpdateRecycleBinWidgetVisibility();
            SaveLayout();
            StatusText.Text = "回收站组件已隐藏；可在整理面板中恢复";
        }

        private void UpdateRecycleBinWidgetVisibility()
        {
            ClearRecycleBinDropPreview();
            RecycleBinWidget.Visibility =
                !_organizerPaused && _appLayout.RecycleBinWidget.IsVisible
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            if (RecycleBinWidget.Visibility == Visibility.Visible)
            {
                ClampRecycleBinWidgetToDesktop(updateLayout: true);
                RequestRecycleBinStatusRefresh();
            }
        }

        private void ApplyRecycleBinWidgetPosition()
        {
            RecycleBinWidget.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Rect primary = GetPrimaryWorkArea();
            double x = _appLayout.RecycleBinWidget.X ??
                Math.Max(primary.Left + 14, primary.Right - RecycleBinWidgetWidth - 18);
            double y = _appLayout.RecycleBinWidget.Y ??
                Math.Max(primary.Top + 14, primary.Bottom - RecycleBinWidgetHeight - 18);
            SetRecycleBinWidgetPosition(x, y, updateLayout: true);
        }

        private Point GetRecycleBinWidgetPosition()
        {
            Thickness margin = RecycleBinWidget.Margin;
            return new Point(SafeCanvasCoordinate(margin.Left), SafeCanvasCoordinate(margin.Top));
        }

        private Rect GetRecycleBinWidgetBounds()
        {
            Point position = GetRecycleBinWidgetPosition();
            double width = GetRenderedLength(
                RecycleBinWidget.ActualWidth,
                RecycleBinWidget.Width,
                RecycleBinWidget.DesiredSize.Width);
            double height = GetRenderedLength(
                RecycleBinWidget.ActualHeight,
                RecycleBinWidget.Height,
                RecycleBinWidget.DesiredSize.Height);
            return new Rect(position.X, position.Y, width, height);
        }

        private Rect? GetRecycleBinWidgetObstacle()
        {
            if (_organizerPaused ||
                !_appLayout.RecycleBinWidget.IsVisible ||
                RecycleBinWidget.Visibility != Visibility.Visible)
            {
                return null;
            }

            Rect bounds = GetRecycleBinWidgetBounds();
            bounds.Inflate(8, 8);
            return bounds;
        }

        private void ClampRecycleBinWidgetToDesktop(bool updateLayout = true)
        {
            Point position = GetRecycleBinWidgetPosition();
            SetRecycleBinWidgetPosition(position.X, position.Y, updateLayout);
        }

        private void SetRecycleBinWidgetPosition(double x, double y, bool updateLayout)
        {
            Point clamped = ClampRectToUsableDesktop(
                x,
                y,
                RecycleBinWidgetWidth,
                RecycleBinWidgetHeight);
            RecycleBinWidget.Margin = new Thickness(clamped.X, clamped.Y, 0, 0);
            if (updateLayout)
            {
                _appLayout.RecycleBinWidget.X = clamped.X;
                _appLayout.RecycleBinWidget.Y = clamped.Y;
            }
        }

        private void RecycleBinWidgetDragHandle_PreviewMouseLeftButtonDown(
            object sender,
            MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left ||
                IsPointerOverButton(e.OriginalSource as DependencyObject))
            {
                return;
            }

            RecoverStaleInteractionState();
            _isRecycleBinWidgetDragging = true;
            _recycleBinWidgetDragMoved = false;
            _recycleBinWidgetDragStartMousePoint = e.GetPosition(RootGrid);
            _recycleBinWidgetDragStartPosition = GetRecycleBinWidgetPosition();
            if (!Mouse.Capture(RecycleBinWidgetDragHandle, CaptureMode.Element))
            {
                _isRecycleBinWidgetDragging = false;
                return;
            }

            e.Handled = true;
        }

        private void RecycleBinWidgetDragHandle_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (!_isRecycleBinWidgetDragging || e.LeftButton != MouseButtonState.Pressed)
            {
                return;
            }

            Point current = e.GetPosition(RootGrid);
            Vector delta = current - _recycleBinWidgetDragStartMousePoint;
            if (!_recycleBinWidgetDragMoved && delta.Length < 3)
            {
                return;
            }

            _recycleBinWidgetDragMoved = true;
            SetRecycleBinWidgetPosition(
                _recycleBinWidgetDragStartPosition.X + delta.X,
                _recycleBinWidgetDragStartPosition.Y + delta.Y,
                updateLayout: false);
            e.Handled = true;
        }

        private void RecycleBinWidgetDragHandle_PreviewMouseLeftButtonUp(
            object sender,
            MouseButtonEventArgs e)
        {
            bool moved = _recycleBinWidgetDragMoved;
            CompleteRecycleBinWidgetDrag();
            e.Handled = moved;
        }

        private void RecycleBinWidgetDragHandle_LostMouseCapture(object sender, MouseEventArgs e)
        {
            CompleteRecycleBinWidgetDrag();
        }

        private void CompleteRecycleBinWidgetDrag()
        {
            if (!_isRecycleBinWidgetDragging)
            {
                return;
            }

            bool moved = _recycleBinWidgetDragMoved;
            _isRecycleBinWidgetDragging = false;
            _recycleBinWidgetDragMoved = false;
            if (ReferenceEquals(Mouse.Captured, RecycleBinWidgetDragHandle))
            {
                Mouse.Capture(null);
            }

            if (moved)
            {
                ClampRecycleBinWidgetToDesktop(updateLayout: true);
                SaveLayout();
                StatusText.Text = "回收站组件位置已保存";
            }
        }
    }
}
