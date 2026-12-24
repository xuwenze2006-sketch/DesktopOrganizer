using System.Media;

namespace DesktopOrganizer;

/// <summary>由窗口 UI 线程拥有；重复试听替换上一段，流保留到停止播放后。</summary>
internal sealed class FocusSoundPlayer : IDisposable
{
    private readonly SoundPlayer _player = new();
    private readonly Dictionary<FocusSoundKind, byte[]> _waves = new();
    private MemoryStream? _stream;
    private bool _disposed;

    public void Play(FocusSoundKind kind)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        _player.Stop();
        _player.Stream = null;
        _stream?.Dispose();
        _stream = null;
        if (kind == FocusSoundKind.System)
        {
            SystemSounds.Asterisk.Play();
            return;
        }
        if (!_waves.TryGetValue(kind, out byte[]? wave))
            _waves.Add(kind, wave = FocusSoundWave.Render(kind));
        _stream = new MemoryStream(wave, writable: false);
        _player.Stream = _stream;
        // 内存加载先验证 WAV；播放异步返回，不等待整段声音结束。
        _player.Load();
        _player.Play();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _player.Stop();
        _player.Dispose();
        _stream?.Dispose();
        _stream = null;
        _waves.Clear();
    }
}
