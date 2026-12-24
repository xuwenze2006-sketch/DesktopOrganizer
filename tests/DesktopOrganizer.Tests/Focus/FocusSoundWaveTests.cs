using System.Buffers.Binary;
using System.Text;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FocusSoundWaveTests
{
    private const int SampleRate = 22050;
    private static readonly FocusSoundKind[] SynthesizedKinds =
    [
        FocusSoundKind.SoftChime,
        FocusSoundKind.ClearBell,
        FocusSoundKind.WoodTap,
        FocusSoundKind.Arpeggio,
    ];

    [TestMethod]
    [DataRow("SoftChime")]
    [DataRow("ClearBell")]
    [DataRow("WoodTap")]
    [DataRow("Arpeggio")]
    public void Render_WritesCompleteMonoPcmWave(string kindName)
    {
        var wave = FocusSoundWave.Render(Enum.Parse<FocusSoundKind>(kindName));
        Assert.IsTrue(wave.Length >= 44);
        Assert.AreEqual("RIFF", Encoding.ASCII.GetString(wave, 0, 4));
        Assert.AreEqual((uint)(wave.Length - 8), BinaryPrimitives.ReadUInt32LittleEndian(wave.AsSpan(4)));
        Assert.AreEqual("WAVE", Encoding.ASCII.GetString(wave, 8, 4));
        Assert.AreEqual("fmt ", Encoding.ASCII.GetString(wave, 12, 4));
        Assert.AreEqual(16u, BinaryPrimitives.ReadUInt32LittleEndian(wave.AsSpan(16)));
        Assert.AreEqual((ushort)1, BinaryPrimitives.ReadUInt16LittleEndian(wave.AsSpan(20)));
        Assert.AreEqual((ushort)1, BinaryPrimitives.ReadUInt16LittleEndian(wave.AsSpan(22)));
        Assert.AreEqual((uint)SampleRate, BinaryPrimitives.ReadUInt32LittleEndian(wave.AsSpan(24)));
        Assert.AreEqual((uint)(SampleRate * 2), BinaryPrimitives.ReadUInt32LittleEndian(wave.AsSpan(28)));
        Assert.AreEqual((ushort)2, BinaryPrimitives.ReadUInt16LittleEndian(wave.AsSpan(32)));
        Assert.AreEqual((ushort)16, BinaryPrimitives.ReadUInt16LittleEndian(wave.AsSpan(34)));
        Assert.AreEqual("data", Encoding.ASCII.GetString(wave, 36, 4));
        Assert.AreEqual((uint)(wave.Length - 44), BinaryPrimitives.ReadUInt32LittleEndian(wave.AsSpan(40)));
        Assert.AreEqual(0, (wave.Length - 44) % 2);
        Assert.IsTrue((wave.Length - 44) / (2.0 * SampleRate) is >= 0.45 and <= 1.5,
            "A notification should have a bounded, nonempty duration.");
    }

    [TestMethod]
    [DataRow("SoftChime")]
    [DataRow("ClearBell")]
    [DataRow("WoodTap")]
    [DataRow("Arpeggio")]
    public void Render_IsAudibleAndKeepsHalfScaleHeadroom(string kindName)
    {
        var samples = ReadSamples(Enum.Parse<FocusSoundKind>(kindName));
        var peak = samples.Max(sample => Math.Abs((int)sample));
        Assert.IsTrue(peak >= short.MaxValue * 0.01, "A silent or near-silent file is not a notification.");
        Assert.IsTrue(peak <= 16384, "Keep the synthesized signal below half of PCM full scale.");
        Assert.IsFalse(samples.Any(sample => sample is short.MinValue or short.MaxValue),
            "The PCM must not clip at either full-scale limit.");
    }

    [TestMethod]
    [DataRow("SoftChime")]
    [DataRow("ClearBell")]
    [DataRow("WoodTap")]
    [DataRow("Arpeggio")]
    public void Render_FadesAtBothEndsInsteadOfOnlyZeroingOneSample(string kindName)
    {
        var samples = ReadSamples(Enum.Parse<FocusSoundKind>(kindName));
        Assert.AreEqual((short)0, samples[0]);
        Assert.AreEqual((short)0, samples[^1]);

        // Broad energy checks allow different envelopes and pitches, while catching
        // an abrupt full-volume start/end with just the endpoint overwritten by zero.
        var edgeLength = SampleRate * 3 / 1000;
        var bodyLength = SampleRate * 20 / 1000;
        var strongestBodyRms = 0.0;
        for (var start = 0; start + bodyLength <= samples.Length; start += bodyLength)
        {
            strongestBodyRms = Math.Max(strongestBodyRms, Rms(samples, start, bodyLength));
        }

        Assert.IsTrue(strongestBodyRms > 0);
        Assert.IsTrue(Rms(samples, 0, edgeLength) < strongestBodyRms * 0.5,
            "The initial short window should fade in below the main signal energy.");
        Assert.IsTrue(Rms(samples, samples.Length - edgeLength, edgeLength) < strongestBodyRms * 0.5,
            "The final short window should fade out below the main signal energy.");
    }

    [TestMethod]
    [DataRow("SoftChime")]
    [DataRow("ClearBell")]
    [DataRow("WoodTap")]
    [DataRow("Arpeggio")]
    public void Render_ProducesDeterministicBytes(string kindName)
    {
        var kind = Enum.Parse<FocusSoundKind>(kindName);
        CollectionAssert.AreEqual(FocusSoundWave.Render(kind), FocusSoundWave.Render(kind));
    }

    [TestMethod]
    public void Render_AllFourSoundsHaveDifferentPcmData()
    {
        var waves = SynthesizedKinds.Select(kind => FocusSoundWave.Render(kind)).ToArray();
        for (var first = 0; first < waves.Length; first++)
        {
            for (var second = first + 1; second < waves.Length; second++)
            {
                Assert.IsFalse(waves[first].AsSpan(44).SequenceEqual(waves[second].AsSpan(44)),
                    $"{SynthesizedKinds[first]} and {SynthesizedKinds[second]} must not share one waveform.");
            }
        }
    }

    [TestMethod]
    public void Render_WoodTapConcentratesItsEnergyEarlierThanBells()
    {
        var wood = ReadSamples(FocusSoundKind.WoodTap);
        var woodEnergy = Energy(wood, 0, wood.Length);
        Assert.IsTrue(woodEnergy > 0);
        Assert.IsTrue(Energy(wood, 0, wood.Length / 2) / woodEnergy >= 0.8,
            "A short wooden tap should spend most of its energy in the first half.");
        var woodEnd = SampleAtEnergyFraction(wood, 0.9);
        foreach (var kind in new[] { FocusSoundKind.SoftChime, FocusSoundKind.ClearBell })
        {
            Assert.IsTrue(woodEnd < SampleAtEnergyFraction(ReadSamples(kind), 0.9),
                $"The tap should lose its energy sooner than the sustained {kind}.");
        }
    }

    [TestMethod]
    public void Render_ArpeggioContainsSeveralSuccessivePitchRegions()
    {
        var samples = ReadSamples(FocusSoundKind.Arpeggio);
        var windowLength = SampleRate * 40 / 1000;
        var windows = new List<(double Energy, double Frequency)>();
        for (var start = 0; start + windowLength <= samples.Length; start += windowLength)
        {
            windows.Add((Energy(samples, start, windowLength), DominantFrequency(samples, start, windowLength)));
        }

        var strongestEnergy = windows.Max(window => window.Energy);
        var frequencies = windows.Where(window => window.Energy >= strongestEnergy * 0.05)
            .Select(window => window.Frequency).Order().ToArray();
        Assert.IsTrue(frequencies.Length >= 3);
        var regions = new List<double>();
        foreach (var frequency in frequencies)
        {
            if (regions.Count == 0 || frequency / regions[^1] >= 1.12)
            {
                regions.Add(frequency);
            }
        }

        Assert.IsTrue(regions.Count >= 3, "The arpeggio should contain at least three separated pitch regions.");
        Assert.IsTrue(frequencies[^1] / frequencies[0] >= 1.3,
            "Changing only amplitude or duration must not turn a single note into an arpeggio.");
    }

    [TestMethod]
    public void Render_RejectsSystemSoundBecauseItHasNoSynthesizedWave()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => FocusSoundWave.Render(FocusSoundKind.System));
    }

    [TestMethod]
    [DataRow(-1)]
    [DataRow(int.MaxValue)]
    public void Render_RejectsUnknownKinds(int kind)
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => FocusSoundWave.Render((FocusSoundKind)kind));
    }

    private static short[] ReadSamples(FocusSoundKind kind)
    {
        var wave = FocusSoundWave.Render(kind);
        Assert.IsTrue(wave.Length >= 44);
        Assert.AreEqual(0, (wave.Length - 44) % 2);
        var samples = new short[(wave.Length - 44) / 2];
        for (var index = 0; index < samples.Length; index++)
        {
            samples[index] = BinaryPrimitives.ReadInt16LittleEndian(wave.AsSpan(44 + index * 2, 2));
        }

        return samples;
    }

    private static double Energy(short[] samples, int start, int length)
    {
        var energy = 0.0;
        for (var index = start; index < start + length; index++)
        {
            energy += (double)samples[index] * samples[index];
        }

        return energy;
    }

    private static double Rms(short[] samples, int start, int length) =>
        Math.Sqrt(Energy(samples, start, length) / length);

    private static int SampleAtEnergyFraction(short[] samples, double fraction)
    {
        var target = Energy(samples, 0, samples.Length) * fraction;
        var cumulative = 0.0;
        for (var index = 0; index < samples.Length; index++)
        {
            cumulative += (double)samples[index] * samples[index];
            if (cumulative >= target)
            {
                return index;
            }
        }

        return samples.Length;
    }

    private static double DominantFrequency(short[] samples, int start, int length)
    {
        // A Hann-windowed Goertzel scan avoids binding this test to exact tuning,
        // note names, harmonics, or one particular synthesis implementation.
        var strongestPower = -1.0;
        var strongestFrequency = 0.0;
        for (var frequency = 200; frequency <= 3000; frequency += 25)
        {
            var coefficient = 2 * Math.Cos(2 * Math.PI * frequency / SampleRate);
            var previous = 0.0;
            var previousPrevious = 0.0;
            for (var index = 0; index < length; index++)
            {
                var hann = 0.5 - 0.5 * Math.Cos(2 * Math.PI * index / (length - 1));
                var current = samples[start + index] * hann + coefficient * previous - previousPrevious;
                previousPrevious = previous;
                previous = current;
            }

            var power = previous * previous + previousPrevious * previousPrevious
                - coefficient * previous * previousPrevious;
            if (power > strongestPower)
            {
                strongestPower = power;
                strongestFrequency = frequency;
            }
        }

        return strongestFrequency;
    }
}
