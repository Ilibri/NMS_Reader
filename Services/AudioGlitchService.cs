using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace NMS_Reader.Services
{
    public enum SegmentKind
    {
        Speech,
        Glitch,     // kzzzt / кзззт
        VykeenGrah, // Грах! / Grah!
        GekEheu,    // Эхеу! / Eheu!
        AtlasPulse  // 16 // 16 // 16
    }

    public class AudioSegment
    {
        public SegmentKind Kind { get; set; } = SegmentKind.Speech;
        public bool IsGlitch => Kind == SegmentKind.Glitch;
        public bool IsAudioSting => Kind != SegmentKind.Speech;
        public string Text { get; set; } = string.Empty;

        public AudioSegment(SegmentKind kind, string text)
        {
            Kind = kind;
            Text = text;
        }

        public AudioSegment(bool isGlitch, string text)
        {
            Kind = isGlitch ? SegmentKind.Glitch : SegmentKind.Speech;
            Text = text;
        }
    }

    /// <summary>
    /// Service for detecting and splicing authentic audio stings into text:
    /// - Radio interference & static bursts (// kzzzt //)
    /// - Vy'keen guttural warrior roar (Грах! / Grah!)
    /// - Gek avian greeting & chirps (Эхеу! / Eheu!)
    /// - Atlas cosmic pulse & boundary anomalies (16 // 16 // 16)
    /// </summary>
    public static class AudioGlitchService
    {
        private static readonly Regex MasterStingRegex = new(
            @"(?<glitch>(?:\/{1,2}\s*)?(?:\b|\b[_\*\[\(]*)(?:k[tz]+z+t*|к[тз]+з+t*|kzzzt|кзззт|ktzzzt)(?:[_\*\]\)]*\b)?(?:\s*\/{1,2})?)|(?<vykeen>(?:\b|\b[_\*\[\(]*)(?:г+р+а+х+|g+r+a+h+)(?:[_\*\]\)]*\b)?[\!\?]?)|(?<gek>(?:\b|\b[_\*\[\(]*)(?:э+х+е+у+|e+h+e+u+)(?:[_\*\]\)]*\b)?[\!\?]?)|(?<atlas>(?:\b16\b(?:\s*[\/\,\.\-]+\s*\b16\b)+))",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly List<byte[]> CachedGlitchWavs = new();
        private static byte[]? CachedVykeenWav = null;
        private static byte[]? CachedGekWav = null;
        private static byte[]? CachedAtlasWav = null;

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
            CachedVykeenWav = null;
            CachedGekWav = null;
            CachedAtlasWav = null;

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
                        string name = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
                        byte[] bytes = File.ReadAllBytes(file);
                        if (bytes.Length > 44 && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F')
                        {
                            if (name.Contains("vykeen") || name.Contains("grah"))
                            {
                                CachedVykeenWav = bytes;
                                Debug.WriteLine($"[AudioGlitchService] Loaded Vy'keen sting: {Path.GetFileName(file)}");
                            }
                            else if (name.Contains("gek") || name.Contains("eheu"))
                            {
                                CachedGekWav = bytes;
                                Debug.WriteLine($"[AudioGlitchService] Loaded Gek sting: {Path.GetFileName(file)}");
                            }
                            else if (name.Contains("atlas") || name.Contains("pulse"))
                            {
                                CachedAtlasWav = bytes;
                                Debug.WriteLine($"[AudioGlitchService] Loaded Atlas sting: {Path.GetFileName(file)}");
                            }
                            else
                            {
                                CachedGlitchWavs.Add(bytes);
                                Debug.WriteLine($"[AudioGlitchService] Loaded glitch sample: {Path.GetFileName(file)}");
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[AudioGlitchService] Failed to load sample {file}: {ex.Message}");
                    }
                }
            }

            // Fallback generation if disk samples are missing
            if (CachedGlitchWavs.Count == 0)
            {
                CachedGlitchWavs.Add(GenerateProceduralGlitchWav(22050, 0.40));
            }
            if (CachedVykeenWav == null)
            {
                CachedVykeenWav = GenerateProceduralVykeenWav(22050);
            }
            if (CachedGekWav == null)
            {
                CachedGekWav = GenerateProceduralGekWav(22050);
            }
            if (CachedAtlasWav == null)
            {
                CachedAtlasWav = GenerateProceduralAtlasWav(22050);
            }
        }

        public static List<AudioSegment> SegmentText(string text)
        {
            var segments = new List<AudioSegment>();
            if (string.IsNullOrWhiteSpace(text)) return segments;

            var matches = MasterStingRegex.Matches(text);
            if (matches.Count == 0)
            {
                segments.Add(new AudioSegment(SegmentKind.Speech, text.Trim()));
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
                        segments.Add(new AudioSegment(SegmentKind.Speech, pre));
                    }
                }

                SegmentKind kind = SegmentKind.Glitch;
                if (match.Groups["vykeen"].Success) kind = SegmentKind.VykeenGrah;
                else if (match.Groups["gek"].Success) kind = SegmentKind.GekEheu;
                else if (match.Groups["atlas"].Success) kind = SegmentKind.AtlasPulse;

                segments.Add(new AudioSegment(kind, match.Value));
                lastIndex = match.Index + match.Length;
            }

            if (lastIndex < text.Length)
            {
                string post = text.Substring(lastIndex).Trim(' ', '/', '-');
                if (!string.IsNullOrWhiteSpace(post))
                {
                    segments.Add(new AudioSegment(SegmentKind.Speech, post));
                }
            }

            return segments;
        }

        public static byte[] GetStingWav(SegmentKind kind)
        {
            EnsureInitialized();

            lock (_initLock)
            {
                return kind switch
                {
                    SegmentKind.VykeenGrah => CachedVykeenWav ?? GenerateProceduralVykeenWav(22050),
                    SegmentKind.GekEheu => CachedGekWav ?? GenerateProceduralGekWav(22050),
                    SegmentKind.AtlasPulse => CachedAtlasWav ?? GenerateProceduralAtlasWav(22050),
                    _ => GetGlitchWav()
                };
            }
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

                int bitsPerSample = BitConverter.ToInt16(wav, 34);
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

            int totalBytes = allSamples.Count * 2;
            byte[] result = new byte[44 + totalBytes];

            // RIFF
            result[0] = (byte)'R'; result[1] = (byte)'I'; result[2] = (byte)'F'; result[3] = (byte)'F';
            BitConverter.GetBytes(36 + totalBytes).CopyTo(result, 4);
            result[8] = (byte)'W'; result[9] = (byte)'A'; result[10] = (byte)'V'; result[11] = (byte)'E';

            // fmt
            result[12] = (byte)'f'; result[13] = (byte)'m'; result[14] = (byte)'t'; result[15] = (byte)' ';
            BitConverter.GetBytes(16).CopyTo(result, 16);
            BitConverter.GetBytes((short)1).CopyTo(result, 20);
            BitConverter.GetBytes((short)1).CopyTo(result, 22);
            BitConverter.GetBytes(targetSampleRate).CopyTo(result, 24);
            BitConverter.GetBytes(targetSampleRate * 2).CopyTo(result, 28);
            BitConverter.GetBytes((short)2).CopyTo(result, 32);
            BitConverter.GetBytes((short)16).CopyTo(result, 34);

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

            double b0 = 0.2, b1 = 0.0, b2 = -0.2, a1 = -1.2, a2 = 0.6;
            double x1 = 0, x2 = 0, y1 = 0, y2 = 0;

            for (int i = 0; i < numSamples; i++)
            {
                double white = (rnd.NextDouble() * 2.0 - 1.0);
                double filtered = b0 * white + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
                x2 = x1; x1 = white;
                y2 = y1; y1 = filtered;

                double progress = (double)i / numSamples;
                double env = Math.Exp(-progress * 5.0) * (0.8 + 0.2 * Math.Sin(progress * 60.0));
                if (progress < 0.05) env *= (progress / 0.05);

                pcm[i] = (short)Math.Clamp(filtered * env * 28000.0, -32767.0, 32767.0);
            }

            return PackPcmToWav(pcm, sampleRate);
        }

        public static byte[] GenerateProceduralVykeenWav(int sampleRate)
        {
            double duration = 0.48;
            int numSamples = (int)(duration * sampleRate);
            short[] pcm = new short[numSamples];

            double phase1 = 0.0, phase2 = 0.0, phase3 = 0.0;
            double f0 = 92.0;

            for (int i = 0; i < numSamples; i++)
            {
                double t = (double)i / sampleRate;
                double env = t < 0.025 ? (t / 0.025) : Math.Exp(-(t - 0.025) * 6.5);
                double currentF = f0 * (1.15 - 0.25 * (t / duration));

                phase1 += 2.0 * Math.PI * currentF / sampleRate;
                phase2 += 2.0 * Math.PI * (currentF * 2.0) / sampleRate;
                phase3 += 2.0 * Math.PI * (currentF * 3.0) / sampleRate;

                double gravel = Math.Sin(phase1 * 0.5) * 0.35;
                double vocal = Math.Sin(phase1) + 0.6 * Math.Sin(phase2) + 0.35 * Math.Sin(phase3) + gravel;
                double distorted = Math.Tanh(vocal * 2.4) + 0.15 * (vocal * vocal);

                if (t < 0.045)
                {
                    double click = Math.Sin(2.0 * Math.PI * 320.0 * t) * (1.0 - t / 0.045) * 0.8;
                    distorted += click;
                }

                pcm[i] = (short)Math.Clamp(distorted * env * 28000.0, -32767.0, 32767.0);
            }

            return PackPcmToWav(pcm, sampleRate);
        }

        public static byte[] GenerateProceduralGekWav(int sampleRate)
        {
            double duration = 0.38;
            int numSamples = (int)(duration * sampleRate);
            short[] pcm = new short[numSamples];
            double phase = 0.0;

            for (int i = 0; i < numSamples; i++)
            {
                double t = (double)i / sampleRate;
                double env, freq;

                if (t < 0.16)
                {
                    double subT = t;
                    env = Math.Pow(Math.Sin(Math.PI * (subT / 0.16)), 1.5);
                    freq = 1600.0 + 800.0 * (subT / 0.16);
                }
                else if (t < 0.20)
                {
                    env = 0.0;
                    freq = 2000.0;
                }
                else
                {
                    double subT = t - 0.20;
                    env = Math.Pow(Math.Sin(Math.PI * (subT / 0.18)), 1.5) * 0.9;
                    freq = 2100.0 + 700.0 * (subT / 0.18);
                }

                double trill = 0.75 + 0.25 * Math.Sin(2.0 * Math.PI * 38.0 * t);
                phase += 2.0 * Math.PI * freq / sampleRate;
                double val = (Math.Sin(phase) + 0.25 * Math.Sin(phase * 2.0)) * env * trill;

                pcm[i] = (short)Math.Clamp(val * 27000.0, -32767.0, 32767.0);
            }

            return PackPcmToWav(pcm, sampleRate);
        }

        public static byte[] GenerateProceduralAtlasWav(int sampleRate)
        {
            double duration = 0.95;
            int numSamples = (int)(duration * sampleRate);
            short[] pcm = new short[numSamples];

            double phaseSub = 0.0, phaseRes1 = 0.0, phaseRes2 = 0.0;

            for (int i = 0; i < numSamples; i++)
            {
                double t = (double)i / sampleRate;
                double env, subF;

                if (t < 0.12)
                {
                    env = Math.Pow(t / 0.12, 2.0);
                    subF = 65.0;
                }
                else
                {
                    env = Math.Exp(-(t - 0.12) * 4.2);
                    subF = 65.0 - 18.0 * ((t - 0.12) / (duration - 0.12));
                }

                phaseSub += 2.0 * Math.PI * subF / sampleRate;
                double sub = Math.Sin(phaseSub);

                double resEnv = Math.Exp(-t * 5.0);
                phaseRes1 += 2.0 * Math.PI * 264.0 / sampleRate;
                phaseRes2 += 2.0 * Math.PI * 528.0 / sampleRate;
                double res = (Math.Sin(phaseRes1) * 0.4 + Math.Sin(phaseRes2) * 0.25) * resEnv;

                double total = (sub * 0.85 + res * 0.35) * env;
                pcm[i] = (short)Math.Clamp(total * 28000.0, -32767.0, 32767.0);
            }

            return PackPcmToWav(pcm, sampleRate);
        }

        private static byte[] PackPcmToWav(short[] pcm, int sampleRate)
        {
            int totalBytes = pcm.Length * 2;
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

            for (int i = 0; i < pcm.Length; i++)
            {
                BitConverter.GetBytes(pcm[i]).CopyTo(result, 44 + i * 2);
            }

            return result;
        }
    }
}
