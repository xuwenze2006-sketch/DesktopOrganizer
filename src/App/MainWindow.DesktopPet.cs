namespace DesktopOrganizer
{
    public partial class MainWindow
    {
        private bool _isDesktopPetDragging;
        private bool _desktopPetDragMoved;
        private bool _desktopPetDragCharacter;
        private bool _desktopPetPressDuringHighFive;
        private Point _desktopPetDragStartMouse;
        private Point _desktopPetDragStartPosition;
        private bool _alternateTouchReply;

        private void InitializeDesktopPet()
        {
            DesktopPet.RealtimeStatus += message => _diagnostics.Log(message);
            DesktopPet.SpeechAnchorChanged += RepositionPetSpeech;
            DesktopPet.SetCharacter(_appLayout.DesktopPet.CharacterId);
            ApplyDesktopPetComposition();
            DesktopPet.SetSceneEnabled(_appLayout.DesktopPet.ShowScene);
            UpdateDesktopPetDescription();
            DesktopPetToggle.IsChecked = _appLayout.DesktopPet.IsVisible;
            ApplyDesktopPetPosition();
            UpdateDesktopPetVisibility();
        }

        private void DesktopPetToggle_Click(object sender, RoutedEventArgs e)
        {
            DesktopPetToggle.IsChecked = _appLayout.DesktopPet.IsVisible;
            DesktopPetPicker_Click(sender, e);
        }

        private void DesktopPetPicker_Click(object sender, RoutedEventArgs e)
        {
            var picker = new DesktopPetPicker(_appLayout.DesktopPet.CharacterId,
                _appLayout.DesktopPet.IsVisible, _appLayout.DesktopPet.ShowScene, _appLayout.DesktopPet, CurrentPetPersonality);
            var dialog = new Window { Title = "桌宠作坊", Content = picker, Width = Math.Min(920, SystemParameters.WorkArea.Width), Height = Math.Min(730, SystemParameters.WorkArea.Height),
                MinWidth = 410, MinHeight = 360, MaxHeight = Math.Max(360, SystemParameters.WorkArea.Height),
                WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = new SolidColorBrush(Color.FromRgb(250, 248, 243)) };
            if (!_isAttachedToDesktop) dialog.Owner = this;
            picker.ApplyRequested += () =>
            {
                if (!picker.TryApplyPersonality(_studySettings)) return;
                bool wasReading = _appLayout.DesktopPet.ReadRepliesAloud;
                picker.CopyCompositionTo(_appLayout.DesktopPet);
                if (picker.HasAppearanceChanges)
                    ApplyDesktopPetSelection(picker.SelectedCharacterId, picker.ShowOnDesktop, picker.SceneSelected);
                else if (wasReading != _appLayout.DesktopPet.ReadRepliesAloud)
                    SaveLayout();
                dialog.Close();
            };
            picker.CancelRequested += () => dialog.Close();
            picker.LibraryChanged += UpdateDesktopPetDescription;
            dialog.Closing += (_, _) => picker.CancelImport();
            // 模态作坊期间聊天窗仍可见，迟到的在线回复也不能与试听重叠。
            var chat = _studyChat;
            chat?.SetReplyVoice(false);
            try { dialog.ShowDialog(); }
            finally
            {
                if (chat != null && ReferenceEquals(chat, _studyChat))
                    chat.SetReplyVoice(_appLayout.DesktopPet.ReadRepliesAloud);
            }
        }

        private void ApplyDesktopPetSelection(string id, bool visible, bool scene)
        {
            _studyChat?.ResetGestures();
            _studyChat?.InterruptReplyVoice();
            PetSpeech.Dismiss();
            CompleteDesktopPetDrag(commit: false);
            Point characterPosition = GetDesktopPetPosition() +
                DesktopPetWidget.GetCharacterOffset(DesktopPet.CharacterId, DesktopPet.SceneEnabled, DesktopPet.SceneId);
            string normalized = DesktopPetWidget.NormalizeCharacterId(id);
            _appLayout.DesktopPet.CharacterId = normalized;
            _appLayout.DesktopPet.ShowScene = scene;
            _appLayout.DesktopPet.IsVisible = visible;
            DesktopPet.SetCharacter(normalized);
            ApplyDesktopPetComposition();
            DesktopPet.SetSceneEnabled(scene);
            Vector offset = DesktopPetWidget.GetCharacterOffset(normalized, scene, DesktopPet.SceneId);
            SetDesktopPetPosition(characterPosition.X - offset.X, characterPosition.Y - offset.Y, updateLayout: true);
            DesktopPetToggle.IsChecked = visible;
            UpdateDesktopPetDescription();
            UpdateDesktopPetVisibility();
            SaveLayout();
            StatusText.Text = "已选择" + DesktopPetName + (!visible ? "；当前隐藏，可在“选择桌宠”中开启"
                : _organizerPaused ? "；继续整理后显示" : _isSafeModeActive ? "；关闭安全模式后显示" : "；轻点互动，拖动换位置");
        }

        private void HideDesktopPet_Click(object sender, RoutedEventArgs e) => SetDesktopPetVisible(false);

        private void ApplyDesktopPetComposition()
        {
            var pet = _appLayout.DesktopPet;
            DesktopPet.SetComposition(pet.SceneId, pet.CharacterScale, pet.CharacterShiftX, pet.CharacterShiftY);
        }
        private string DesktopPetSceneName => DesktopPetScene.Scenes.First(s => s.Id == DesktopPet.SceneId).Name;

        private string DesktopPetName => DesktopPetCatalog.Find(DesktopPet.CharacterId).Name;

        private void UpdateDesktopPetDescription()
        {
            System.Windows.Automation.AutomationProperties.SetName(DesktopPet, "桌面宠物 · " + DesktopPetName);
        }

        private void DesktopPetCharacter_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem { Tag: string id }) SetDesktopPetCharacter(id);
        }

        private void DesktopPetScene_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem item) SetDesktopPetScene(item.IsChecked);
        }

        private void SetDesktopPetScene(bool enabled)
        {
            if (_appLayout.DesktopPet.ShowScene == enabled) return;
            CompleteDesktopPetDrag(commit: false);
            Point characterPosition = GetDesktopPetPosition() +
                DesktopPetWidget.GetCharacterOffset(DesktopPet.CharacterId, DesktopPet.SceneEnabled, DesktopPet.SceneId);
            _appLayout.DesktopPet.ShowScene = enabled;
            DesktopPet.SetSceneEnabled(enabled);
            Vector offset = DesktopPetWidget.GetCharacterOffset(DesktopPet.CharacterId, enabled, DesktopPet.SceneId);
            SetDesktopPetPosition(characterPosition.X - offset.X, characterPosition.Y - offset.Y, updateLayout: true);
            UpdateDesktopPetDescription();
            SaveLayout();
            StatusText.Text = enabled ? "已开启" + DesktopPetSceneName + "；拖动场景换位置，轻点角色互动"
                : "已关闭配套背景，保留桌面伙伴";
        }

        private void SetDesktopPetCharacter(string id)
        {
            string normalized = DesktopPetWidget.NormalizeCharacterId(id);
            if (_appLayout.DesktopPet.CharacterId == normalized) return;
            _studyChat?.ResetGestures();
            _studyChat?.InterruptReplyVoice();
            PetSpeech.Dismiss();
            CompleteDesktopPetDrag(commit: false);
            _appLayout.DesktopPet.CharacterId = normalized;
            DesktopPet.SetCharacter(normalized);
            if (normalized is "pink-haired" or DesktopPetCatalog.SunsetDuoId)
            {
                _appLayout.DesktopPet.ShowScene = true;
                DesktopPet.SetSceneEnabled(true);
            }
            ApplyDesktopPetPosition();
            UpdateDesktopPetDescription();
            UpdateDesktopPetVisibility();
            SaveLayout();
            StatusText.Text = "已选择" + DesktopPetName + (_appLayout.DesktopPet.IsVisible
                ? "；轻点互动，右键查看动作和素材来源"
                : "；在“选择桌宠”中勾选“显示在桌面”即可显示");
        }

        private ContextMenu CreateDesktopPetMenu()
        {
            var menu = DesktopContextMenuAppearance.CreateMenu();
            TrackGroupContextMenu(menu);

            menu.Items.Add(Command("打开今日学习计划", "\uE787", OpenTodayPlanFromPet_Click));
            menu.Items.Add(Command("和我聊聊…", "\uE8BD", StudyPetChat_Click));
            var actions = DesktopContextMenuAppearance.CreateItem("互动动作", "\uE76E");
            var touch = Command("摸摸头", "\uE815", DesktopPetTouch_Click, "action");
            var look = Command("相视一笑", "\uE899", DesktopPetLook_Click, "duo-action");
            var sway = Command("牵手轻摆", "\uE815", DesktopPetSway_Click, "duo-action");
            actions.Items.Add(touch);
            actions.Items.Add(Command("打个招呼", "\uE76E", DesktopPetWave_Click, "action"));
            actions.Items.Add(look);
            actions.Items.Add(sway);
            actions.Items.Add(Command("休息", "\uE708", DesktopPetRest_Click, "action"));
            actions.Items.Add(Command("唤醒", "\uE706", DesktopPetWake_Click, "action"));
            menu.Items.Add(actions);
            menu.Items.Add(new Separator());

            menu.Items.Add(Command("选择桌宠…", "\uE8B9", DesktopPetPicker_Click));
            var characters = DesktopContextMenuAppearance.CreateItem("角色与场景", "\uE716");
            var characterChoices = new List<MenuItem>();
            foreach (var character in DesktopPetCatalog.BuiltInCharacters)
            {
                var item = new MenuItem { Header = character.Name, Tag = character.Id, IsCheckable = true };
                item.Click += DesktopPetCharacter_Click;
                characterChoices.Add(item);
                characters.Items.Add(item);
            }
            var scene = new MenuItem { Header = "场景", Tag = "scene", IsCheckable = true };
            scene.Click += DesktopPetScene_Click;
            characters.Items.Add(new Separator());
            characters.Items.Add(scene);
            menu.Items.Add(characters);
            menu.Items.Add(Command("性格设定…", "\uE713", PetPersonalitySettings_Click));
            menu.Items.Add(new Separator());
            menu.Items.Add(Command("VPet 素材来源与授权…", "\uE946", DesktopPetSource_Click));
            menu.Items.Add(Command("隐藏宠物", "\uE890", HideDesktopPet_Click));

            menu.Opened += (_, _) =>
            {
                foreach (var item in characterChoices)
                {
                    string id = (string)item.Tag;
                    item.Header = DesktopPetCatalog.Find(id).Name;
                    item.IsChecked = id == _appLayout.DesktopPet.CharacterId;
                    item.Visibility = DesktopPetLibrary.Shared.IsRemoved(id) ? Visibility.Collapsed : Visibility.Visible;
                }
                scene.Header = DesktopPetSceneName;
                scene.IsChecked = _appLayout.DesktopPet.ShowScene;
                bool canInteract = DesktopPet.IsVisible && !_isDesktopPetDragging;
                actions.IsEnabled = canInteract;
                foreach (MenuItem item in actions.Items) item.IsEnabled = canInteract;
                bool duo = DesktopPet.CharacterId == DesktopPetCatalog.SunsetDuoId;
                touch.Header = duo ? "轻点回应" : "摸摸头";
                look.Visibility = sway.Visibility = duo ? Visibility.Visible : Visibility.Collapsed;
            };
            return menu;

            static MenuItem Command(string title, string glyph, RoutedEventHandler click, string? tag = null)
            {
                var item = DesktopContextMenuAppearance.CreateItem(title, glyph);
                item.Tag = tag;
                item.Click += click;
                return item;
            }
        }

        private void TouchDesktopPet(bool openInput = false)
        {
            string reply = CurrentPetPersonality.Touch(_focusCountdown.State, _focusCountdown.IsBreak,
                _focusCountdown.DisplayTime, _studyDay.Next?.Title, _alternateTouchReply);
            _alternateTouchReply = !_alternateTouchReply;
            DesktopPet.ReactToTouch();
            if (openInput) OpenPetChat(bubble: true, _studyChat is null ? reply : null);
            else ShowPetSpeech(reply);
        }

        private void DesktopPetTouch_Click(object sender, RoutedEventArgs e) => TouchDesktopPet();
        private void DesktopPetWave_Click(object sender, RoutedEventArgs e)
        {
            DesktopPet.Wave();
            ShowPetSpeech(CurrentPetPersonality.Greeting());
        }

        private void DesktopPetLook_Click(object sender, RoutedEventArgs e)
        {
            DesktopPet.LookAtPartner();
            ShowPetSpeech(CurrentPetPersonality.LookAtPartner());
        }

        private void DesktopPetSway_Click(object sender, RoutedEventArgs e)
        {
            DesktopPet.SwayHands();
            ShowPetSpeech(CurrentPetPersonality.Sway());
        }

        private void DesktopPetRest_Click(object sender, RoutedEventArgs e)
        {
            DesktopPet.Rest();
            ShowPetSpeech(CurrentPetPersonality.Goodnight());
        }

        private void DesktopPetWake_Click(object sender, RoutedEventArgs e)
        {
            DesktopPet.WakeUp();
            ShowPetSpeech(CurrentPetPersonality.Wake());
        }

        private Rect GetPetCharacterOnDesktop(Rect bounds)
        {
            var position = GetDesktopPetPosition();
            bounds.Offset(position.X, position.Y);
            return bounds;
        }

        private void ShowPetSpeech(string text)
        {
            if (_isClosing || !DesktopPet.IsVisible || _isDesktopPetDragging ||
                _studyChat is { IsBubbleMode: true, IsVisible: true }) return;
            var character = GetPetCharacterOnDesktop(DesktopPet.SpeechAnchorBounds);
            PetSpeech.Present(text, character, _desktopGeometry.FindMonitorForRect(character).WorkArea);
        }

        private void DesktopPet_SizeChanged(object sender, SizeChangedEventArgs e) => RepositionPetSpeech();

        private void RepositionPetSpeech()
        {
            if (_studyChat is { IsBubbleMode: true, IsVisible: true } chat)
                PlacePetChatBubble(chat);
            if (PetSpeech?.Visibility != Visibility.Visible) return;
            var character = GetPetCharacterOnDesktop(DesktopPet.SpeechAnchorBounds);
            PetSpeech.Reposition(character, _desktopGeometry.FindMonitorForRect(character).WorkArea);
        }

        private void DesktopPetSource_Click(object sender, RoutedEventArgs e)
        {
            using Stream stream = VPetAnimation.OpenResource("ThirdParty/VPet-ANIMATION-LICENSE.txt");
            using var reader = new StreamReader(stream);
            var panel = new DockPanel { Margin = new Thickness(20) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var source = new Button { Content = "访问 VPet 来源项目", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 12, 10, 0) };
            var close = new Button { Content = "关闭", IsCancel = true, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 12, 0, 0) };
            source.Click += (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo("https://github.com/LorisYounger/VPet") { UseShellExecute = true }); }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                { MessageBox.Show("无法打开浏览器。可复制来源地址：https://github.com/LorisYounger/VPet", "素材来源"); }
            };
            buttons.Children.Add(source);
            buttons.Children.Add(close);
            DockPanel.SetDock(buttons, Dock.Bottom);
            panel.Children.Add(buttons);
            panel.Children.Add(new TextBox { Text = reader.ReadToEnd(), IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, BorderThickness = new Thickness(0) });
            var dialog = new Window { Title = "萝莉斯 · VPet 动画来源与授权", Width = 580, Height = 520,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, Content = panel };
            if (!_isAttachedToDesktop) dialog.Owner = this;
            close.Click += (_, _) => dialog.Close();
            dialog.ShowDialog();
        }

        private void SetDesktopPetVisible(bool visible)
        {
            _appLayout.DesktopPet.IsVisible = visible;
            DesktopPetToggle.IsChecked = visible;
            ApplyDesktopPetPosition();
            UpdateDesktopPetVisibility();
            SaveLayout();
            StatusText.Text = DesktopPetName + (!visible ? "已隐藏，可在系统页重新开启"
                : _organizerPaused ? "已开启，继续整理后显示"
                : _isSafeModeActive ? "已开启，关闭安全模式后显示"
                : "已出现：轻点互动，拖动换位置");
        }

        private void UpdateDesktopPetVisibility()
        {
            bool visible = _appLayout.DesktopPet.IsVisible && !_organizerPaused && !_isSafeModeActive && !_isClosing;
            if (!visible)
            {
                _studyChat?.ResetGestures();
                _studyChat?.InterruptReplyVoice();
                PetSpeech.Dismiss();
                if (_studyChat is { IsBubbleMode: true, IsVisible: true } bubble) bubble.Hide();
                CompleteDesktopPetDrag(commit: false);
            }
            DesktopPet.SetActive(visible);
            DesktopPet.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (visible) DesktopPet.SetStudyPose(_focusCountdown.State, _focusCountdown.IsBreak);
        }

        private Point GetDesktopPetPosition() => new(DesktopPet.Margin.Left, DesktopPet.Margin.Top);

        private void ApplyDesktopPetPosition()
        {
            Rect primary = GetPrimaryWorkArea();
            SetDesktopPetPosition(
                _appLayout.DesktopPet.X ?? primary.Right - DesktopPet.Width - 32,
                _appLayout.DesktopPet.Y ?? primary.Bottom - DesktopPet.Height - 112,
                updateLayout: true);
        }

        private void SetDesktopPetPosition(double x, double y, bool updateLayout)
        {
            Point position = ClampRectToUsableDesktop(x, y, DesktopPet.Width, DesktopPet.Height);
            DesktopPet.Margin = new Thickness(position.X, position.Y, 0, 0);
            RepositionPetSpeech();
            if (updateLayout)
            {
                _appLayout.DesktopPet.X = position.X;
                _appLayout.DesktopPet.Y = position.Y;
            }
        }

        private bool RemapDesktopPet(DesktopGeometry source, DesktopGeometry target)
        {
            DesktopPetLayoutInfo pet = _appLayout.DesktopPet;
            if (!pet.X.HasValue || !pet.Y.HasValue) return false;
            double size = DesktopPetWidget.GetWidgetSize(pet.CharacterId, pet.ShowScene);
            Point mapped = MapItemPosition(pet.X.Value, pet.Y.Value,
                size, size, source, target);
            bool changed = Math.Abs(pet.X.Value - mapped.X) > .01 || Math.Abs(pet.Y.Value - mapped.Y) > .01;
            pet.X = mapped.X;
            pet.Y = mapped.Y;
            return changed;
        }

        private void DesktopPet_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left || _organizerPaused || _isClosing) return;
            RecoverStaleInteractionState();
            _desktopPetDragStartMouse = e.GetPosition(RootGrid);
            _desktopPetDragStartPosition = GetDesktopPetPosition();
            _desktopPetDragMoved = false;
            _desktopPetDragCharacter = DesktopPet.ContainsCharacterPoint(e.GetPosition(DesktopPet));
            _desktopPetPressDuringHighFive = _studyChat?.HasHighFiveInvitation == true || DesktopPet.IsAwaitingHighFive;
            _isDesktopPetDragging = Mouse.Capture(DesktopPet, CaptureMode.Element);
            if (_isDesktopPetDragging)
            {
                e.Handled = true;
            }
        }

        private void DesktopPet_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_isDesktopPetDragging || e.LeftButton != MouseButtonState.Pressed) return;
            Vector delta = e.GetPosition(RootGrid) - _desktopPetDragStartMouse;
            if (!_desktopPetDragMoved &&
                Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            if (!_desktopPetDragMoved && _desktopPetDragCharacter) DesktopPet.SetDragging(true);
            _desktopPetDragMoved = true;
            SetDesktopPetPosition(_desktopPetDragStartPosition.X + delta.X,
                _desktopPetDragStartPosition.Y + delta.Y, updateLayout: false);
            e.Handled = true;
        }

        private void DesktopPet_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isDesktopPetDragging) return;
            bool tapped = !_desktopPetDragMoved && _desktopPetDragCharacter;
            bool invitationWasReleased = _desktopPetPressDuringHighFive && !DesktopPet.IsAwaitingHighFive;
            Point point = e.GetPosition(DesktopPet);
            CompleteDesktopPetDrag(commit: true);
            if (tapped && !invitationWasReleased) TapDesktopPet(point);
            e.Handled = true;
        }

        private void TapDesktopPet(Point point)
        {
            if (DesktopPet.TryHighFive(point))
            {
                bool delivered = _studyChat?.FinishHighFive(true) == true;
                if (!delivered || _studyChat is { IsVisible: false, IsBubbleMode: true })
                    ShowPetSpeech(CurrentPetPersonality.HighFiveResult(true));
                return;
            }
            if (_studyChat?.HasHighFiveInvitation != true) TouchDesktopPet(openInput: true);
        }

        private void DesktopPet_LostMouseCapture(object sender, MouseEventArgs e) =>
            CompleteDesktopPetDrag(commit: false);

        private void CompleteDesktopPetDrag(bool commit)
        {
            if (!_isDesktopPetDragging) return;
            bool moved = _desktopPetDragMoved;
            _isDesktopPetDragging = false;
            _desktopPetDragMoved = false;
            _desktopPetDragCharacter = false;
            _desktopPetPressDuringHighFive = false;
            if (!commit)
                SetDesktopPetPosition(_desktopPetDragStartPosition.X, _desktopPetDragStartPosition.Y, updateLayout: false);
            if (ReferenceEquals(Mouse.Captured, DesktopPet)) Mouse.Capture(null);
            DesktopPet.SetDragging(false);
            if (commit && moved)
            {
                Point position = GetDesktopPetPosition();
                SetDesktopPetPosition(position.X, position.Y, updateLayout: true);
                SaveLayout();
            }
        }
    }
}
