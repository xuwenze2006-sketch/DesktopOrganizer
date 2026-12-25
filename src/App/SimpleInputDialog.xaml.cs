namespace DesktopOrganizer
{
    /// <summary>用于分组、标签或专注时长等输入，支持调用方校验。</summary>
    public partial class SimpleInputDialog : Window
    {
        public string ResultText { get; private set; } = string.Empty;
        public bool IsOptionChecked => OptionCheckBox.IsChecked == true;
        private bool _allowEmpty;
        private bool _hasCompleted;
        private bool _isSubmitting;
        private Func<string, bool>? _validator;
        private Func<string, string?>? _submitInput;
        private Func<string, CancellationToken, Task<string?>>? _verifyInput;
        private CancellationTokenSource? _pendingVerification;
        private string _validationMessage = "内容不能为空，请输入后再确认。";
        internal bool PreserveInputWhitespace { get; set; }
        private string InputText => PreserveInputWhitespace ? InputBox.Text : InputBox.Text.Trim();

        private bool HasValidInput => (AllowEmpty || !string.IsNullOrWhiteSpace(InputBox.Text)) &&
            (_validator?.Invoke(InputText) ?? true);

        public void ConfigureValidation(Func<string, bool> validator, string message)
        {
            ArgumentNullException.ThrowIfNull(validator);
            _validator = validator;
            _validationMessage = message;
            UpdateInputState();
        }

        // 返回错误时保留当前输入；null 表示提交成功，可以关闭对话框。
        internal void ConfigureSubmission(Func<string, string?> submitInput)
        {
            ArgumentNullException.ThrowIfNull(submitInput);
            _submitInput = submitInput;
        }

        internal void ConfigureVerification(Func<string, CancellationToken, Task<string?>> verifyInput) =>
            _verifyInput = verifyInput;

        // Naming requires content; tag editing explicitly allows clearing all tags.
        public bool AllowEmpty
        {
            get => _allowEmpty;
            set
            {
                _allowEmpty = value;
                UpdateInputState();
            }
        }

        private void InputBox_TextChanged(object sender, TextChangedEventArgs e) =>
            UpdateInputState();

        private void UpdateInputState()
        {
            // TextChanged can run while InitializeComponent is still building the controls.
            if (OkButton is null || ValidationText is null) return;
            bool valid = HasValidInput;
            OkButton.IsEnabled = valid && !_isSubmitting;
            ValidationText.Text = _validationMessage;
            ValidationText.Visibility = valid ? Visibility.Collapsed : Visibility.Visible;
        }

        public void ConfigureOption(string label, bool isChecked = false)
        {
            OptionCheckBox.Content = label;
            OptionCheckBox.IsChecked = isChecked;
            OptionCheckBox.Visibility = Visibility.Visible;
        }

        public SimpleInputDialog(string prompt, string defaultValue = "")
        {
            InitializeComponent();
            PromptText.Text = prompt;
            InputBox.Text = defaultValue;
            UpdateInputState();
            Closed += (_, _) =>
            {
                _hasCompleted = true;
                _pendingVerification?.Cancel();
            };
            Loaded += (_, _) =>
            {
                InputBox.Focus();
                InputBox.SelectAll();
            };
        }

        private async void Ok_Click(object sender, RoutedEventArgs e)
        {
            if (await TryAcceptInputAsync()) DialogResult = true;
        }

        internal bool TryAcceptInput() => _verifyInput == null && TrySubmitInput(InputText);

        internal async Task<bool> TryAcceptInputAsync()
        {
            if (_verifyInput == null) return TryAcceptInput();
            if (_hasCompleted || _isSubmitting) return false;
            if (!HasValidInput)
            {
                UpdateInputState();
                InputBox.Focus();
                return false;
            }
            string text = InputText;
            _isSubmitting = true;
            using var source = new CancellationTokenSource();
            _pendingVerification = source;
            InputBox.IsReadOnly = true;
            OkButton.IsEnabled = false;
            OkButton.Content = "核对中…";
            string? error;
            try
            {
                error = await _verifyInput(text, source.Token);
            }
            finally
            {
                _pendingVerification = null;
                _isSubmitting = false;
                InputBox.IsReadOnly = false;
                OkButton.Content = "确定";
                OkButton.IsEnabled = !_hasCompleted && HasValidInput;
            }
            if (_hasCompleted) return false;
            return TrySubmitInput(text, text == InputText ? error : "输入已变化，请重新确认。");
        }

        private bool TrySubmitInput(string text, string? error = null)
        {
            if (_hasCompleted || _isSubmitting) return false;
            if (!HasValidInput)
            {
                UpdateInputState();
                InputBox.Focus();
                return false;
            }
            _isSubmitting = true;
            try
            {
                error ??= _submitInput?.Invoke(text);
                if (_hasCompleted) return false;
                if (!string.IsNullOrEmpty(error))
                {
                    ValidationText.Text = error;
                    ValidationText.Visibility = Visibility.Visible;
                    InputBox.Focus();
                    return false;
                }
                _hasCompleted = true;
                ResultText = text;
                return true;
            }
            finally
            {
                _isSubmitting = false;
            }
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
