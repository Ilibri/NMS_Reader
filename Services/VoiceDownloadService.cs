using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace NMS_Reader.Services
{
    public static class VoiceDownloadService
    {
        private static readonly HttpClient _httpClient = new(new HttpClientHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5
        })
        {
            Timeout = TimeSpan.FromMinutes(10)
        };

        public const string EnglishModelFileName = "en_US-lessac-medium.onnx";
        public const string EnglishConfigFileName = "en_US-lessac-medium.onnx.json";

        private const string EnglishModelUrl = "https://huggingface.co/rhasspy/piper-voices/resolve/v1.0.0/en/en_US/lessac/medium/en_US-lessac-medium.onnx";
        private const string EnglishConfigUrl = "https://huggingface.co/rhasspy/piper-voices/resolve/v1.0.0/en/en_US/lessac/medium/en_US-lessac-medium.onnx.json";

        public static string GetVoicesDirectory()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string dir = Path.Combine(baseDir, "Voices");
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            return dir;
        }

        public static bool IsEnglishVoiceInstalled()
        {
            string dir = GetVoicesDirectory();
            string modelPath = Path.Combine(dir, EnglishModelFileName);
            string cfgPath = Path.Combine(dir, EnglishConfigFileName);

            // Valid if model file exists and is larger than 10 MB
            if (File.Exists(modelPath) && new FileInfo(modelPath).Length > 10 * 1024 * 1024)
            {
                return true;
            }

            return false;
        }

        public static async Task<bool> DownloadEnglishVoiceAsync(IProgress<double>? progress = null, CancellationToken token = default)
        {
            string dir = GetVoicesDirectory();
            string targetModelPath = Path.Combine(dir, EnglishModelFileName);
            string targetConfigPath = Path.Combine(dir, EnglishConfigFileName);

            string tempModelPath = targetModelPath + ".tmp";
            string tempConfigPath = targetConfigPath + ".tmp";

            try
            {
                // 1. Download ONNX neural model file with progress
                using (var response = await _httpClient.GetAsync(EnglishModelUrl, HttpCompletionOption.ResponseHeadersRead, token))
                {
                    response.EnsureSuccessStatusCode();
                    long? totalBytes = response.Content.Headers.ContentLength;

                    using (var contentStream = await response.Content.ReadAsStreamAsync(token))
                    using (var fileStream = new FileStream(tempModelPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                    {
                        byte[] buffer = new byte[81920];
                        long totalRead = 0;
                        int bytesRead;

                        while ((bytesRead = await contentStream.ReadAsync(buffer, 0, buffer.Length, token)) > 0)
                        {
                            await fileStream.WriteAsync(buffer, 0, bytesRead, token);
                            totalRead += bytesRead;

                            if (totalBytes.HasValue && totalBytes.Value > 0)
                            {
                                double p = (double)totalRead / totalBytes.Value;
                                progress?.Report(p);
                            }
                        }
                    }
                }

                // 2. Download ONNX JSON config file
                using (var response = await _httpClient.GetAsync(EnglishConfigUrl, token))
                {
                    response.EnsureSuccessStatusCode();
                    byte[] cfgBytes = await response.Content.ReadAsByteArrayAsync(token);
                    await File.WriteAllBytesAsync(tempConfigPath, cfgBytes, token);
                }

                // Move temp files to destination atomically
                if (File.Exists(targetModelPath)) File.Delete(targetModelPath);
                File.Move(tempModelPath, targetModelPath);

                if (File.Exists(targetConfigPath)) File.Delete(targetConfigPath);
                File.Move(tempConfigPath, targetConfigPath);

                progress?.Report(1.0);
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[VoiceDownloadService] Download error: {ex.Message}");
                try { if (File.Exists(tempModelPath)) File.Delete(tempModelPath); } catch { }
                try { if (File.Exists(tempConfigPath)) File.Delete(tempConfigPath); } catch { }
                throw;
            }
        }
    }
}
