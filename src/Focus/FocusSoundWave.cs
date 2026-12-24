namespace DesktopOrganizer;

internal enum FocusSoundKind { SoftChime, ClearBell, WoodTap, Arpeggio, System }

/// <summary>原创短音的内存 PCM；无需音频素材、临时文件或网络。</summary>
internal static class FocusSoundWave
{
    private const int SampleRate = 22050;
    private readonly record struct Note(double Start, double Frequency, double Duration, double Gain);

    public static byte[] Render(FocusSoundKind kind)
    {
        (double Length, Note[] Notes) score = kind switch
        {
            FocusSoundKind.SoftChime => (1.12, [new(0, 523.25, .90, .26), new(.22, 659.25, .85, .14)]),
            FocusSoundKind.ClearBell => (.94, [new(0, 880, .65, .24), new(.18, 1318.51, .70, .20)]),
            FocusSoundKind.WoodTap => (.55, [new(0, 280, .17, .34), new(.14, 370, .16, .28)]),
            FocusSoundKind.Arpeggio => (1.06, [new(0, 523.25, .23, .24), new(.22, 659.25, .23, .24),
                new(.44, 783.99, .23, .24), new(.66, 1046.5, .35, .24)]),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        int count = (int)(score.Length * SampleRate);
        using var stream = new MemoryStream(44 + count * 2);
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        writer.Write("RIFF"u8);
        writer.Write(36 + count * 2);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1); // PCM
        writer.Write((short)1); // mono
        writer.Write(SampleRate);
        writer.Write(SampleRate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(count * 2);
        for (int i = 0; i < count; i++)
        {
            double sample = 0;
            foreach (Note note in score.Notes)
            {
                double t = (double)i / SampleRate - note.Start;
                if (t < 0 || t >= note.Duration) continue;
                double phase = 2 * Math.PI * note.Frequency * t;
                double tone = kind switch
                {
                    FocusSoundKind.ClearBell => (Math.Sin(phase) + .45 * Math.Sin(2.76 * phase) + .15 * Math.Sin(4.07 * phase)) / 1.6,
                    FocusSoundKind.WoodTap => .75 * Math.Sin(phase) + .25 * Math.Sin(1.47 * phase),
                    FocusSoundKind.SoftChime => (Math.Sin(phase) + .2 * Math.Sin(2 * phase)) / 1.2,
                    _ => Math.Sin(phase)
                };
                // 短起音和尾音淡出避免硬截断；木音衰减更快，钟声保留余韵。
                double attack = Math.Sin(Math.Min(1, t / .008) * Math.PI / 2);
                double release = Math.Min(1, (note.Duration - t) / .030);
                double decay = Math.Exp(-(kind == FocusSoundKind.WoodTap ? 7 : 3) * t / note.Duration);
                sample += note.Gain * tone * attack * attack * release * decay;
            }
            writer.Write((short)Math.Round(sample * short.MaxValue));
        }
        return stream.ToArray();
    }
}
