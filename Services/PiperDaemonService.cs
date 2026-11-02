using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace NMS_Reader.Services
{
    public static class PiperDaemonService
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern uint GetShortPathName(string lpszLongPath, StringBuilder lpszShortPath, uint cchBuffer);

        private static string ToSafePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            try
            {
                var sb = new StringBuilder(1024);
                if (File.Exists(path) || Directory.Exists(path))
                {
                    uint res = GetShortPathName(path, sb, (uint)sb.Capacity);
                    if (res > 0) return sb.ToString();
                }
                else
                {
                    string? dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    {
                        uint res = GetShortPathName(dir, sb, (uint)sb.Capacity);
                        if (res > 0) return Path.Combine(sb.ToString(), Path.GetFileName(path));
                    }
                }
            }
            catch { }
            return path;
        }

        private static readonly SemaphoreSlim _gate = new(1, 1);
        private static Process? _daemonProc;
        private static StreamWriter? _daemonWriter;
        private static StreamReader? _daemonReader;

        private static string? _currentModelPath;
        private static double _currentRate = 1.0;
        private static double _currentNoiseScale = 0.67;
        private static double _currentSentenceSilence = 0.25;

        public static bool IsRunning => _daemonProc != null && !_daemonProc.HasExited;

        private static bool EnsureDaemonStarted(string modelPath, string? configPath, double rate, double noiseScale, double sentenceSilence)
        {
            double effectiveRate = Math.Clamp(rate, 0.6, 2.0);

            // Re-use warm process if same model and parameters
            if (_daemonProc != null && !_daemonProc.HasExited &&
                string.Equals(_currentModelPath, modelPath, StringComparison.OrdinalIgnoreCase) &&
                Math.Abs(_currentRate - effectiveRate) < 0.05 &&
                Math.Abs(_currentNoiseScale - noiseScale) < 0.05)
            {
                return true;
            }

            StopDaemonInternal();

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string piperExe = Path.Combine(baseDir, "piper", "piper.exe");
            if (!File.Exists(piperExe)) return false;

            string safePiper = ToSafePath(piperExe);
            string safeModel = ToSafePath(modelPath);
            string safeConfig = !string.IsNullOrEmpty(configPath)
                ? ToSafePath(configPath)
                : ToSafePath($"{modelPath}.json");

            string espeakDir = Path.Combine(baseDir, "piper", "espeak-ng-data");
            string safeEspeak = Directory.Exists(espeakDir) ? ToSafePath(espeakDir) : string.Empty;

            double lengthScale = 1.0 / effectiveRate;
            string ns = Math.Clamp(noiseScale, 0.1, 1.2).ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
            string ss = Math.Clamp(sentenceSilence, 0.05, 1.5).ToString("F2", System.Globalization.CultureInfo.InvariantCulture);

            var sbArgs = new StringBuilder();
            sbArgs.Append($"-m \"{safeModel}\" -c \"{safeConfig}\" ");
            if (!string.IsNullOrEmpty(safeEspeak))
            {
                sbArgs.Append($"--espeak_data \"{safeEspeak}\" ");
            }
            sbArgs.Append($"--length_scale {lengthScale.ToString(System.Globalization.CultureInfo.InvariantCulture)} ");
            sbArgs.Append($"--noise_scale {ns} ");
            sbArgs.Append($"--sentence_silence {ss} ");
            sbArgs.Append("--json-input");

            var psi = new ProcessStartInfo
            {
                FileName = safePiper,
                Arguments = sbArgs.ToString(),
                WorkingDirectory = Path.GetDirectoryName(safePiper),
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            try
            {
                var sw = Stopwatch.StartNew();
                _daemonProc = Process.Start(psi);
                if (_daemonProc == null || _daemonProc.HasExited)
                {
                    StopDaemonInternal();
                    return false;
                }

                _daemonWriter = new StreamWriter(_daemonProc.StandardInput.BaseStream, new UTF8Encoding(false));
                _daemonReader = new StreamReader(_daemonProc.StandardOutput.BaseStream, new UTF8Encoding(false));

                _currentModelPath = modelPath;
                _currentRate = effectiveRate;
                _currentNoiseScale = noiseScale;
                _currentSentenceSilence = sentenceSilence;

                Debug.WriteLine($"[PiperDaemon] Resident Piper worker started for {Path.GetFileName(modelPath)} in {sw.ElapsedMilliseconds} ms");
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[PiperDaemon] Failed to start resident worker: {ex.Message}");
                StopDaemonInternal();
                return false;
            }
        }

        public static async Task<byte[]?> SynthesizeAsync(string text, string modelPath, string? configPath, double rate, double noiseScale, double sentenceSilence, CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(text) || token.IsCancellationRequested) return null;

            await _gate.WaitAsync(token);
            string tempWav = Path.Combine(Path.GetTempPath(), $"nms_piper_{Guid.NewGuid():N}.wav");

            try
            {
                if (!EnsureDaemonStarted(modelPath, configPath, rate, noiseScale, sentenceSilence))
                {
                    return null;
                }

                var req = new { text = text, output_file = tempWav };
                string jsonLine = JsonSerializer.Serialize(req);

                var sw = Stopwatch.StartNew();
                await _daemonWriter!.WriteLineAsync(jsonLine.AsMemory(), token);
                await _daemonWriter.FlushAsync();

                // Piper prints output_file path to stdout when completed
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
                cts.CancelAfter(3000); // 3 sec timeout guard

                var readTask = _daemonReader!.ReadLineAsync(cts.Token).AsTask();
                string? completedLine = await readTask;

                if (string.IsNullOrEmpty(completedLine) && (_daemonProc == null || _daemonProc.HasExited))
                {
                    Debug.WriteLine("[PiperDaemon] Resident worker exited unexpectedly.");
                    StopDaemonInternal();
                    return null;
                }

                if (File.Exists(tempWav))
                {
                    byte[] bytes = await File.ReadAllBytesAsync(tempWav, token);
                    Debug.WriteLine($"[PiperDaemon] Synthesized '{text}' in {sw.ElapsedMilliseconds} ms ({bytes.Length} bytes)");
                    return bytes.Length > 44 ? bytes : null;
                }
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[PiperDaemon] Synthesis error: {ex.Message}");
                StopDaemonInternal();
            }
            finally
            {
                try { if (File.Exists(tempWav)) File.Delete(tempWav); } catch { }
                _gate.Release();
            }

            return null;
        }

        public static void StopDaemon()
        {
            _gate.Wait();
            try
            {
                StopDaemonInternal();
            }
            finally
            {
                _gate.Release();
            }
        }

        private static void StopDaemonInternal()
        {
            try
            {
                if (_daemonWriter != null)
                {
                    try { _daemonWriter.Close(); } catch { }
                    _daemonWriter = null;
                }
                if (_daemonReader != null)
                {
                    try { _daemonReader.Close(); } catch { }
                    _daemonReader = null;
                }
                if (_daemonProc != null)
                {
                    if (!_daemonProc.HasExited)
                    {
                        try
                        {
                            if (!_daemonProc.WaitForExit(300))
                            {
                                _daemonProc.Kill();
                            }
                        }
                        catch { }
                    }
                    _daemonProc.Dispose();
                    _daemonProc = null;
                }
            }
            catch { }

            _currentModelPath = null;
        }
    }
}
