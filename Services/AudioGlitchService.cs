using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace NMS_Reader.Services
{
    public class AudioSegment
    {
        public bool IsGlitch { get; set; }
        public string Text { get; set; } = string.Empty;

        public AudioSegment(bool isGlitch, string text)
        {
            IsGlitch = isGlitch;
            Text = text;
        }
    }

    public static class AudioGlitchService
    {
        private static readonly Regex GlitchRegex = new(
            @"(?:\/{1,2}\s*)?(?:\b|\b[_\*\[\(]*)(?:k[tz]+z+t*|к[тз]+з+t*|kzzzt|кзззт|ktzzzt)(?:[_\*\]\)]*\b)?(?:\s*\/{1,2})?",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly List<byte[]> CachedGlitchWavs = new();
        private static readonly Random Rnd = new();
        private static bool _initialized = false;
        private static readonly object _initLock = new();

        public static void EnsureInitialized()
        {
            if (_initialized) return;

            lock (_initLock)
            {
                if (_initialized) return;
                LoadSamples();
                _initialized = true;
            }
        }

        private static void LoadSamples()
        {
            CachedGlitchWavs.Clear();

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            var searchPaths = new[]
            {
                Path.Combine(baseDir, "Samples"),
                Path.Combine(baseDir, "..", "..", "..", "Samples"),
                Path.Combine(Directory.GetCurrentDirectory(), "Samples")
            };

            string? foundDir = null;
            foreach (var path in searchPaths)
            {
                if (Directory.Exists(path))
                {
                    foundDir = Path.GetFullPath(path);
                    break;
                }
            }

            if (foundDir != null)
            {
                var files = Directory.GetFiles(foundDir, "*.wav");
                foreach (var file in files)
                {
                    try
                    {
                        byte[] bytes = File.ReadAllBytes(file);
                        if (bytes.Length > 44 && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F')
                        {
                            CachedGlitchWavs.Add(bytes);
                            Debug.WriteLine($"[AudioGlitchService] Loaded sample: {Path.GetFileName(file)} ({bytes.Length} bytes)");
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[AudioGlitchService] Failed to load sample {file}: {ex.Message}");
                    }
                }
            }

            // Fallback: If no sample files exist, generate procedural glitch sample in memory
            if (CachedGlitchWavs.Count == 0)
            {
                Debug.WriteLine("[AudioGlitchService] No WAV samples found on disk. Generating procedural radio glitch fallback.");
                CachedGlitchWavs.Add(GenerateProceduralGlitchWav(22050, 0.40));
            }
        }

        public static List<AudioSegment> SegmentText(string text)
        {
            var segments = new List<AudioSegment>();
            if (string.IsNullOrWhiteSpace(text)) return segments;

            var matches = GlitchRegex.Matches(text);
            if (matches.Count == 0)
            {
                segments.Add(new AudioSegment(false, text.Trim()));
                return segments;
            }

            int lastIndex = 0;
            foreach (Match match in matches)
            {
                if (match.Index > lastIndex)
                {
                    string pre = text.Substring(lastIndex, match.Index - lastIndex).Trim(' ', '/', '-');
                    if (!string.IsNullOrWhiteSpace(pre))
                    {
                        segments.Add(new AudioSegment(false, pre));
                    }
                }

                segments.Add(new AudioSegment(true, match.Value));
                lastIndex = match.Index + match.Length;
            }

            if (lastIndex < text.Length)
            {
                string post = text.Substring(lastIndex).Trim(' ', '/', '-');
                if (!string.IsNullOrWhiteSpace(post))
                {
                    segments.Add(new AudioSegment(false, post));
                }
            }

            return segments;
        }

        public static byte[] GetGlitchWav()
        {
            EnsureInitialized();

            lock (_initLock)
            {
                if (CachedGlitchWavs.Count == 0)
                {
                    return GenerateProceduralGlitchWav(22050, 0.40);
                }

                int idx = Rnd.Next(CachedGlitchWavs.Count);
                return CachedGlitchWavs[idx];
            }
        }

        public static byte[] SpliceWavs(IEnumerable<byte[]> wavList, int targetSampleRate = 22050)
        {
            var allSamples = new List<short>();

            foreach (var wav in wavList)
            {
                if (wav == null || wav.Length <= 44) continue;

                if (wav[0] != 'R' || wav[1] != 'I' || wav[2] != 'F' || wav[3] != 'F')
                    continue;

                int sampleRate = BitConverter.ToInt32(wav, 24);
                int bitsPerSample = BitConverter.ToInt16(wav, 34);
                int numChannels = BitConverter.ToInt16(wav, 22);

                if (bitsPerSample != 16) continue;

                int headerOffset = -1;
                for (int i = 12; i < wav.Length - 8; i++)
                {
                    if (wav[i] == 'd' && wav[i + 1] == 'a' && wav[i + 2] == 't' && wav[i + 3] == 'a')
                    {
                        headerOffset = i + 8;
                        break;
                    }
                }

                if (headerOffset < 0 || headerOffset >= wav.Length) continue;

                int dataLen = wav.Length - headerOffset;
                int count = dataLen / 2;
                if (count <= 0) continue;

                // Read short samples
                short[] block = new short[count];
                for (int i = 0; i < count; i++)
                {
                    block[i] = BitConverter.ToInt16(wav, headerOffset + i * 2);
                }

                // Smooth junction crossfade (100 samples ~4.5ms) to prevent clicks
                int fadeLen = Math.Min(100, count);
                for (int i = 0; i < fadeLen; i++)
                {
                    float factor = (float)i / fadeLen;
                    block[i] = (short)(block[i] * factor);
                    int endIdx = count - 1 - i;
                    block[endIdx] = (short)(block[endIdx] * factor);
                }

                allSamples.AddRange(block);
            }

            if (allSamples.Count == 0)
            {
                return Array.Empty<byte>();
            }

            // Write standard 16-bit Mono WAV
            int totalBytes = allSamples.Count * 2;
            byte[] result = new byte[44 + totalBytes];

            // RIFF
            result[0] = (byte)'R'; result[1] = (byte)'I'; result[2] = (byte)'F'; result[3] = (byte)'F';
            BitConverter.GetBytes(36 + totalBytes).CopyTo(result, 4);
            result[8] = (byte)'W'; result[9] = (byte)'A'; result[10] = (byte)'V'; result[11] = (byte)'E';

            // fmt 
            result[12] = (byte)'f'; result[13] = (byte)'m'; result[14] = (byte)'t'; result[15] = (byte)' ';
            BitConverter.GetBytes(16).CopyTo(result, 16);          // Subchunk1Size
            BitConverter.GetBytes((short)1).CopyTo(result, 20);    // PCM
            BitConverter.GetBytes((short)1).CopyTo(result, 22);    // Mono
            BitConverter.GetBytes(targetSampleRate).CopyTo(result, 24); // SampleRate
            BitConverter.GetBytes(targetSampleRate * 2).CopyTo(result, 28); // ByteRate
            BitConverter.GetBytes((short)2).CopyTo(result, 32);    // BlockAlign
            BitConverter.GetBytes((short)16).CopyTo(result, 34);   // BitsPerSample

            // data
            result[36] = (byte)'d'; result[37] = (byte)'a'; result[38] = (byte)'t'; result[39] = (byte)'a';
            BitConverter.GetBytes(totalBytes).CopyTo(result, 40);

            for (int i = 0; i < allSamples.Count; i++)
            {
                BitConverter.GetBytes(allSamples[i]).CopyTo(result, 44 + i * 2);
            }

            return result;
        }

        public static byte[] GenerateProceduralGlitchWav(int sampleRate, double durationSec)
        {
            int numSamples = (int)(sampleRate * durationSec);
            short[] pcm = new short[numSamples];
            var rnd = new Random(42);

            // Synthesize bandpassed white noise with burst flutter
            double b0 = 0.2, b1 = 0.0, b2 = -0.2, a1 = -1.2, a2 = 0.6;
            double x1 = 0, x2 = 0, y1 = 0, y2 = 0;

            for (int i = 0; i < numSamples; i++)
            {
                double white = (rnd.NextDouble() * 2.0 - 1.0);
                // Bandpass IIR filter around 1800 Hz
                double filtered = b0 * white + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
                x2 = x1; x1 = white;
                y2 = y1; y1 = filtered;

                // Envelope: burst attack, crackle flutter, quick decay
                double progress = (double)i / numSamples;
                double env = Math.Exp(-progress * 5.0) * (0.8 + 0.2 * Math.Sin(progress * 60.0));
                if (progress < 0.05) env *= (progress / 0.05);

                pcm[i] = (short)Math.Clamp(filtered * env * 28000.0, -32767.0, 32767.0);
            }

            int totalBytes = numSamples * 2;
            byte[] result = new byte[44 + totalBytes];

            result[0] = (byte)'R'; result[1] = (byte)'I'; result[2] = (byte)'F'; result[3] = (byte)'F';
            BitConverter.GetBytes(36 + totalBytes).CopyTo(result, 4);
            result[8] = (byte)'W'; result[9] = (byte)'A'; result[10] = (byte)'V'; result[11] = (byte)'E';

            result[12] = (byte)'f'; result[13] = (byte)'m'; result[14] = (byte)'t'; result[15] = (byte)' ';
            BitConverter.GetBytes(16).CopyTo(result, 16);
            BitConverter.GetBytes((short)1).CopyTo(result, 20);
            BitConverter.GetBytes((short)1).CopyTo(result, 22);
            BitConverter.GetBytes(sampleRate).CopyTo(result, 24);
            BitConverter.GetBytes(sampleRate * 2).CopyTo(result, 28);
            BitConverter.GetBytes((short)2).CopyTo(result, 32);
            BitConverter.GetBytes((short)16).CopyTo(result, 34);

            result[36] = (byte)'d'; result[37] = (byte)'a'; result[38] = (byte)'t'; result[39] = (byte)'a';
            BitConverter.GetBytes(totalBytes).CopyTo(result, 40);

            for (int i = 0; i < numSamples; i++)
            {
                BitConverter.GetBytes(pcm[i]).CopyTo(result, 44 + i * 2);
            }

            return result;
        }
    }
}
