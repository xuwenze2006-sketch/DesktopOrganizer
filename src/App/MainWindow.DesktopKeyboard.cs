namespace DesktopOrganizer
{
    public partial class MainWindow
    {
        private long _layoutGestureVersion;
        private UIElement? LayoutGestureOwner =>
            _draggedElement ?? _pendingIconDragElement ?? _folderPortalDragCaptureElement ?? _groupResizeThumb;

        private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e) =>
            HandleDesktopPreviewKey(e, Keyboard.Modifiers);

        internal void HandleDesktopPreviewKey(KeyEventArgs e, ModifierKeys modifiers)
        {
            NativeMethods.DesktopKeyboardCommand? command = ResolveDesktopKeyboardCommand(
                e.Key,
                modifiers,
                e.IsRepeat);

            if (command == NativeMethods.DesktopKeyboardCommand.OpenIconMenu &&
                e.OriginalSource is FrameworkElement { Tag: IconTag })
            {
                // A focused icon already participates in WPF's keyboard context-menu service.
                return;
            }
            if (command != null &&
                CanExecuteDesktopKeyboardCommand(command.Value) &&
                ExecuteDesktopKeyboardCommand(command.Value))
            {
                e.Handled = true;
            }
        }

        private bool DesktopKeyboardCommandReceived(
            NativeMethods.DesktopKeyboardCommand command)
        {
            if (_isClosing || _openGroupContextMenu is not null ||
                Dispatcher.HasShutdownStarted)
            {
                return false;
            }

            bool desktopSearchReservationHeld =
                command == NativeMethods.DesktopKeyboardCommand.OpenDesktopSearch;
            if (desktopSearchReservationHeld)
            {
                if (!TryReserveDesktopSearchDialog(ref _desktopSearchDialogReservation))
                {
                    return false;
                }
            }
            else if (!CanExecuteDesktopKeyboardCommand(command))
            {
                return false;
            }

            // 键盘命令异步派发；同路径项目也可能在此期间被替换。
            bool escape = command == NativeMethods.DesktopKeyboardCommand.ClearSelection;
            var gesture = escape ? LayoutGestureOwner : null;
            long gestureVersion = _layoutGestureVersion;
            var undoTarget = command == NativeMethods.DesktopKeyboardCommand.UndoFileMove
                ? CurrentUndoAvailability.History.Next?.Id : null;
            // 钩子只读内存快照和序号，不访问磁盘或读取剪贴板内容。
            bool paste = command == NativeMethods.DesktopKeyboardCommand.PasteFiles;
            // 复制尚未派发或仍在核验时，粘贴跟随这一次请求。新复制不能继承旧的粘贴意图。
            if (paste && LinkPasteToPendingCopy()) return true;
            var copy = command == NativeMethods.DesktopKeyboardCommand.CopyFiles
                ? BeginFileCopy(CaptureFileSelection()) : null;
            uint sequence = paste ? _desktopFileClipboard.Sequence : 0;
            bool needsWarning = paste && sequence == _failedCopySequence;
            long? desktopRevision = _desktopPaths?.Revision;
            (string Path, string Identity)? renameTarget = null;
            if (command == NativeMethods.DesktopKeyboardCommand.RenameItem)
            {
                string selected = _selectedItemNames.Single();
                if (_appLayout.ItemIdentities.GetValueOrDefault(selected)?.FileId is not { Length: > 0 } identity)
                    return false;
                renameTarget = (_desktopItems[selected], identity);
            }
            try
            {
                // 低级键盘钩子必须立即返回；真实文件撤销与视觉更新只能在
                // Dispatcher 上执行，避免钩子超时后被 Windows 静默移除。
                _ = Dispatcher.BeginInvoke(
                    gesture != null ? DispatcherPriority.Send : DispatcherPriority.Input,
                    new Action(() =>
                    {
                        if (_isClosing)
                        {
                            if (desktopSearchReservationHeld)
                            {
                                ReleaseDesktopSearchDialog(ref _desktopSearchDialogReservation);
                            }
                            return;
                        }

                        if (escape && (gestureVersion != _layoutGestureVersion ||
                            !ReferenceEquals(gesture, LayoutGestureOwner) || _openGroupContextMenu != null)) return;

                        if (command == NativeMethods.DesktopKeyboardCommand.UndoFileMove &&
                            undoTarget != CurrentUndoAvailability.History.Next?.Id)
                        {
                            StatusText.Text = "撤销目标已变化，请核对后再按 Ctrl+Z";
                            return;
                        }
                        if ((paste || renameTarget.HasValue) &&
                            (desktopRevision != _desktopPaths?.Revision || desktopRevision != _desktopPathResolver.Current.Revision))
                        {
                            StatusText.Text = DesktopChangedMessage;
                            return;
                        }
                        if (copy != null)
                        {
                            if (!ReferenceEquals(copy, _pendingFileCopy)) return;
                            if (CanRouteFileClipboardShortcut()) _ = CopyDesktopFilesAsync(copy);
                            else CancelPendingFileCopy();
                            return;
                        }
                        if (paste && sequence != _desktopFileClipboard.Sequence)
                        {
                            StatusText.Text = "剪贴板已变化，请核对后再按 Ctrl+V";
                            return;
                        }
                        // 在旧内容提示出现前已排队的连按，不代表用户看完提示后确认粘贴。
                        if (needsWarning && _failedCopySequence != sequence) return;
                        ExecuteDesktopKeyboardCommand(command, desktopSearchReservationHeld, renameTarget, paste ? sequence : null);
                    }));
                return true;
            }
            catch (InvalidOperationException)
            {
                if (copy != null && ReferenceEquals(copy, _pendingFileCopy)) CancelPendingFileCopy();
                if (desktopSearchReservationHeld)
                {
                    ReleaseDesktopSearchDialog(ref _desktopSearchDialogReservation);
                }
                // Dispatcher 正在退出。
                return false;
            }
        }

        private bool CanExecuteDesktopKeyboardCommand(
            NativeMethods.DesktopKeyboardCommand command)
        {
            // 下拉框优先处理自己的 Esc 等按键，避免清空保留的桌面选区。
            if (_isChoosingFocusSound || _openGroupContextMenu is not null) return false;
            return command switch
            {
                NativeMethods.DesktopKeyboardCommand.OpenIconMenu => GetKeyboardMenuAnchor() is not null,
                NativeMethods.DesktopKeyboardCommand.CopyFiles =>
                    CanRouteFileClipboardShortcut() && CanCopySelectedFiles(),
                NativeMethods.DesktopKeyboardCommand.PasteFiles =>
                    CanRouteFileClipboardShortcut() && (_pendingFileCopy != null || _desktopFileClipboard.ContainsFiles),
                NativeMethods.DesktopKeyboardCommand.RenameItem =>
                    CanRouteFileClipboardShortcut() && CanRenameSelectedDesktopItem(),
                NativeMethods.DesktopKeyboardCommand.UndoFileMove =>
                    CurrentUndoAvailability.CanUndo,
                NativeMethods.DesktopKeyboardCommand.ClearSelection =>
                    LayoutGestureOwner != null || _selectedItemNames.Count > 0 || _lightDesktopDrawerId != null,
                NativeMethods.DesktopKeyboardCommand.SelectAllItems =>
                    _desktopItems.Count > 0,
                NativeMethods.DesktopKeyboardCommand.OpenDesktopSearch =>
                    Volatile.Read(ref _desktopSearchDialogReservation) == 0,
                NativeMethods.DesktopKeyboardCommand.RefreshDesktop =>
                    CanRouteDesktopRefreshShortcut(IsFolderPortalListFocused),
                _ => false
            };
        }

        private bool ExecuteDesktopKeyboardCommand(
            NativeMethods.DesktopKeyboardCommand command,
            bool desktopSearchReservationHeld = false,
            (string Path, string Identity)? renameTarget = null,
            uint? pasteSequence = null)
        {
            return command switch
            {
                NativeMethods.DesktopKeyboardCommand.OpenIconMenu => OpenIconMenuFromKeyboard(),
                NativeMethods.DesktopKeyboardCommand.CopyFiles when CanRouteFileClipboardShortcut() => CopySelectedDesktopFiles(),
                NativeMethods.DesktopKeyboardCommand.PasteFiles when CanRouteFileClipboardShortcut() => PasteFilesFromKeyboard(pasteSequence),
                NativeMethods.DesktopKeyboardCommand.RenameItem => RenameDesktopItemFromKeyboard(renameTarget),
                NativeMethods.DesktopKeyboardCommand.UndoFileMove =>
                    TryUndoLastFileMove(),
                NativeMethods.DesktopKeyboardCommand.ClearSelection
                    when LayoutGestureOwner != null => CancelLayoutGesture(),
                NativeMethods.DesktopKeyboardCommand.ClearSelection
                    when _selectedItemNames.Count > 0 || _lightDesktopDrawerId != null => ClearSelectionFromKeyboard(),
                NativeMethods.DesktopKeyboardCommand.SelectAllItems
                    when _desktopItems.Count > 0 => SelectAllItemsFromKeyboard(),
                NativeMethods.DesktopKeyboardCommand.OpenDesktopSearch =>
                    desktopSearchReservationHeld
                        ? ShowReservedDesktopSearchDialog()
                        : TryShowDesktopSearchDialog(),
                NativeMethods.DesktopKeyboardCommand.RefreshDesktop =>
                    RefreshDesktopFromKeyboard(),
                _ => false
            };
        }

        private bool RenameDesktopItemFromKeyboard((string Path, string Identity)? target)
        {
            if (!CanExecuteDesktopKeyboardCommand(NativeMethods.DesktopKeyboardCommand.RenameItem)) return false;
            string name = _selectedItemNames.Single();
            string path = _desktopItems[name];
            if (target.HasValue && !string.Equals(path, target.Value.Path, StringComparison.Ordinal)) return false;
            _ = RenameDesktopItemAsync(name, path, expectedIdentity: target?.Identity);
            return true;
        }

        internal static NativeMethods.DesktopKeyboardCommand? ResolveDesktopKeyboardCommand(
            Key key,
            ModifierKeys modifiers,
            bool isRepeat)
        {
            if (isRepeat)
            {
                return null;
            }

            return (key, modifiers) switch
            {
                (Key.Z, ModifierKeys.Control) => NativeMethods.DesktopKeyboardCommand.UndoFileMove,
                (Key.C, ModifierKeys.Control) => NativeMethods.DesktopKeyboardCommand.CopyFiles,
                (Key.V, ModifierKeys.Control) => NativeMethods.DesktopKeyboardCommand.PasteFiles,
                (Key.A, ModifierKeys.Control) => NativeMethods.DesktopKeyboardCommand.SelectAllItems,
                (Key.F, ModifierKeys.Control) => NativeMethods.DesktopKeyboardCommand.OpenDesktopSearch,
                (Key.Escape, ModifierKeys.None) => NativeMethods.DesktopKeyboardCommand.ClearSelection,
                (Key.F2, ModifierKeys.None) => NativeMethods.DesktopKeyboardCommand.RenameItem,
                (Key.F10, ModifierKeys.Shift) or (Key.Apps, ModifierKeys.None) => NativeMethods.DesktopKeyboardCommand.OpenIconMenu,
                (Key.F5, ModifierKeys.None) => NativeMethods.DesktopKeyboardCommand.RefreshDesktop,
                _ => null
            };
        }

        internal static bool CanRouteDesktopRefreshShortcut(
            bool folderPortalListHasKeyboardFocus) =>
            !folderPortalListHasKeyboardFocus;

        private bool RefreshDesktopFromKeyboard()
        {
            RefreshDesktop();
            return true;
        }

        internal static int ReplaceSelectionWithAllLoadedItems(
            ISet<string> selectedItemNames,
            IEnumerable<string> loadedItemNames)
        {
            ArgumentNullException.ThrowIfNull(selectedItemNames);
            ArgumentNullException.ThrowIfNull(loadedItemNames);

            selectedItemNames.Clear();
            foreach (string name in loadedItemNames)
            {
                selectedItemNames.Add(name);
            }
            return selectedItemNames.Count;
        }

        private bool SelectAllItemsFromKeyboard()
        {
            _groupRangeSelectionAnchor = null;
            int selectedCount = ReplaceSelectionWithAllLoadedItems(
                _selectedItemNames,
                _desktopItems.Keys.Where(IsSelectableItem));
            RefreshItemSelectionVisuals();
            if (selectedCount == 0)
            {
                return false;
            }

            StatusText.Text = $"已选择全部 {selectedCount} 个桌面项目；右键可批量操作，Esc 清除选择";
            return true;
        }

        private bool CancelLayoutGesture()
        {
            if (_draggedIsGroup) CompleteGroupDrag(commit: false);
            else ResetAllInteractionState(restoreDraggedVisual: true);
            StatusText.Text = "已取消拖动，保留原布局和选择";
            return true;
        }

        private bool ClearSelectionFromKeyboard()
        {
            StopGroupPeek();
            ClearItemSelection();
            return true;
        }
    }
}
