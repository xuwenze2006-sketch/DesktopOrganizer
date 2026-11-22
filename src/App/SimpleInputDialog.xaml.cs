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
            OkButton.IsEnabled = valid;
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
            Closed += (_, _) => _hasCompleted = true;
            Loaded += (_, _) =>
            {
                InputBox.Focus();
                InputBox.SelectAll();
            };
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            if (TryAcceptInput()) DialogResult = true;
        }

        internal bool TryAcceptInput()
        {
            if (_hasCompleted || _isSubmitting) return false;
            if (!HasValidInput)
            {
                UpdateInputState();
                InputBox.Focus();
                return false;
            }
            string text = InputText;
            _isSubmitting = true;
            try
            {
                string? error = _submitInput?.Invoke(text);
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
