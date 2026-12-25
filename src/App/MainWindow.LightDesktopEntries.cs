namespace DesktopOrganizer
{
    public partial class MainWindow
    {
        private static readonly Brush LightDesktopSurfaceBrush =
            CreateFrozenBrush(Color.FromArgb(248, 240, 246, 246));
        private ControlTemplate? _lightDesktopEntryButtonTemplate;
        private readonly Dictionary<string, Border> _lightDesktopEntries = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ToggleButton> _lightDesktopEntryButtons = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<FrameworkElement> _lightDesktopDecorations = new();
        private Border? _joinedLightDesktopProject;
        private Border? _lightDesktopSection;
        private ScrollViewer? _lightDesktopSectionScroll;
        private string? _lightDesktopDrawerId;
        private long _lightDesktopDrawerGeneration;

        private static ControlTemplate CreateLightDesktopEntryButtonTemplate()
        {
            var chrome = new FrameworkElementFactory(typeof(Border));
            chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            chrome.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            chrome.AppendChild(presenter);
            var template = new ControlTemplate(typeof(ToggleButton)) { VisualTree = chrome };
            template.Seal();
            return template;
        }

        private void RefreshLightDesktopEntries()
        {
            var previousEntries = new Dictionary<string, (Border Anchor, ToggleButton Button)>(StringComparer.OrdinalIgnoreCase);
            foreach ((string id, Border anchor) in _lightDesktopEntries)
            {
                // 只有拖拽提升的入口需要从画布收回。网格中的入口保留原父节点和布局。
                if (ReferenceEquals(VisualTreeHelper.GetParent(anchor), IconCanvas))
                    IconCanvas.Children.Remove(anchor);
                if (_lightDesktopEntryButtons.TryGetValue(id, out ToggleButton? button))
                    previousEntries[id] = (anchor, button);
            }
            _lightDesktopEntries.Clear();
            _lightDesktopEntryButtons.Clear();
            var entries = _appLayout.Groups.Where(IsLightDesktopEntry).ToList();
            if (!entries.Any(group => group.Id == _lightDesktopDrawerId))
                _lightDesktopDrawerId = null;
            foreach (GroupInfo group in entries)
            {
                if (!_groupPeekVisuals.TryGetValue(group.Id, out GroupPeekVisualRegistration? registration)) continue;
                // 内容或编辑模式变化会重建卡片菜单；其余直调只恢复拖拽，不修改内容。
                if (previousEntries.TryGetValue(group.Id, out var previous) &&
                    ReferenceEquals(previous.Anchor.Tag, group) &&
                    ReferenceEquals(previous.Anchor.ContextMenu, registration.HeaderMenu) &&
                    !ReferenceEquals(previous.Anchor, _draggedElement))
                {
                    previous.Button.IsChecked = _lightDesktopDrawerId == group.Id;
                    RegisterLightDesktopEntry(group, previous.Anchor, previous.Button);
                    continue;
                }
                var content = new Grid { Margin = new Thickness(10, 0, 9, 0) };
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var dot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3),
                    Background = CreateFrozenBrush(GetGroupAccentColor(group)), Margin = new Thickness(0, 0, 7, 0) };
                var title = new TextBlock { Text = group.Name, FontSize = 12, FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                Grid.SetColumn(title, 1);
                var count = new TextBlock { Text = group.ItemNames.Count.ToString(), FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 8, 0),
                    Foreground = WarmPaperTheme.SecondaryTextBrush };
                Grid.SetColumn(count, 2);
                var arrow = new TextBlock { Text = "›", FontSize = 17, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(arrow, 3);
                content.Children.Add(dot); content.Children.Add(title); content.Children.Add(count); content.Children.Add(arrow);
                var button = new ToggleButton { Content = content, Background = MediaBrushes.Transparent,
                    Foreground = WarmPaperTheme.PrimaryTextBrush, BorderThickness = new Thickness(0),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch, Cursor = Cursors.Hand,
                    IsChecked = _lightDesktopDrawerId == group.Id };
                button.Template = _lightDesktopEntryButtonTemplate ??= CreateLightDesktopEntryButtonTemplate();
                var hintHeader = new Grid();
                hintHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                hintHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var hintTitle = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold };
                var hintCount = new TextBlock { Margin = new Thickness(12, 0, 0, 0) };
                hintCount.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
                Grid.SetColumn(hintCount, 1);
                hintHeader.Children.Add(hintTitle);
                hintHeader.Children.Add(hintCount);
                var hintAction = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
                hintAction.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
                var hint = new StackPanel();
                hint.Children.Add(hintHeader);
                hint.Children.Add(hintAction);
                button.ToolTip = DesktopContextMenuAppearance.CreateToolTip(hint);
                void UpdateEntryHint()
                {
                    bool open = button.IsChecked == true;
                    hintTitle.Text = group.Name;
                    hintCount.Text = $"{group.ItemNames.Count} 项";
                    hintAction.Text = open ? "单击收起，也可按 Esc；右键打开分组菜单" : "单击展开；右键打开分组菜单";
                    System.Windows.Automation.AutomationProperties.SetName(button,
                        $"{group.Name}，{group.ItemNames.Count} 项，{(open ? "已展开" : "已收起")}");
                    System.Windows.Automation.AutomationProperties.SetHelpText(button, hintAction.Text);
                }
                void UpdateEntryAppearance()
                {
                    bool open = button.IsChecked == true;
                    button.Background = open ? WarmPaperTheme.SageSoftBrush :
                        button.IsMouseOver || button.IsKeyboardFocused ? WarmPaperTheme.WarmHoverBrush : MediaBrushes.Transparent;
                    arrow.Text = open ? "‹" : "›";
                }
                button.Checked += (_, _) =>
                {
                    if (_lightDesktopDrawerId != group.Id) OpenLightDesktopDrawer(group);
                    button.IsChecked = _lightDesktopDrawerId == group.Id;
                    UpdateEntryHint();
                    UpdateEntryAppearance();
                };
                button.Unchecked += (_, _) =>
                {
                    if (_lightDesktopDrawerId == group.Id) StopGroupPeek();
                    UpdateEntryHint();
                    UpdateEntryAppearance();
                };
                button.MouseEnter += (_, _) => UpdateEntryAppearance();
                button.MouseLeave += (_, _) => UpdateEntryAppearance();
                button.IsKeyboardFocusedChanged += (_, _) => UpdateEntryAppearance();
                button.ToolTipOpening += (_, _) => UpdateEntryHint();
                UpdateEntryHint();
                UpdateEntryAppearance();
                var anchor = new Border { Height = GroupHeaderHeight,
                    Child = button, Tag = group, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
                    BorderBrush = MediaBrushes.Transparent, Background = MediaBrushes.Transparent,
                    ContextMenu = registration.HeaderMenu };
                if (_appLayout.IsEditMode)
                {
                    var editGrid = new Grid();
                    editGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
                    editGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    var handle = new Border { Name = "LightDesktopEntryDragHandle", Tag = group,
                        Background = MediaBrushes.Transparent, Cursor = Cursors.SizeAll,
                        ToolTip = DesktopContextMenuAppearance.CreateToolTip("拖出其他分类可恢复独立分组"),
                        Child = new TextBlock { Text = "⠿", VerticalAlignment = VerticalAlignment.Center,
                            Foreground = WarmPaperTheme.SecondaryTextBrush } };
                    handle.PreviewMouseLeftButtonDown += GroupHeader_MouseLeftButtonDown;
                    handle.PreviewMouseMove += GroupHeader_MouseMove;
                    handle.PreviewMouseLeftButtonUp += GroupHeader_MouseLeftButtonUp;
                    handle.LostMouseCapture += GroupHeader_LostMouseCapture;
                    anchor.Child = null;
                    Grid.SetColumn(button, 1);
                    editGrid.Children.Add(handle); editGrid.Children.Add(button); anchor.Child = editGrid;
                }
                RegisterLightDesktopEntry(group, anchor, button);
            }
            RefreshLightDesktopSection();
            if (_lightDesktopDrawerId is string openId && _groupPeekVisuals.ContainsKey(openId))
            {
                _activeGroupPeekId = openId;
                ApplyGroupPeekVisualState(openId);
            }
        }

        private void RegisterLightDesktopEntry(GroupInfo group, Border anchor, ToggleButton button)
        {
            // 拖拽提升和投放预览会临时改变入口外观；网格负责最终宽度与边距。
            anchor.Background = MediaBrushes.Transparent;
            anchor.BorderBrush = MediaBrushes.Transparent;
            anchor.BorderThickness = new Thickness(1);
            _lightDesktopEntries[group.Id] = anchor;
            _lightDesktopEntryButtons[group.Id] = button;
            Canvas.SetLeft(anchor, group.X); Canvas.SetTop(anchor, group.Y);
            Panel.SetZIndex(anchor, GroupNormalZIndex);
        }

        private bool HasSameLightDesktopEntries(List<GroupInfo> entries)
        {
            if (_lightDesktopSectionScroll?.Content is not Grid items || items.Children.Count != entries.Count)
                return false;
            for (int i = 0; i < entries.Count; i++)
                if (!_lightDesktopEntries.TryGetValue(entries[i].Id, out Border? anchor) ||
                    !ReferenceEquals(items.Children[i], anchor) || ReferenceEquals(anchor, _draggedElement))
                    return false;
            return true;
        }

        private void RemoveLightDesktopSection()
        {
            _lightDesktopSectionScroll = null;
            _lightDesktopSection = null;
            if (_joinedLightDesktopProject != null)
            {
                _joinedLightDesktopProject.CornerRadius = new CornerRadius(11);
                _joinedLightDesktopProject = null;
            }
            foreach (FrameworkElement visual in _lightDesktopDecorations)
                IconCanvas.Children.Remove(visual);
            _lightDesktopDecorations.Clear();
        }

        private void RefreshLightDesktopSection()
        {
            var entries = GetOtherCategoryEntries();
            if (entries.Count == 0)
            {
                RemoveLightDesktopSection();
            }
            else
            {
                Point origin = GetOtherCategoryOrigin();
                double left = origin.X, top = origin.Y;
                double sectionTop = top - 24;
                double sectionWidth = LightDesktopLayoutPolicy.ColumnWidth;
                int rows = (entries.Count + 1) / 2;
                double rowHeight = GroupHeaderHeight + LightDesktopLayoutPolicy.EntryGap;
                Rect work = GetMonitorForItemRect(new Rect(left, sectionTop, sectionWidth, 24)).WorkArea;
                // 贴底入口为最后一行与圆角留出空间；只调整显示位置，不改持久化锚点。
                double bottomShift = Math.Max(0, top + rowHeight + 8 - work.Bottom);
                top -= bottomShift;
                sectionTop -= bottomShift;
                double viewportHeight = Math.Min(LightDesktopLayoutPolicy.EntryVisibleRows * rowHeight,
                    Math.Max(rowHeight, work.Bottom - top - 8));
                Thickness sectionBorder = new(0);
                Brush? sectionBorderBrush = null;
                GroupInfo? project = _appLayout.Groups.FirstOrDefault(group =>
                    group.DesktopRole == DesktopZoneRole.Projects && !group.IsCollapsed && !group.IsSizeLocked &&
                    !(_groupDragMoved && _draggedGroup == group) &&
                    Math.Abs(group.X - left) < 0.5 && Math.Abs(group.Width - sectionWidth) < 0.5 &&
                    Math.Abs(group.Y + group.Height - sectionTop) < 0.5);
                Border? joinedProject = null;
                if (project != null && _groupPeekVisuals.TryGetValue(project.Id, out GroupPeekVisualRegistration? registration))
                {
                    joinedProject = registration.Container;
                    // Outer 的固定尺寸外还有边框；只调整底板，保持图标和入口坐标不变。
                    Thickness border = registration.Container.BorderThickness;
                    sectionBorder = new Thickness(border.Left, 0, border.Right, border.Bottom);
                    sectionBorderBrush = registration.Container.BorderBrush;
                    // 底板略托入底部留白，避免缩放取整后透明边框透出壁纸。
                    sectionTop = project.Y + registration.Outer.Height;
                }
                // 常规刷新会摘掉画布上的底板。顺序和接缝不变时整块复用，保留滚动位置。
                if (_lightDesktopSection is { Child: Grid currentBody } current &&
                    ReferenceEquals(_joinedLightDesktopProject, joinedProject) &&
                    current.BorderThickness == sectionBorder && HasSameLightDesktopEntries(entries))
                {
                    Canvas.SetLeft(current, left);
                    Canvas.SetTop(current, sectionTop);
                    currentBody.RowDefinitions[0].Height = new GridLength(top - sectionTop);
                    _lightDesktopSectionScroll!.MaxHeight = viewportHeight;
                    if (VisualTreeHelper.GetParent(current) == null) IconCanvas.Children.Add(current);
                    return;
                }
                double scrollOffset = _lightDesktopSectionScroll?.VerticalOffset ?? 0;
                RemoveLightDesktopSection();
                _joinedLightDesktopProject = joinedProject;
                bool joined = joinedProject != null;
                if (joinedProject != null) joinedProject.CornerRadius = new CornerRadius(11, 11, 0, 0);
                var section = new Border { Width = sectionWidth,
                    Background = LightDesktopSurfaceBrush, Padding = new Thickness(0, 0, 0, 4),
                    BorderThickness = sectionBorder, BorderBrush = sectionBorderBrush,
                    CornerRadius = joined ? new CornerRadius(0, 0, 11, 11) : new CornerRadius(11),
                    ClipToBounds = true, SnapsToDevicePixels = true };
                if (joined)
                {
                    // ActualWidth 包含 DPI 取整后的边框，不能用两个名义上的 1 DIP 推算。
                    section.SetBinding(WidthProperty, new System.Windows.Data.Binding(nameof(ActualWidth))
                        { Source = _joinedLightDesktopProject });
                    section.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding(nameof(Border.BorderBrush))
                        { Source = _joinedLightDesktopProject });
                }
                var heading = new TextBlock { Text = "其他分类", FontSize = 10,
                    Foreground = WarmPaperTheme.SecondaryTextBrush,
                    Margin = new Thickness(11 - sectionBorder.Left, 5, 0, 0) };
                var body = new Grid();
                body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(top - sectionTop) });
                body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                body.Children.Add(heading);
                // 由行高自然测量内容，避免固定外框与边框在 DPI 取整后挤出不足 1 DIP 的假溢出。
                var items = new Grid();
                items.ColumnDefinitions.Add(new ColumnDefinition());
                items.ColumnDefinitions.Add(new ColumnDefinition());
                for (int row = 0; row < rows; row++)
                    items.RowDefinitions.Add(new RowDefinition { Height = new GridLength(rowHeight) });
                for (int index = 0; index < entries.Count; index++)
                {
                    if (!_lightDesktopEntries.TryGetValue(entries[index].Id, out Border? anchor) ||
                        ReferenceEquals(anchor, _draggedElement)) continue;
                    (VisualTreeHelper.GetParent(anchor) as Panel)?.Children.Remove(anchor);
                    anchor.Width = double.NaN;
                    anchor.VerticalAlignment = VerticalAlignment.Top;
                    anchor.Margin = new Thickness(index % 2 == 0 ? 0 : LightDesktopLayoutPolicy.EntryGap / 2,
                        0, index % 2 == 0 ? LightDesktopLayoutPolicy.EntryGap / 2 : 0, 0);
                    Grid.SetColumn(anchor, index % 2); Grid.SetRow(anchor, index / 2);
                    items.Children.Add(anchor);
                }
                var scroll = new ScrollViewer { Content = items, CanContentScroll = false, MaxHeight = viewportHeight,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    PanningMode = PanningMode.VerticalOnly, ClipToBounds = true, Focusable = false,
                    Style = TryFindResource("GroupScrollViewerStyle") as Style };
                Grid.SetRow(scroll, 1); body.Children.Add(scroll);
                section.Child = body;
                Canvas.SetLeft(section, left); Canvas.SetTop(section, sectionTop);
                Panel.SetZIndex(section, GroupNormalZIndex);
                _lightDesktopDecorations.Add(section);
                IconCanvas.Children.Add(section);
                _lightDesktopSection = section;
                _lightDesktopSectionScroll = scroll;
                scroll.ScrollChanged += (_, _) =>
                {
                    if (ReferenceEquals(scroll, _lightDesktopSectionScroll) && _lightDesktopDrawerId is string id &&
                        _groupPeekVisuals.TryGetValue(id, out GroupPeekVisualRegistration? openDrawer))
                        ApplyLightDesktopDrawerPresentation(openDrawer, true);
                };
                scroll.ScrollToVerticalOffset(scrollOffset);
            }
        }

        private void ToggleLightDesktopDrawer(GroupInfo group)
        {
            if (_lightDesktopDrawerId == group.Id) StopGroupPeek();
            else OpenLightDesktopDrawer(group);
        }

        private void OpenLightDesktopDrawer(GroupInfo group)
        {
            StopGroupPeek();
            if (_organizerPaused || !_groupPeekVisuals.ContainsKey(group.Id)) return;
            if (_lightDesktopSectionScroll is ScrollViewer scroll)
            {
                int index = GetOtherCategoryEntries().IndexOf(group);
                double rowTop = index / 2 * (GroupHeaderHeight + LightDesktopLayoutPolicy.EntryGap);
                if (index >= 0 && (scroll.ViewportHeight <= 0 || rowTop < scroll.VerticalOffset ||
                    rowTop + GroupHeaderHeight > scroll.VerticalOffset + scroll.ViewportHeight))
                    scroll.ScrollToVerticalOffset(rowTop);
            }
            _lightDesktopDrawerId = group.Id;
            _lightDesktopDrawerGeneration++;
            _activeGroupPeekId = group.Id;
            ApplyGroupPeekVisualState(group.Id);
            StatusText.Text = $"已展开“{group.Name}”；入口位置不变，点击入口或按 Esc 关闭";
        }

        private void ApplyLightDesktopDrawerPresentation(GroupPeekVisualRegistration registration, bool isOpen)
        {
            GroupInfo group = registration.Group;
            if (_lightDesktopEntryButtons.TryGetValue(group.Id, out ToggleButton? button))
                // 重建期间卡片会短暂隐藏，入口仍应遵循抽屉状态，不能反向关闭抽屉。
                button.IsChecked = _lightDesktopDrawerId == group.Id;
            registration.Container.Visibility = isOpen ? Visibility.Visible : Visibility.Collapsed;
            if (!isOpen) return;
            Rect work = GetMonitorForItemRect(GetGroupBounds(group)).WorkArea;
            int rows = Math.Clamp((int)Math.Ceiling(registration.ItemsPanel.ItemCount /
                (double)GetDesiredGroupColumnCount(group)), 1, LightDesktopLayoutPolicy.Rows(DesktopZoneRole.Other));
            Thickness margin = registration.ItemsPanel.Margin;
            Thickness padding = registration.ItemsPanel.ScrollOwner?.Padding ?? new Thickness(0);
            // 分别向上取整各层留白，保证分数缩放下整行内容也不会产生细小溢出。
            double scale = VisualTreeHelper.GetDpi(registration.Container).DpiScaleY;
            double PixelCeiling(double value) => Math.Ceiling(value * scale) / scale;
            double contentHeight = PixelCeiling(GroupHeaderHeight) + PixelCeiling(rows * GetGroupedIconRowHeight()) +
                PixelCeiling(margin.Top) + PixelCeiling(margin.Bottom) + PixelCeiling(padding.Top) + PixelCeiling(padding.Bottom);
            // 抽屉尺寸只影响当前显示，保留独立分组的宽高和入口位置。
            double height = Math.Min(contentHeight, work.Height - 16);
            double right = _appLayout.Groups.Where(candidate => candidate.DesktopRole != DesktopZoneRole.None &&
                work.Contains(new Point(candidate.X, candidate.Y))).Max(candidate => GetGroupBounds(candidate).Right);
            double x = Math.Clamp(right + 12, work.Left + 8, Math.Max(work.Left + 8, work.Right - group.Width - 8));
            double anchorY = _lightDesktopEntries.TryGetValue(group.Id, out Border? entry) &&
                TryGetElementBoundsOnCanvas(entry, out Rect entryBounds) ? entryBounds.Top : group.Y;
            double y = Math.Clamp(anchorY, work.Top + 8, Math.Max(work.Top + 8, work.Bottom - height - 8));
            registration.Outer.Width = group.Width;
            registration.Outer.Height = height;
            registration.Body.Visibility = Visibility.Visible;
            registration.Header.CornerRadius = new CornerRadius(11, 11, 0, 0);
            registration.Container.Background = LightDesktopSurfaceBrush;
            Canvas.SetLeft(registration.Container, x);
            Canvas.SetTop(registration.Container, y);
            Panel.SetZIndex(registration.Container, GroupPeekZIndex);
        }

        private void DismissLightDesktopDrawerFromPointer(DependencyObject? source)
        {
            if (_lightDesktopDrawerId is not string id || source == null) return;
            if (_groupPeekVisuals.TryGetValue(id, out GroupPeekVisualRegistration? registration) &&
                IsDescendantOf(source, registration.Container)) return;
            if (_lightDesktopEntries.TryGetValue(id, out Border? anchor) && IsDescendantOf(source, anchor)) return;
            StopGroupPeek();
        }

        private void DismissLightDesktopDrawerFromNativePointer(IntPtr clickedWindow)
        {
            if (_lightDesktopDrawerId is not string id || clickedWindow == _hwndSource?.Handle ||
                _groupPeekChildMenuGroupId != null) return;
            if (_groupPeekVisuals.TryGetValue(id, out GroupPeekVisualRegistration? registration) &&
                IsGroupMenuWindow(registration.HeaderMenu, clickedWindow,
                    visual => (PresentationSource.FromVisual(visual) as HwndSource)?.Handle ?? IntPtr.Zero)) return;
            long generation = _lightDesktopDrawerGeneration;
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (!_isClosing && _lightDesktopDrawerId == id && generation == _lightDesktopDrawerGeneration)
                    StopGroupPeek();
            }));
        }
    }
}
