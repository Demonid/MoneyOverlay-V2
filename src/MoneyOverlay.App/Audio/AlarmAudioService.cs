using System.IO;
using System.Media;

namespace MoneyOverlay.App.Audio;

public sealed record AlarmSoundOption(string Id, string DisplayName, string Description)
{
    public override string ToString() => DisplayName;
}

/// <summary>
/// In-memory 44.1 kHz 16-bit mono PCM WAV synthesizer for trading alarms.
/// Keeps active SoundPlayer and MemoryStream instances alive until stopped,
/// replaced, or disposed so audio never cuts off or crashes from premature disposal.
/// </summary>
public sealed class AlarmAudioService : IDisposable
{
    public const string StyleWakeUpSiren = "WakeUpSiren";
    public const string StyleFastPulse = "FastPulse";
    public const string StyleSoftBeep = "SoftBeep";

    private const int SampleRate = 44100;
    private const short BitsPerSample = 16;
    private const short Channels = 1;

    private readonly object _sync = new();
    private readonly Action<string, Exception?>? _logError;

    private SoundPlayer? _alarmPlayer;
    private MemoryStream? _alarmStream;
    private SoundPlayer? _previewPlayer;
    private MemoryStream? _previewStream;
    private bool _isRinging;
    private bool _disposed;

    public static IReadOnlyList<AlarmSoundOption> AvailableStyles { get; } =
    [
        new(StyleWakeUpSiren, "Sirena Despertador", "Barrido ascendente/descendente de alta prioridad"),
        new(StyleFastPulse, "Pulso Rápido", "Beeps rápidos de alerta de trading"),
        new(StyleSoftBeep, "Aviso Suave", "Acorde armónico discreto de dos tonos")
    ];

    public AlarmAudioService(Action<string, Exception?>? logError = null)
    {
        _logError = logError;
    }

    public bool IsRinging
    {
        get
        {
            lock (_sync)
            {
                return _isRinging;
            }
        }
    }

    public event EventHandler<bool>? RingingChanged;

    public void StartAlarmLoop(string style, double volume)
    {
        bool changed = false;

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                StopPreviewUnsafe();
                StopAlarmUnsafe();

                byte[] wavBytes = SynthesizeWav(NormalizeStyle(style), Math.Clamp(volume, 0.0, 1.0));
                _alarmStream = new MemoryStream(wavBytes, writable: false);
                _alarmPlayer = new SoundPlayer(_alarmStream);
                _alarmPlayer.Load();
                _alarmPlayer.PlayLooping();

                if (!_isRinging)
                {
                    _isRinging = true;
                    changed = true;
                }
            }
            catch (Exception ex)
            {
                _logError?.Invoke($"AlarmAudioService.StartAlarmLoop failed for style '{style}'.", ex);
                StopAlarmUnsafe();
                if (_isRinging)
                {
                    _isRinging = false;
                    changed = true;
                }
            }
        }

        if (changed)
        {
            RingingChanged?.Invoke(this, true);
        }
    }

    public void PlayPreviewOnce(string style, double volume)
    {
        lock (_sync)
        {
            if (_disposed || _isRinging)
            {
                return;
            }

            try
            {
                // Keep the previous preview alive until replaced; dispose it cleanly right before creating the new one.
                StopPreviewUnsafe();

                byte[] wavBytes = SynthesizeWav(NormalizeStyle(style), Math.Clamp(volume, 0.0, 1.0));
                _previewStream = new MemoryStream(wavBytes, writable: false);
                _previewPlayer = new SoundPlayer(_previewStream);
                _previewPlayer.Load();
                _previewPlayer.Play();
            }
            catch (Exception ex)
            {
                _logError?.Invoke($"AlarmAudioService.PlayPreviewOnce failed for style '{style}'.", ex);
                StopPreviewUnsafe();
            }
        }
    }

    public void StopPreview()
    {
        lock (_sync)
        {
            StopPreviewUnsafe();
        }
    }

    public void StopAlarm()
    {
        bool changed = false;

        lock (_sync)
        {
            StopAlarmUnsafe();
            StopPreviewUnsafe();

            if (_isRinging)
            {
                _isRinging = false;
                changed = true;
            }
        }

        if (changed)
        {
            RingingChanged?.Invoke(this, false);
        }
    }

    public static string NormalizeStyle(string? style)
    {
        return style?.Trim() switch
        {
            StyleFastPulse => StyleFastPulse,
            StyleSoftBeep => StyleSoftBeep,
            _ => StyleWakeUpSiren
        };
    }

    private void StopAlarmUnsafe()
    {
        if (_alarmPlayer is not null)
        {
            try
            {
                _alarmPlayer.Stop();
            }
            catch (Exception ex)
            {
                _logError?.Invoke("Error stopping alarm SoundPlayer.", ex);
            }

            _alarmPlayer.Dispose();
            _alarmPlayer = null;
        }

        if (_alarmStream is not null)
        {
            _alarmStream.Dispose();
            _alarmStream = null;
        }
    }

    private void StopPreviewUnsafe()
    {
        if (_previewPlayer is not null)
        {
            try
            {
                _previewPlayer.Stop();
            }
            catch (Exception ex)
            {
                _logError?.Invoke("Error stopping preview SoundPlayer.", ex);
            }

            _previewPlayer.Dispose();
            _previewPlayer = null;
        }

        if (_previewStream is not null)
        {
            _previewStream.Dispose();
            _previewStream = null;
        }
    }

    private static byte[] SynthesizeWav(string style, double volume)
    {
        short[] samples = style switch
        {
            StyleFastPulse => BuildFastPulseSamples(volume),
            StyleSoftBeep => BuildSoftBeepSamples(volume),
            _ => BuildWakeUpSirenSamples(volume)
        };

        return EncodePcm16MonoWav(samples, SampleRate);
    }

    private static short[] BuildWakeUpSirenSamples(double volume)
    {
        // 1.2s urgent two-stage siren sweep with subtle harmonic richness
        const double durationSec = 1.2;
        int count = (int)(SampleRate * durationSec);
        var samples = new short[count];
        double phase = 0.0;

        for (int i = 0; i < count; i++)
        {
            double t = (double)i / SampleRate;
            double freq;

            if (t < 0.6)
            {
                double u = t / 0.6;
                freq = 720.0 + (1480.0 - 720.0) * u;
            }
            else if (t < 1.05)
            {
                double u = (t - 0.6) / 0.45;
                freq = 1480.0 - (1480.0 - 780.0) * u;
            }
            else
            {
                freq = 0.0;
            }

            double env = 1.0;
            if (t < 0.02)
            {
                env = t / 0.02;
            }
            else if (t > 1.02 && t < 1.05)
            {
                env = Math.Max(0.0, (1.05 - t) / 0.03);
            }
            else if (t >= 1.05)
            {
                env = 0.0;
            }

            phase += 2.0 * Math.PI * freq / SampleRate;
            double wave = 0.78 * Math.Sin(phase) + 0.22 * Math.Sin(phase * 2.0);
            samples[i] = ToPcm16(wave * env * volume * 0.88);
        }

        return samples;
    }

    private static short[] BuildFastPulseSamples(double volume)
    {
        // 1.0s pattern: 4 crisp rapid pulses followed by a brief pause
        const double durationSec = 1.0;
        int count = (int)(SampleRate * durationSec);
        var samples = new short[count];

        double[] pulseStarts = [0.0, 0.16, 0.32, 0.48];
        const double pulseLen = 0.10;

        for (int i = 0; i < count; i++)
        {
            double t = (double)i / SampleRate;
            double env = 0.0;
            double freq = 1046.5;

            for (int p = 0; p < pulseStarts.Length; p++)
            {
                double local = t - pulseStarts[p];
                if (local >= 0.0 && local < pulseLen)
                {
                    freq = p % 2 == 0 ? 1046.5 : 1318.5;
                    double fadeIn = Math.Min(1.0, local / 0.008);
                    double fadeOut = Math.Min(1.0, (pulseLen - local) / 0.015);
                    env = Math.Min(fadeIn, fadeOut);
                    break;
                }
            }

            double wave = env > 0.0
                ? 0.82 * Math.Sin(2.0 * Math.PI * freq * t) + 0.18 * Math.Sin(2.0 * Math.PI * freq * 3.0 * t)
                : 0.0;

            samples[i] = ToPcm16(wave * env * volume * 0.82);
        }

        return samples;
    }

    private static short[] BuildSoftBeepSamples(double volume)
    {
        // 1.4s gentle two-tone chime (E5 -> B5) with warm exponential decay
        const double durationSec = 1.4;
        int count = (int)(SampleRate * durationSec);
        var samples = new short[count];

        for (int i = 0; i < count; i++)
        {
            double t = (double)i / SampleRate;
            double signal = 0.0;

            if (t >= 0.0 && t < 0.75)
            {
                double env = Math.Min(1.0, t / 0.015) * Math.Exp(-t * 4.2);
                signal += env * (0.85 * Math.Sin(2.0 * Math.PI * 659.25 * t) + 0.15 * Math.Sin(2.0 * Math.PI * 1318.5 * t));
            }

            if (t >= 0.28 && t < 1.25)
            {
                double lt = t - 0.28;
                double env = Math.Min(1.0, lt / 0.02) * Math.Exp(-lt * 3.6);
                signal += env * (0.85 * Math.Sin(2.0 * Math.PI * 987.77 * lt) + 0.15 * Math.Sin(2.0 * Math.PI * 1975.53 * lt));
            }

            samples[i] = ToPcm16(signal * volume * 0.65);
        }

        return samples;
    }

    private static short ToPcm16(double sample)
    {
        double clamped = Math.Clamp(sample, -1.0, 1.0);
        return (short)(clamped * short.MaxValue);
    }

    private static byte[] EncodePcm16MonoWav(short[] samples, int sampleRate)
    {
        int dataByteLength = samples.Length * sizeof(short);
        int blockAlign = Channels * (BitsPerSample / 8);
        int byteRate = sampleRate * blockAlign;

        using var ms = new MemoryStream(44 + dataByteLength);
        using var writer = new BinaryWriter(ms);

        // RIFF header
        writer.Write("RIFF"u8);
        writer.Write(36 + dataByteLength);
        writer.Write("WAVE"u8);

        // fmt sub-chunk
        writer.Write("fmt "u8);
        writer.Write(16);
        writer.Write((short)1); // PCM
        writer.Write(Channels);
        writer.Write(sampleRate);
        writer.Write(byteRate);
        writer.Write((short)blockAlign);
        writer.Write(BitsPerSample);

        // data sub-chunk
        writer.Write("data"u8);
        writer.Write(dataByteLength);

        for (int i = 0; i < samples.Length; i++)
        {
            writer.Write(samples[i]);
        }

        writer.Flush();
        return ms.ToArray();
    }

    public void Dispose()
    {
        bool changed = false;

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            StopAlarmUnsafe();
            StopPreviewUnsafe();

            if (_isRinging)
            {
                _isRinging = false;
                changed = true;
            }
        }

        if (changed)
        {
            RingingChanged?.Invoke(this, false);
        }
    }
}
