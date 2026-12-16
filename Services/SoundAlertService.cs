using System;
using System.IO;
using System.Media;
using System.Threading.Tasks;
using UpsDeck.Models;

namespace UpsDeck.Services;

/// <summary>
/// Generates crisp, clean PCM WAV alert tones in memory (zero external audio dependencies).
/// Plays through standard Windows Audio so it is clearly audible in headphones even over fullscreen games.
/// </summary>
public static class SoundAlertService
{
    public static void PlayForSeverity(AlertSeverity severity)
    {
        if (severity == AlertSeverity.Minimal) return;

        Task.Run(() =>
        {
            try
            {
                byte[] wav = severity switch
                {
                    AlertSeverity.Standard => BuildToneWav(new[] { (587.3, 120, 0.25), (0.0, 40, 0.0), (880.0, 180, 0.25) }),
                    AlertSeverity.GamerOsd => BuildToneWav(new[] { (880.0, 110, 0.42), (0.0, 50, 0.0), (1174.6, 160, 0.45) }),
                    AlertSeverity.Hardcore => BuildToneWav(new[]
                    {
                        (1046.5, 140, 0.65), (0.0, 70, 0.0),
                        (1046.5, 140, 0.65), (0.0, 70, 0.0),
                        (1396.9, 260, 0.72), (0.0, 120, 0.0),
                        (1046.5, 140, 0.65), (0.0, 70, 0.0),
                        (1396.9, 280, 0.72)
                    }),
                    _ => Array.Empty<byte>()
                };
                if (wav.Length == 0) return;

                using var ms = new MemoryStream(wav);
                using var player = new SoundPlayer(ms);
                player.PlaySync();
            }
            catch { }
        });
    }

    private static byte[] BuildToneWav((double Freq, int Ms, double Amp)[] segments)
    {
        const int sampleRate = 44100;
        int totalSamples = 0;
        foreach (var s in segments)
            totalSamples += (int)(sampleRate * (s.Ms / 1000.0));

        int dataSize = totalSamples * 2;
        using var ms = new MemoryStream(44 + dataSize);
        using var bw = new BinaryWriter(ms);

        // RIFF WAV header (16-bit mono PCM)
        bw.Write(new[] { 'R', 'I', 'F', 'F' });
        bw.Write(36 + dataSize);
        bw.Write(new[] { 'W', 'A', 'V', 'E' });
        bw.Write(new[] { 'f', 'm', 't', ' ' });
        bw.Write(16);
        bw.Write((short)1); // PCM
        bw.Write((short)1); // Mono
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write(new[] { 'd', 'a', 't', 'a' });
        bw.Write(dataSize);

        foreach (var (freq, durMs, amp) in segments)
        {
            int count = (int)(sampleRate * (durMs / 1000.0));
            int fadeSamples = Math.Min(count / 5, (int)(sampleRate * 0.012));
            for (int i = 0; i < count; i++)
            {
                double env = 1.0;
                if (fadeSamples > 0)
                {
                    if (i < fadeSamples) env = (double)i / fadeSamples;
                    else if (i > count - fadeSamples) env = (double)(count - i) / fadeSamples;
                }
                double val = freq > 0
                    ? Math.Sin(2.0 * Math.PI * freq * i / sampleRate) * amp * env
                    : 0.0;
                short sample = (short)Math.Clamp(val * 32767.0, -32768, 32767);
                bw.Write(sample);
            }
        }

        return ms.ToArray();
    }
}
