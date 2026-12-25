// 图标视觉、菜单与多选
// 本文件由 v1.12 完整功能重构拆分；行为逻辑保持自 v1.11.6 不变。
namespace DesktopOrganizer
{
    public partial class MainWindow
    {
        private FrameworkElement CreateIconVisual(string fullPath, string displayName, GroupInfo? parentGroup)
        {
            bool isGroupedIcon = parentGroup != null;
            bool isShellNamespace = ShellItemLocation.TryDecode(
                fullPath,
                out string shellParsingName,
                out _);
            bool isPhysicalFolder = !isShellNamespace && _desktopItemTypes.IsFolderLike(fullPath);
            var content = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };

            FrameworkElement iconElement = CreateAsyncIconElement(fullPath, displayName, parentGroup);

            var label = new TextBlock
            {
                Text = !isShellNamespace &&
                       displayName.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) &&
                       !isPhysicalFolder
                    ? displayName[..^4]
                    : displayName,
                Foreground = isGroupedIcon
                    ? WarmPaperTheme.PrimaryTextBrush
                    : MediaBrushes.White,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = IconLabelHeight,
                LineHeight = IconLabelLineHeight,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                FontSize = 11,
                Margin = new Thickness(2, 0, 2, 0)
            };
            TextOptions.SetTextFormattingMode(label, TextFormattingMode.Display);

            // 用轻量半透明底代替每个文字的 DropShadowEffect。大量阴影处于全屏透明窗口中
            // 会在鼠标移动和拖动时触发昂贵的离屏渲染。
            var labelBackground = new Border
            {
                Background = isGroupedIcon
                    ? MediaBrushes.Transparent
                    : IconLabelBackgroundBrush,
                CornerRadius = new CornerRadius(isGroupedIcon ? 4 : 3),
                Padding = isGroupedIcon ? new Thickness(2, 1, 2, 1) : new Thickness(1),
                Child = label
            };

            content.Children.Add(iconElement);
            content.Children.Add(labelBackground);

            double tileWidth = isGroupedIcon
                ? GetGroupedIconTileWidth(parentGroup!)
                : IconCellWidth - 10;
            double tileHeight = isGroupedIcon
                ? (_appLayout.CompactGroupLayout ? IconTileMinHeight : IconTileMinHeight + 2)
                : IconTileMinHeight;
            double tileMargin = isGroupedIcon
                ? (_appLayout.CompactGroupLayout ? 1.5 : 2)
                : 3;

            var hitTarget = new Border
            {
                Width = tileWidth,
                Height = tileHeight,
                Margin = new Thickness(tileMargin),
                Padding = new Thickness(2),
                Background = MediaBrushes.Transparent,
                BorderBrush = MediaBrushes.Transparent,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(6),
                Tag = new IconTag
                {
                    DisplayName = displayName,
                    FullPath = fullPath,
                    Kind = isShellNamespace ? DesktopItemKind.ShellNamespace : DesktopItemKind.FileSystem,
                    Group = parentGroup
                },
                Child = content,
                SnapsToDevicePixels = true
            };

            string location = isShellNamespace ? shellParsingName : fullPath;
            string guidance = (isPhysicalFolder, isShellNamespace, isGroupedIcon) switch
            {
                (true, _, true) => "真实文件夹：拖到中央会移入真实文件，拖到左右边缘可排序。",
                (true, _, false) => "真实文件夹：拖入此处会移动真实文件。",
                (_, true, true) => "Windows Shell 系统项目，拖出分类框可变为自由图标。",
                (_, true, false) => "Windows Shell 系统项目，可拖入虚拟分类。",
                (_, _, true) => "拖出分类框可变为自由图标，右键可批量操作。",
                _ when _appLayout.IsEditMode => "拖动可调整位置，或移入真实文件夹、虚拟分类。",
                _ => "可拖入真实文件夹或虚拟分类。"
            };
            string selection = isGroupedIcon
                ? "单击选择，双击打开。Ctrl+单击多选，Shift+单击连续选择。"
                : "单击选择，双击打开。Ctrl+单击多选。";
            string help = $"{guidance}\n{selection}";
            System.Windows.Automation.AutomationProperties.SetHelpText(hitTarget, $"{help}\n{location}");
            hitTarget.ToolTip = label.Text;
            hitTarget.ToolTipOpening += OpenToolTip;

            // Most tiles are never hovered. Build the popup on first use, without looking up the file again.
            void OpenToolTip(object sender, ToolTipEventArgs e)
            {
                hitTarget.ToolTip = DesktopContextMenuAppearance.CreateDetailToolTip(label.Text, location, help);
                hitTarget.ToolTipOpening -= OpenToolTip;
            }

            _allIconVisuals[displayName] = hitTarget;
            ApplyIconSelectionVisual(displayName, hitTarget, isMouseOver: false);
            hitTarget.MouseEnter += (_, _) =>
                ApplyIconSelectionVisual(displayName, hitTarget, isMouseOver: true);
            hitTarget.MouseLeave += (_, _) =>
                ApplyIconSelectionVisual(displayName, hitTarget, isMouseOver: false);
            System.Windows.Automation.AutomationProperties.SetName(hitTarget, label.Text);
            hitTarget.ContextMenu = new DeferredIconMenu { Items = { new Separator() } };
            hitTarget.ContextMenuOpening += (_, _) => EnsureIconContextMenu(hitTarget);
            hitTarget.PreviewMouseDown += (_, _) => _lastIconMenuAnchor = displayName;

            ApplyFileOperationState(hitTarget, fullPath, !isShellNamespace && IsFileOperationPending(fullPath));

            if (parentGroup == null)
            {
                hitTarget.PreviewMouseLeftButtonDown += Icon_MouseLeftButtonDown;
                hitTarget.MouseLeftButtonUp += Icon_MouseLeftButtonUp;
                hitTarget.MouseMove += Icon_MouseMove;
                hitTarget.LostMouseCapture += Icon_LostMouseCapture;
            }
            else
            {
                hitTarget.PreviewMouseLeftButtonDown += GroupedIcon_MouseLeftButtonDown;
                hitTarget.PreviewMouseMove += GroupedIcon_MouseMove;
                hitTarget.PreviewMouseLeftButtonUp += GroupedIcon_MouseLeftButtonUp;
                hitTarget.LostMouseCapture += GroupedIcon_LostMouseCapture;
            }

            return hitTarget;
        }

        private void ApplyFileOperationState(FrameworkElement tile, string path, bool pending)
        {
            tile.Cursor = pending ? Cursors.Wait : Cursors.Hand;
            tile.Opacity = pending ? 0.52 : 1.0;
            tile.IsHitTestVisible = !pending;
            tile.Focusable = !pending;
            if (pending)
                _physicalFolderDropTargets.Remove(path);
            else if (tile.Tag is IconTag { Kind: DesktopItemKind.FileSystem } &&
                     _desktopItemTypes.IsFolderLike(path) && Directory.Exists(path))
                _physicalFolderDropTargets[path] = tile;
        }

        private double GetGroupedIconPanelWidth(GroupInfo group)
        {
            double availableWidth = Math.Max(120, group.Width - 20);
            if (!group.UseUniformTrackWidth || group.IsSizeLocked)
            {
                return availableWidth;
            }
            double margins = _appLayout.CompactGroupLayout ? 3 : 4;
            return Math.Min(availableWidth,
                GetDesiredGroupColumnCount(group) * (GetGroupedIconTileWidth(group) + margins));
        }

        private double GetGroupedIconTileWidth(GroupInfo group)
        {
            // 为内容边距、边框、ScrollViewer 的垂直滚动条预留空间。
            // 默认 280 DIP 宽的分组应稳定容纳 3 列，而不是因滚动条出现退化为 2 列。
            double reservedChromeWidth = _appLayout.CompactGroupLayout ? 32 : 38;
            double horizontalTileMargins = _appLayout.CompactGroupLayout ? 3 : 4;
            int desiredColumns = GetDesiredGroupColumnCount(group);
            double availableWidth = Math.Max(120, group.Width - reservedChromeWidth);
            double widthPerColumn = Math.Floor(availableWidth / desiredColumns);
            return Math.Clamp(
                widthPerColumn - horizontalTileMargins,
                66,
                IconCellWidth - 10);
        }

        internal ContextMenu CreateIconContextMenu(string fullPath, string displayName, GroupInfo? parentGroup,
            Func<bool>? isCurrent = null)
        {
            bool isShellNamespace = ShellItemLocation.TryDecode(fullPath, out string shellParsingName, out _);
            var menu = DesktopContextMenuAppearance.CreateMenu();
            if (isCurrent != null) GuardMenuOwner(menu, isCurrent);

            var open = DesktopContextMenuAppearance.CreateItem("打开", "\uE8E5");
            open.Click += (_, _) => OpenDesktopItem(fullPath);
            menu.Items.Add(open);

            if (isShellNamespace)
            {
                var properties = DesktopContextMenuAppearance.CreateItem("属性", "\uE946");
                properties.Click += (_, _) => OpenShellItemProperties(shellParsingName, displayName);
                menu.Items.Add(properties);
            }
            else
            {
                var reveal = DesktopContextMenuAppearance.CreateItem("在资源管理器中显示", "\uE838");
                reveal.Click += (_, _) => RevealInExplorer(fullPath);
                menu.Items.Add(reveal);
            }

            MenuItem? copyFiles = null;
            var copyOwner = new object();
            MenuItem? rename = null;
            string? renameIdentity = null;
            if (!isShellNamespace)
            {
                rename = DesktopContextMenuAppearance.CreateItem("重命名…", "\uE8AC");
                rename.InputGestureText = "F2";
                rename.Click += async (_, _) => await RenameDesktopItemAsync(displayName, fullPath, expectedIdentity: renameIdentity);
                menu.Items.Add(rename);
                copyFiles = DesktopContextMenuAppearance.CreateItem("复制", "\uE8C8");
                copyFiles.InputGestureText = "Ctrl+C";
                copyFiles.Tag = "copy-files";
                copyFiles.Click += (_, _) =>
                {
                    if (_menuCopy is not { } active || !ReferenceEquals(active.Owner, copyOwner)) return;
                    _menuCopy = null;
                    _ = CopyDesktopFilesAsync(BeginFileCopy(active.Selection));
                };
                menu.Items.Add(copyFiles);
            }
            menu.Items.Add(CreatePasteFilesMenuItem(menu,
                !isShellNamespace && _desktopItemTypes.IsFolderLike(fullPath) ? (displayName, fullPath) : null));
            menu.Items.Add(new Separator());
            var editTags = DesktopContextMenuAppearance.CreateItem("本地标签…", "\uE8EC");
            editTags.Click += (_, _) => EditDesktopItemTags(displayName);
            var tagMenu = DesktopContextMenuAppearance.CreateItem("本地标签", "\uE8EC");
            tagMenu.Visibility = Visibility.Collapsed;
            var editOne = DesktopContextMenuAppearance.CreateItem("编辑此项标签…", "\uE70F");
            editOne.Click += (_, _) => EditDesktopItemTags(displayName);
            var batchAddTags = DesktopContextMenuAppearance.CreateItem("添加标签…", "\uE710");
            batchAddTags.Click += (_, _) => EditSelectedItemTags(remove: false);
            var batchRemoveTags = DesktopContextMenuAppearance.CreateItem("移除标签…", "\uE738");
            batchRemoveTags.Click += (_, _) => EditSelectedItemTags(remove: true);
            tagMenu.Items.Add(editOne);
            tagMenu.Items.Add(new Separator());
            tagMenu.Items.Add(batchAddTags);
            tagMenu.Items.Add(batchRemoveTags);
            menu.Items.Add(editTags);
            menu.Items.Add(tagMenu);

            var select = DesktopContextMenuAppearance.CreateItem("取消选择", "\uE8E6");
            select.Click += (_, _) => ToggleItemSelection(displayName);
            menu.Items.Add(select);

            if (parentGroup == null && _appLayout.IsEditMode)
            {
                var align = DesktopContextMenuAppearance.CreateItem("对齐到网格", "\uE80A");
                align.Click += (_, _) => AlignSingleIconToGrid(displayName);
                menu.Items.Add(align);
            }

            MenuItem? remove = null;
            if (parentGroup != null)
            {
                remove = DesktopContextMenuAppearance.CreateItem("移出分类框", "\uE8DE");
                remove.ToolTip = "将此项恢复为桌面自由图标";
                remove.Click += (_, _) => RemoveFromGroup(parentGroup, displayName);
                menu.Items.Add(remove);
            }

            var batchRemove = DesktopContextMenuAppearance.CreateItem("将所选项目移出分类框", "\uE8DE");
            batchRemove.ToolTip = "将所选项目恢复为桌面自由图标";
            batchRemove.Visibility = Visibility.Collapsed;
            batchRemove.Click += (_, _) => RemoveSelectedItemsFromGroups();
            menu.Items.Add(batchRemove);

            MenuItem? delete = null;
            var recycleSeparator = new Separator { Visibility = isShellNamespace ? Visibility.Collapsed : Visibility.Visible };
            menu.Items.Add(recycleSeparator);
            if (!isShellNamespace)
            {
                delete = DesktopContextMenuAppearance.CreateItem("移到回收站…", "\uE74D");
                delete.ToolTip = "将真实文件或文件夹移到 Windows 回收站";
                delete.Click += (_, _) => MoveItemToRecycleBin(fullPath, displayName);
                menu.Items.Add(delete);
            }

            var batchDelete = DesktopContextMenuAppearance.CreateItem("将所选项目移到回收站…", "\uE74D");
            batchDelete.Visibility = Visibility.Collapsed;
            batchDelete.Click += (_, _) => MoveSelectedItemsToRecycleBin();
            menu.Items.Add(batchDelete);

            menu.Opened += (_, _) =>
            {
                if (!_selectedItemNames.Contains(displayName))
                {
                    _selectedItemNames.Clear();
                    _selectedItemNames.Add(displayName);
                    _groupRangeSelectionAnchor = parentGroup == null
                        ? null
                        : new GroupRangeSelectionAnchor(parentGroup.Id, displayName);
                    RefreshItemSelectionVisuals();
                }

                UpdateIconTagCaption(editTags, displayName);
                if (rename != null)
                {
                    renameIdentity = _appLayout.ItemIdentities.GetValueOrDefault(displayName)?.FileId;
                    rename.IsEnabled = CanRenameSelectedDesktopItem() && PathsEqual(_desktopItems[displayName], fullPath);
                }
                _menuCopy = null;
                if (copyFiles != null)
                {
                    copyFiles.IsEnabled = CanCopySelectedFiles() && _desktopItems[displayName] == fullPath;
                    if (copyFiles.IsEnabled) _menuCopy = (copyOwner, CaptureCopySelection());
                }
                select.Header = _selectedItemNames.Contains(displayName) ? "取消选择" : "选择此项目";
                int selectedCount = _selectedItemNames.Count;
                int selectedPhysicalCount = _selectedItemNames.Count(name =>
                    _desktopItems.TryGetValue(name, out string? location) &&
                    !ShellItemLocation.TryDecode(location, out _, out _));
                bool selectedHasPendingFileOperation = _selectedItemNames.Any(name =>
                    _desktopItems.TryGetValue(name, out string? location) &&
                    !ShellItemLocation.TryDecode(location, out _, out _) &&
                    IsFileOperationPending(location));
                bool multi = selectedCount > 1;
                editTags.Visibility = multi ? Visibility.Collapsed : Visibility.Visible;
                tagMenu.Visibility = multi ? Visibility.Visible : Visibility.Collapsed;
                editOne.ToolTip = editTags.ToolTip;
                if (remove != null) remove.Header = multi ? "将此项移出分类框" : "移出分类框";
                batchRemove.Visibility = selectedCount > 1 ? Visibility.Visible : Visibility.Collapsed;
                batchDelete.Visibility = selectedPhysicalCount > 1 ? Visibility.Visible : Visibility.Collapsed;
                batchAddTags.IsEnabled = !selectedHasPendingFileOperation;
                batchRemoveTags.IsEnabled = !selectedHasPendingFileOperation;
                batchRemove.IsEnabled = !selectedHasPendingFileOperation;
                batchDelete.IsEnabled = !selectedHasPendingFileOperation;
                batchAddTags.Header = $"为所选 {selectedCount} 项添加本地标签…";
                batchRemoveTags.Header = $"从所选 {selectedCount} 项移除本地标签…";
                batchRemove.Header = $"将所选 {selectedCount} 项移出分类框";
                batchDelete.Header = $"将所选 {selectedPhysicalCount} 个文件项目移到回收站…";
                recycleSeparator.Visibility = delete != null || selectedPhysicalCount > 1 ? Visibility.Visible : Visibility.Collapsed;
                if (delete != null)
                {
                    delete.Header = multi ? "将此项移到回收站…" : "移到回收站…";
                    delete.IsEnabled = !IsFileOperationPending(fullPath) &&
                        (File.Exists(fullPath) || Directory.Exists(fullPath));
                }
            };

            return menu;
        }

        private void UpdateIconTagCaption(MenuItem editor, string displayName)
        {
            string formatted = ItemTagPolicy.FormatEditorText(
                _appLayout.ItemTags.TryGetValue(displayName, out List<string>? tags)
                    ? tags
                    : null);
            var text = new System.Globalization.StringInfo(formatted);
            var preview = text.LengthInTextElements > 12 ? text.SubstringByTextElements(0, 12) + "…" : formatted;
            editor.Header = preview.Length == 0 ? "本地标签…" : "本地标签 · " + preview.Replace("_", "__");
            editor.ToolTip = formatted.Length == 0 ? "编辑此项的本地标签" : formatted;
        }

        internal void EditDesktopItemTags(string displayName, Func<SimpleInputDialog, bool?>? confirm = null)
        {
            if (!_desktopItems.ContainsKey(displayName) ||
                !_appLayout.ItemIdentities.TryGetValue(displayName, out DesktopItemIdentityInfo? identity))
            {
                StatusText.Text = $"“{displayName}”已不在当前桌面，请刷新后重试";
                return;
            }

            DesktopItemIdentityInfo expectedIdentity = identity.Copy();
            string current = ItemTagPolicy.FormatEditorText(
                _appLayout.ItemTags.TryGetValue(displayName, out List<string>? tags)
                    ? tags
                    : null);
            SimpleInputDialog dialog = CreateInputDialog(
                "用逗号或分号分隔标签；留空清除全部标签。\n" +
                "含分隔符的标签用英文双引号包围，内部双引号写成两个。\n" +
                "普通引号文本按字面保留；标签内部可含空格：",
                current);
            dialog.AllowEmpty = true;
            dialog.Title = "编辑本地标签";
            dialog.Width = 480;
            ConfigureTagEditorValidation(dialog);
            if ((confirm != null ? confirm(dialog) : dialog.ShowDialog()) != true)
            {
                return;
            }

            List<string> matchingNames = _appLayout.ItemIdentities
                .Where(pair => _desktopItems.ContainsKey(pair.Key) &&
                    InboxQueueManager.IdentitiesMatch(expectedIdentity, pair.Value))
                .Select(pair => pair.Key)
                .ToList();
            string? currentName = matchingNames.FirstOrDefault(name =>
                name.Equals(displayName, StringComparison.OrdinalIgnoreCase)) ??
                (matchingNames.Count == 1 ? matchingNames[0] : null);
            if (currentName == null)
            {
                StatusText.Text = $"“{displayName}”已变化或无法唯一确认；本次未修改标签，请重新选择项目后重试";
                return;
            }
            displayName = currentName;

            if (!ItemTagPolicy.TryParseEditorText(dialog.ResultText, out List<string> normalized, out string message))
            {
                StatusText.Text = message;
                return;
            }
            bool changed = ItemTagPolicy.SetTags(
                _appLayout.ItemTags,
                displayName,
                normalized);
            if (changed)
            {
                SaveLayout();
            }

            StatusText.Text = !changed
                ? $"“{displayName}”的本地标签未变化"
                : normalized.Count == 0
                    ? $"已清除“{displayName}”的本地标签"
                    : $"已保存“{displayName}”的本地标签：{string.Join("、", normalized)}";
        }

        internal void EditSelectedItemTags(bool remove, Func<SimpleInputDialog, bool?>? confirm = null)
        {
            if (_selectedItemNames.Count(_desktopItems.ContainsKey) < 2)
            {
                StatusText.Text = "请先选择至少两个桌面项目";
                return;
            }

            string prompt = remove ? "输入要从所选项目移除的标签。" : "输入要为所选项目添加的标签。";
            SimpleInputDialog dialog = CreateInputDialog(
                prompt + "用逗号或分号分隔。\n" +
                "含分隔符的标签用英文双引号包围，内部双引号写成两个。\n" +
                "普通引号文本按字面保留：",
                string.Empty);
            dialog.Title = remove ? "批量移除本地标签" : "批量添加本地标签";
            dialog.Width = 480;
            ConfigureTagEditorValidation(dialog);
            if ((confirm != null ? confirm(dialog) : dialog.ShowDialog()) != true)
            {
                return;
            }

            if (!ItemTagPolicy.TryParseEditorText(dialog.ResultText, out List<string> tags, out string message))
            {
                StatusText.Text = message;
                return;
            }
            if (tags.Count == 0)
            {
                StatusText.Text = "未输入有效标签，本次没有修改";
                return;
            }

            List<string> selectedNames = _selectedItemNames
                .Where(_desktopItems.ContainsKey)
                .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            if (selectedNames.Count < 2)
            {
                StatusText.Text = "所选项目已变化，当前不足两项，本次没有修改";
                return;
            }

            int changedCount = 0;
            foreach (string name in selectedNames)
            {
                bool changed = remove
                    ? ItemTagPolicy.RemoveTags(_appLayout.ItemTags, name, tags)
                    : ItemTagPolicy.AddTags(_appLayout.ItemTags, name, tags);
                if (changed)
                {
                    changedCount++;
                }
            }
            if (changedCount > 0)
            {
                SaveLayout();
            }

            string formatted = string.Join("、", tags);
            StatusText.Text = changedCount == 0
                ? remove
                    ? $"所选 {selectedNames.Count} 项都不包含标签：{formatted}"
                    : $"所选 {selectedNames.Count} 项都已包含标签：{formatted}"
                : remove
                    ? $"已从所选项目移除标签：{formatted}；实际更新 {changedCount}/{selectedNames.Count} 项"
                    : $"已为所选项目添加标签：{formatted}；实际更新 {changedCount}/{selectedNames.Count} 项";
        }

        private static void ConfigureTagEditorValidation(SimpleInputDialog dialog) =>
            dialog.ConfigureValidation(
                text => ItemTagPolicy.TryParseEditorText(text, out _, out _),
                "请输入有效标签；含分隔符时请补全英文双引号，内部双引号写成两个。");

        private static string GetIconDisplayName(FrameworkElement element) =>
            element.Tag is IconTag tag ? tag.DisplayName : string.Empty;

        private void ToggleItemSelection(string displayName)
        {
            if (string.IsNullOrWhiteSpace(displayName))
            {
                return;
            }

            if (!_selectedItemNames.Add(displayName))
            {
                _selectedItemNames.Remove(displayName);
            }

            RefreshItemSelectionVisuals();
            StatusText.Text = _selectedItemNames.Count == 0
                ? "已清除选择"
                : $"已选择 {_selectedItemNames.Count} 项；右键可批量操作，Esc 清除选择";
        }

        private void SelectSingleItem(FrameworkElement element)
        {
            string displayName = GetIconDisplayName(element);
            if (string.IsNullOrWhiteSpace(displayName))
            {
                return;
            }

            ReplaceSelectionWithSingleItem(_selectedItemNames, displayName);
            _groupRangeSelectionAnchor = element.Tag is IconTag { Group: not null } tag
                ? new GroupRangeSelectionAnchor(tag.Group.Id, displayName)
                : null;
            RefreshItemSelectionVisuals();
            StatusText.Text = $"已选择“{displayName}”；Ctrl+单击可多选，右键可操作";
        }

        internal static bool ShouldBeginSingleItemSelection(
            ModifierKeys modifiers,
            int clickCount) =>
            modifiers == ModifierKeys.None && clickCount == 1;

        internal static bool ReplaceSelectionWithSingleItem(
            ISet<string> selectedItemNames,
            string displayName)
        {
            ArgumentNullException.ThrowIfNull(selectedItemNames);
            if (string.IsNullOrWhiteSpace(displayName) ||
                (selectedItemNames.Count == 1 && selectedItemNames.Contains(displayName)))
            {
                return false;
            }

            selectedItemNames.Clear();
            selectedItemNames.Add(displayName);
            return true;
        }

        private void ToggleGroupItemSelection(GroupInfo group)
        {
            GroupItemSelectionPlan plan = GroupItemSelectionPolicy.CreatePlan(
                group.ItemNames,
                _desktopItems.Keys,
                _selectedItemNames);
            if (plan.ItemCount == 0)
            {
                StatusText.Text = $"“{group.Name}”中没有可选择的桌面项目";
                return;
            }

            _ = GroupItemSelectionPolicy.Apply(_selectedItemNames, plan);
            RefreshItemSelectionVisuals();
            string currentSelection = _selectedItemNames.Count == 0
                ? "当前没有选择"
                : $"当前共选择 {_selectedItemNames.Count} 项";
            StatusText.Text = plan.Select
                ? $"已选择“{group.Name}”中的 {plan.ItemCount} 项；{currentSelection}"
                : $"已取消选择“{group.Name}”中的 {plan.ItemCount} 项；{currentSelection}";
        }

        private void ApplyGroupedRangeSelection(FrameworkElement endpointElement)
        {
            if (endpointElement.Tag is not IconTag { Group: not null } tag)
            {
                return;
            }

            GroupInfo? currentGroup = _appLayout.Groups.FirstOrDefault(group =>
                group.Id.Equals(tag.Group.Id, StringComparison.OrdinalIgnoreCase));
            if (currentGroup == null)
            {
                return;
            }

            IReadOnlyList<string> orderedNames =
                _groupItemPanels.TryGetValue(currentGroup.Id, out VirtualizingGroupPanel? panel)
                    ? panel.GetItemNamesSnapshot()
                        .Where(_desktopItems.ContainsKey)
                        .ToList()
                    : GetSortedGroupItemNames(currentGroup, _desktopItems).ToList();
            GroupRangeSelectionPlan plan = GroupRangeSelectionPolicy.CreatePlan(
                currentGroup.Id,
                orderedNames,
                _selectedItemNames,
                _groupRangeSelectionAnchor,
                tag.DisplayName);
            if (plan.ItemCount == 0)
            {
                return;
            }

            int changedCount = GroupRangeSelectionPolicy.Apply(_selectedItemNames, plan);
            if (!plan.UsedAnchor)
            {
                _groupRangeSelectionAnchor = new GroupRangeSelectionAnchor(
                    currentGroup.Id,
                    plan.ItemNames[0]);
            }

            RefreshItemSelectionVisuals();
            StatusText.Text = plan.UsedAnchor
                ? $"已按“{currentGroup.Name}”当前顺序连续选择 {plan.ItemCount} 项；新增 {changedCount} 项，当前共选择 {_selectedItemNames.Count} 项"
                : $"已选择“{plan.ItemNames[0]}”作为“{currentGroup.Name}”的连续选择起点；当前共选择 {_selectedItemNames.Count} 项";
        }

        private void ClearItemSelection()
        {
            _groupRangeSelectionAnchor = null;
            if (_selectedItemNames.Count == 0)
            {
                return;
            }

            _selectedItemNames.Clear();
            RefreshItemSelectionVisuals();
            StatusText.Text = "已清除选择";
        }

        private void RefreshItemSelectionVisuals()
        {
            foreach ((string name, FrameworkElement visual) in _allIconVisuals)
            {
                ApplyIconSelectionVisual(name, visual, visual.IsMouseOver);
            }
        }

        private void ApplyIconSelectionVisual(string displayName, FrameworkElement visual, bool isMouseOver)
        {
            if (visual is not Border border)
            {
                return;
            }

            bool selected = _selectedItemNames.Contains(displayName);
            bool isGroupedIcon = border.Tag is IconTag { Group: not null };
            border.Background = selected
                ? SelectedIconBackgroundBrush
                : isMouseOver
                    ? isGroupedIcon ? WarmPaperTheme.WarmHoverBrush : IconHoverBrush
                    : MediaBrushes.Transparent;
            border.BorderBrush = selected ? SelectedIconBorderBrush : MediaBrushes.Transparent;
            border.BorderThickness = selected ? new Thickness(1.5) : new Thickness(0);
        }

        private bool HandleControlClickSelection(FrameworkElement element, MouseButtonEventArgs e)
        {
            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || e.ClickCount != 1)
            {
                return false;
            }

            string name = GetIconDisplayName(element);
            ToggleItemSelection(name);
            _groupRangeSelectionAnchor = element.Tag is IconTag { Group: not null } tag &&
                _selectedItemNames.Contains(name)
                    ? new GroupRangeSelectionAnchor(tag.Group.Id, name)
                    : null;
            ClearPendingIconDrag();
            e.Handled = true;
            return true;
        }

        private void RemoveSelectedItemsFromGroups()
        {
            if (_selectedItemNames.Count == 0)
            {
                return;
            }

            bool hasPendingPhysicalItem = _selectedItemNames.Any(name =>
                _desktopItems.TryGetValue(name, out string? location) &&
                !ShellItemLocation.TryDecode(location, out _, out _) &&
                IsFileOperationPending(location));
            if (hasPendingPhysicalItem)
            {
                StatusText.Text = "所选项目中有真实文件操作正在进行，暂不能修改分类";
                return;
            }

            var removalRequests = new List<(string Name, GroupInfo Group, IconPosition Requested)>();
            foreach (string name in _selectedItemNames.OrderBy(
                         value => value,
                         StringComparer.CurrentCultureIgnoreCase))
            {
                GroupInfo? group = _appLayout.Groups.FirstOrDefault(candidate =>
                    candidate.ItemNames.Contains(name, StringComparer.OrdinalIgnoreCase));
                if (group == null)
                {
                    continue;
                }

                var position = new IconPosition
                {
                    X = group.X + group.Width + 12,
                    Y = group.Y + removalRequests.Count * IconCellHeight
                };
                removalRequests.Add((name, group, position));
            }

            if (removalRequests.Count == 0)
            {
                StatusText.Text = "所选项目不在分类框中";
                return;
            }

            var movingNames = new HashSet<string>(
                removalRequests.Select(request => request.Name),
                StringComparer.OrdinalIgnoreCase);
            Dictionary<string, Rect> groupBoundsAfterRemoval =
                BuildGroupBoundsAfterRemovingItems(movingNames);
            Dictionary<string, IconPosition>? plan;
            if (_appLayout.SnapToGrid)
            {
                List<(string Name, IconPosition Requested)> alignedRequests = removalRequests
                    .Select(request =>
                    {
                        IconPosition requested = ClonePosition(request.Requested);
                        ClampIconPosition(requested);
                        return (request.Name, requested);
                    })
                    .ToList();
                plan = TryPlanAlignedIconPositions(
                    alignedRequests,
                    GetOccupiedFreeGridCells(movingNames),
                    groupBoundsOverrides: groupBoundsAfterRemoval);
            }
            else
            {
                plan = TryPlanFreeIconPositions(
                    removalRequests.Select(request => (request.Name, request.Requested)),
                    movingNames,
                    groupBoundsAfterRemoval);
            }

            if (plan == null || plan.Count != removalRequests.Count)
            {
                StatusText.Text = _appLayout.SnapToGrid
                    ? "没有足够的可用网格，所选项目仍保留在原分类框中"
                    : "没有足够的可用位置，所选项目仍保留在原分类框中";
                return;
            }

            Dictionary<string, IconPosition> plannedPositions = plan;

            long movedUtcTicks = DateTime.UtcNow.Ticks;
            foreach ((string name, GroupInfo group, _) in removalRequests)
            {
                group.ItemNames.RemoveAll(item => item.Equals(name, StringComparison.OrdinalIgnoreCase));
                group.ManuallyAssignedItemNames.RemoveAll(item =>
                    item.Equals(name, StringComparison.OrdinalIgnoreCase));
                _appLayout.FreeIcons[name] = plannedPositions[name];
                _appLayout.ItemLastMovedUtcTicks[name] = movedUtcTicks;
                if (group.IsAutoCategory)
                {
                    _appLayout.AutoClassificationOriginalPositions.Remove(name);
                }
            }

            _selectedItemNames.Clear();
            SetSmartLayoutUndoSnapshot(null);
            RebuildDesktopIconsAndSaveLayout();
            StatusText.Text = $"已将 {removalRequests.Count} 个项目移出分类框";
        }

        private void MoveSelectedItemsToRecycleBin()
        {
            List<RecycleRequest> selected = _selectedItemNames
                .Where(name => _desktopItems.TryGetValue(name, out string? location) &&
                               !ShellItemLocation.TryDecode(location, out _, out _))
                .Select(name =>
                {
                    string path = _desktopItems[name];
                    return TryCaptureDisplayedItem(name, path, out string identity)
                        ? new RecycleRequest(name, path, identity)
                        : null;
                })
                .Where(request => request != null)
                .Select(request => request!)
                .ToList();
            int selectedPhysicalCount = _selectedItemNames.Count(name =>
                _desktopItems.TryGetValue(name, out string? location) &&
                !ShellItemLocation.TryDecode(location, out _, out _));
            if (selected.Count != selectedPhysicalCount)
            {
                StatusText.Text = "无法确认部分所选项目的身份，请刷新后重试";
                return;
            }

            if (selected.Count == 0)
            {
                return;
            }

            if (selected.Any(item => IsFileOperationPending(item.FullPath)))
            {
                StatusText.Text = "所选项目中已有文件操作正在进行";
                return;
            }

            MessageBoxResult result = MessageBox.Show(
                $"确定把所选 {selected.Count} 个真实桌面项目移到 Windows 回收站吗？\n\nShell 系统项目不会被删除；此操作通常可以从回收站恢复。",
                "批量删除到回收站",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);
            if (result != MessageBoxResult.Yes)
            {
                return;
            }

            QueueRecycleOperation(selected);
        }

        private static Color GetGroupAccentColor(GroupInfo group)
        {
            if (!group.IsAutoCategory)
            {
                return Color.FromRgb(121, 166, 214);
            }

            return group.AutoCategoryKey?.ToLowerInvariant() switch
            {
                "system-items" => Color.FromRgb(104, 178, 255),
                "shortcuts" => Color.FromRgb(77, 184, 255),
                "development-projects" => Color.FromRgb(92, 211, 160),
                "folders" => Color.FromRgb(244, 190, 74),
                "documents" => Color.FromRgb(94, 145, 255),
                "spreadsheets" => Color.FromRgb(61, 196, 130),
                "presentations" => Color.FromRgb(242, 132, 75),
                "images" => Color.FromRgb(221, 103, 211),
                "videos" => Color.FromRgb(151, 111, 242),
                "audio" => Color.FromRgb(61, 205, 215),
                "archives" => Color.FromRgb(234, 151, 71),
                "applications" => Color.FromRgb(77, 177, 240),
                "code" => Color.FromRgb(88, 210, 151),
                "data" => Color.FromRgb(83, 191, 184),
                "design" => Color.FromRgb(237, 106, 153),
                "ebooks" => Color.FromRgb(190, 139, 88),
                "fonts" => Color.FromRgb(155, 135, 232),
                "disk-images" => Color.FromRgb(126, 155, 188),
                _ => Color.FromRgb(118, 159, 207)
            };
        }

        private static Color WithAlpha(Color color, byte alpha) =>
            Color.FromArgb(alpha, color.R, color.G, color.B);

        private static Color BlendColor(Color first, Color second, double secondAmount)
        {
            double amount = Math.Clamp(secondAmount, 0, 1);
            byte Mix(byte a, byte b) => (byte)Math.Round(a + ((b - a) * amount));
            return Color.FromArgb(
                Mix(first.A, second.A),
                Mix(first.R, second.R),
                Mix(first.G, second.G),
                Mix(first.B, second.B));
        }

        private static LinearGradientBrush CreateFrozenGradientBrush(Color start, Color end)
        {
            var brush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1),
                GradientStops = new GradientStopCollection
                {
                    new GradientStop(start, 0),
                    new GradientStop(end, 1)
                }
            };
            brush.Freeze();
            return brush;
        }

    }
}
