using System.Buffers.Binary;
using Microsoft.Web.WebView2.Core;

namespace DesktopOrganizer;

internal sealed record RealtimePetFrame(BitmapSource Image, byte[] Pixels, double PalmX, double PalmY, string Clip)
{
    internal Point? Crown { get; init; }
    internal RealtimePetGround? Ground { get; init; }
}

// The browser draws offscreen. WPF composites its transparent frames with the desktop
// scene and uses those same pixels for hit testing, so the browser never takes input.
internal sealed class DesktopPetRealtimeRenderer : IDisposable
{
    private const string Host = "pet.desktoporganizer.invalid";
    private const string Page = "https://" + Host + "/desktop.html";
    private const int MaxImageSize = 512;
    private readonly Action<RealtimePetFrame> _onFrame;
    private readonly Action _onFailure;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _startupTimeout;
    private CoreWebView2Controller? _controller;
    private CoreWebView2? _browser;
    private bool _ready, _decoding, _disposed;
    private Pose _pose = new("idle", false, 0, 0, 0, "idle", "none");
    private sealed record Pose(string Clip, bool ReducedMotion, double LookX, double LookY, int DurationMs,
        string Study, string Scene, string? Cue = null, long CueSequence = 0, bool Speaking = false);

    internal DesktopPetRealtimeRenderer(IntPtr parentWindow, Action<RealtimePetFrame> onFrame, Action onFailure)
    {
        _onFrame = onFrame;
        _onFailure = onFailure;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _startupTimeout = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromSeconds(30) };
        _startupTimeout.Tick += (_, _) => Fail("首帧超时");
        _startupTimeout.Start();
        // A missing runtime is reported after the widget has assigned its renderer.
        _dispatcher.InvokeAsync(() => InitializeAsync(parentWindow));
    }

    private async Task InitializeAsync(IntPtr parentWindow)
    {
        if (_disposed) return;
        try
        {
            string folder = Path.Combine(AppContext.BaseDirectory, "Assets", "Pets", "Realtime");
            if (parentWindow == IntPtr.Zero || !File.Exists(Path.Combine(folder, "desktop.html")))
            {
                Fail("缺少桌宠窗口或渲染页面");
                return;
            }
            string profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DesktopOrganizer", "PetWebView2");
            var options = new CoreWebView2EnvironmentOptions
            {
                AdditionalBrowserArguments = "--disable-background-timer-throttling --disable-renderer-backgrounding --disable-features=CalculateNativeWinOcclusion"
            };
            var environment = await CoreWebView2Environment.CreateAsync(null, profile, options);
            if (_disposed) return;
            var controller = await environment.CreateCoreWebView2ControllerAsync(parentWindow);
            if (_disposed) { controller.Close(); return; }
            _controller = controller;
            controller.Bounds = new System.Drawing.Rectangle(-2048, -2048, 320, 320);
            controller.DefaultBackgroundColor = System.Drawing.Color.Transparent;
            controller.IsVisible = true;
            var browser = _browser = controller.CoreWebView2;
            browser.Settings.AreHostObjectsAllowed = false;
            browser.Settings.AreDefaultContextMenusEnabled = false;
            browser.Settings.AreDefaultScriptDialogsEnabled = false;
            browser.Settings.AreDevToolsEnabled = false;
            browser.Settings.IsStatusBarEnabled = false;
            browser.NewWindowRequested += (_, e) => e.Handled = true;
            browser.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            browser.NavigationStarting += (_, e) => e.Cancel = !string.Equals(e.Uri, Page, StringComparison.Ordinal);
            browser.NavigationCompleted += (_, e) => { if (!e.IsSuccess) Fail("本地桌宠页面载入失败"); };
            browser.ProcessFailed += (_, e) => Fail(e.ProcessFailedKind.ToString());
            browser.SetVirtualHostNameToFolderMapping(Host, folder, CoreWebView2HostResourceAccessKind.Deny);
            browser.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
                CoreWebView2WebResourceRequestSourceKinds.All);
            browser.WebResourceRequested += (_, e) =>
            {
                string uri = e.Request.Uri;
                if (uri.StartsWith("https://" + Host + "/", StringComparison.Ordinal) ||
                    uri.StartsWith("blob:https://" + Host + "/", StringComparison.Ordinal) ||
                    uri.StartsWith("data:", StringComparison.Ordinal)) return;
                e.Response = environment.CreateWebResourceResponse(null, 403, "Forbidden", "");
            };
            browser.WebMessageReceived += OnWebMessage;
            browser.Navigate(Page);
        }
        catch (Exception e) { Fail(e.Message); }
    }

    internal void SetPose(string clip, bool reducedMotion, double lookX, double lookY, int durationMs = 0,
        string study = "idle", string scene = "none", string? cue = null, long cueSequence = 0, bool speaking = false)
    {
        if (_disposed) return;
        static double Look(double value) => double.IsFinite(value) ? Math.Round(Math.Clamp(value, -1, 1), 2) : 0;
        var next = new Pose(clip, reducedMotion, Look(lookX), Look(lookY), Math.Max(0, durationMs), study, scene, cue, cueSequence, speaking);
        if (_pose == next) return;
        _pose = next;
        if (_ready) SendPose();
    }

    private void SendPose()
    {
        try
        {
            _browser?.PostWebMessageAsJson(JsonSerializer.Serialize(new
            {
                clip = _pose.Clip, reducedMotion = _pose.ReducedMotion, lookX = _pose.LookX, lookY = _pose.LookY,
                durationMs = _pose.DurationMs, study = _pose.Study, scene = _pose.Scene, active = true,
                cue = _pose.Cue, cueSequence = _pose.CueSequence, speaking = _pose.Speaking
            }));
        }
        catch (Exception e) { Fail(e.Message); }
    }

    private async void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_disposed || !string.Equals(e.Source, Page, StringComparison.Ordinal)) return;
        try
        {
            using var message = JsonDocument.Parse(e.WebMessageAsJson);
            var root = message.RootElement;
            switch (root.GetProperty("type").GetString())
            {
                case "ready":
                    _ready = true;
                    SendPose();
                    return;
                case "error":
                    Fail("桌宠页面报告渲染失败");
                    return;
                case "frame" when _ready && !_decoding:
                    break;
                default:
                    return;
            }
            string clip = root.GetProperty("clip").GetString() ?? "";
            if (clip == _pose.Clip)
            {
                _decoding = true;
                var image = root.GetProperty("image").GetString() ?? "";
                double palmX = root.GetProperty("palmX").GetDouble(), palmY = root.GetProperty("palmY").GetDouble();
                var crown = new Point(root.GetProperty("crownX").GetDouble(), root.GetProperty("crownY").GetDouble());
                var ground = RealtimePetGround.Read(root);
                var frame = await Task.Run(() => DecodeFrame(image, palmX, palmY, clip, crown, ground)).ConfigureAwait(false);
                await _dispatcher.InvokeAsync(() =>
                {
                    _decoding = false;
                    if (_disposed) return;
                    if (clip == _pose.Clip)
                    {
                        _startupTimeout.Stop();
                        _onFrame(frame);
                    }
                    if (!_disposed) _browser?.PostWebMessageAsJson("{\"type\":\"ack\"}");
                });
                return;
            }
            if (!_disposed) _browser?.PostWebMessageAsJson("{\"type\":\"ack\"}");
        }
        catch (Exception error) { Fail(error.Message); }
    }

    private static RealtimePetFrame DecodeFrame(string encoded, double palmX, double palmY, string clip,
        Point crown, RealtimePetGround? ground)
    {
        if (encoded.Length > 2 * 1024 * 1024 || !double.IsFinite(palmX) || !double.IsFinite(palmY) ||
            !(crown.X >= 0 && crown.X <= 1 && crown.Y >= 0 && crown.Y <= 1))
            throw new InvalidDataException("无效的桌宠帧");
        byte[] png = Convert.FromBase64String(encoded);
        if (png.Length < 24 || BinaryPrimitives.ReadUInt64BigEndian(png) != 0x89504E470D0A1A0AUL ||
            BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(12)) != 0x49484452 ||
            BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16)) is 0 or > MaxImageSize ||
            BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20)) is 0 or > MaxImageSize)
            throw new InvalidDataException("无效的桌宠帧尺寸");
        using var stream = new MemoryStream(png, writable: false);
        var decoded = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var bitmap = new FormatConvertedBitmap(decoded, PixelFormats.Pbgra32, null, 0);
        bitmap.Freeze();
        int stride = bitmap.PixelWidth * 4;
        var pixels = new byte[stride * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, stride, 0);
        return new(bitmap, pixels, palmX, palmY, clip) { Crown = crown, Ground = ground };
    }

    private void Fail(string reason)
    {
        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(() => Fail(reason));
            return;
        }
        if (_disposed) return;
        Trace.WriteLine("3D 桌宠渲染已停止：" + reason);
        Dispose();
        _onFailure();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _startupTimeout.Stop();
        try
        {
            if (_browser is not null) _browser.WebMessageReceived -= OnWebMessage;
            _controller?.Close();
        }
        catch (Exception error) when (error is COMException or InvalidOperationException)
        {
            Trace.WriteLine("3D 桌宠浏览器已关闭：" + error.Message);
        }
        _browser = null;
        _controller = null;
    }
}
