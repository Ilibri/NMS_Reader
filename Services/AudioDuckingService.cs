using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace NMS_Reader.Services
{
    #region COM Interfaces for WASAPI CoreAudio
    [ComImport]
    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    internal class MMDeviceEnumeratorComObject { }

    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        int NotImpl1();
        [PreserveSig]
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppDevice);
    }

    [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
    }

    [Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionManager2
    {
        int NotImpl1();
        int NotImpl2();
        [PreserveSig]
        int GetSessionEnumerator(out IAudioSessionEnumerator SessionEnum);
    }

    [Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionEnumerator
    {
        [PreserveSig]
        int GetCount(out int SessionCount);
        [PreserveSig]
        int GetSession(int SessionIndex, out IAudioSessionControl Session);
    }

    [Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionControl
    {
        int NotImpl1();
        int NotImpl2();
        int NotImpl3();
        int NotImpl4();
        int NotImpl5();
        int NotImpl6();
        int NotImpl7();
        int NotImpl8();
        int NotImpl9();
    }

    [Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionControl2
    {
        // 9 methods of IAudioSessionControl
        int NotImpl1();
        int NotImpl2();
        int NotImpl3();
        int NotImpl4();
        int NotImpl5();
        int NotImpl6();
        int NotImpl7();
        int NotImpl8();
        int NotImpl9();

        // IAudioSessionControl2 methods
        int NotImpl10();
        int NotImpl11();
        [PreserveSig]
        int GetProcessId(out uint pRetVal);
    }

    [Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISimpleAudioVolume
    {
        [PreserveSig]
        int SetMasterVolume(float fLevel, ref Guid EventContext);
        [PreserveSig]
        int GetMasterVolume(out float pfLevel);
        [PreserveSig]
        int SetMute(bool bMute, ref Guid EventContext);
        [PreserveSig]
        int GetMute(out bool pbMute);
    }
    #endregion

    /// <summary>
    /// Smoothly ducks game audio (NMS.exe) during voice readout, eliminating clash between dialogue and sound effects.
    /// Uses low-overhead WASAPI CoreAudio session manipulation without affecting reader speech or other apps.
    /// </summary>
    public static class AudioDuckingService
    {
        private static readonly object _lock = new();
        private static int _duckRefCount = 0;
        private static float? _originalVolume = null;
        private static float _currentVolume = 1.0f;
        private static CancellationTokenSource? _fadeCts = null;

        public static bool Enabled { get; set; } = true;
        public static float DuckTargetFraction { get; set; } = 0.35f; // 35% of normal volume

        /// <summary>
        /// Request game audio ducking for active speech playback.
        /// Multiple concurrent calls increment reference count; ducking begins immediately on first request.
        /// </summary>
        public static void Duck(float? customTargetFraction = null)
        {
            if (!Enabled) return;

            lock (_lock)
            {
                _duckRefCount++;
                if (_duckRefCount > 1)
                {
                    // Already ducked or ducking in progress; cancel any pending release
                    _fadeCts?.Cancel();
                    _fadeCts = null;
                    return;
                }

                _fadeCts?.Cancel();
                _fadeCts = new CancellationTokenSource();
                var token = _fadeCts.Token;

                float target = customTargetFraction ?? DuckTargetFraction;
                Task.Run(() => PerformDuckAsync(target, 70, token), token);
            }
        }

        /// <summary>
        /// Release game audio ducking. Waits a short hold interval (260ms) to prevent pumping between sentences.
        /// </summary>
        public static void Unduck()
        {
            if (!Enabled) return;

            lock (_lock)
            {
                if (_duckRefCount > 0)
                {
                    _duckRefCount--;
                }

                if (_duckRefCount > 0)
                {
                    // Speech still active on another sentence or segment
                    return;
                }

                _fadeCts?.Cancel();
                _fadeCts = new CancellationTokenSource();
                var token = _fadeCts.Token;

                Task.Run(() => PerformUnduckWithHoldAsync(250, 260, token), token);
            }
        }

        /// <summary>
        /// Instantly restores original game audio volume synchronously (called on exit, stop, or reset).
        /// </summary>
        public static void ForceRestore()
        {
            lock (_lock)
            {
                _duckRefCount = 0;
                _fadeCts?.Cancel();
                _fadeCts = null;

                if (_originalVolume.HasValue)
                {
                    try
                    {
                        SetNmsMasterVolume(_originalVolume.Value);
                        _currentVolume = _originalVolume.Value;
                    }
                    catch { }
                    _originalVolume = null;
                }
            }
        }

        private static async Task PerformDuckAsync(float targetFraction, int fadeDurationMs, CancellationToken token)
        {
            try
            {
                float? liveVol = GetNmsMasterVolume();
                if (!liveVol.HasValue) return; // NMS not running or not playing audio

                lock (_lock)
                {
                    if (!_originalVolume.HasValue)
                    {
                        _originalVolume = liveVol.Value;
                        _currentVolume = liveVol.Value;
                    }
                }

                float orig = _originalVolume!.Value;
                float targetVol = Math.Clamp(orig * targetFraction, 0.05f, orig);
                float startVol = _currentVolume;

                int steps = Math.Max(5, fadeDurationMs / 10);
                int stepDelay = fadeDurationMs / steps;

                for (int i = 1; i <= steps; i++)
                {
                    if (token.IsCancellationRequested) return;

                    float t = (float)i / steps;
                    // Smooth ease-out curve
                    float factor = (float)Math.Sin(t * Math.PI * 0.5);
                    float vol = startVol + (targetVol - startVol) * factor;

                    SetNmsMasterVolume(vol);
                    _currentVolume = vol;

                    await Task.Delay(stepDelay, token);
                }

                SetNmsMasterVolume(targetVol);
                _currentVolume = targetVol;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AudioDucking] Error ducking: {ex.Message}");
            }
        }

        private static async Task PerformUnduckWithHoldAsync(int holdMs, int fadeDurationMs, CancellationToken token)
        {
            try
            {
                // Hold delay prevents rapid volume pumping between sequential dialogue sentences
                if (holdMs > 0)
                {
                    await Task.Delay(holdMs, token);
                }

                if (token.IsCancellationRequested) return;

                float targetVol;
                lock (_lock)
                {
                    if (!_originalVolume.HasValue) return;
                    targetVol = _originalVolume.Value;
                }

                float startVol = _currentVolume;
                int steps = Math.Max(8, fadeDurationMs / 15);
                int stepDelay = fadeDurationMs / steps;

                for (int i = 1; i <= steps; i++)
                {
                    if (token.IsCancellationRequested) return;

                    float t = (float)i / steps;
                    // Smooth sine ease-in-out curve
                    float factor = 0.5f * (1.0f - (float)Math.Cos(t * Math.PI));
                    float vol = startVol + (targetVol - startVol) * factor;

                    SetNmsMasterVolume(vol);
                    _currentVolume = vol;

                    await Task.Delay(stepDelay, token);
                }

                SetNmsMasterVolume(targetVol);
                _currentVolume = targetVol;

                lock (_lock)
                {
                    if (_duckRefCount == 0)
                    {
                        _originalVolume = null;
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AudioDucking] Error restoring: {ex.Message}");
            }
        }

        #region WASAPI Audio Session Helper
        private static ISimpleAudioVolume? FindNmsAudioVolume()
        {
            IMMDeviceEnumerator? enumerator = null;
            IMMDevice? device = null;
            IAudioSessionManager2? mgr = null;
            IAudioSessionEnumerator? sessionEnum = null;

            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                int hr = enumerator.GetDefaultAudioEndpoint(0 /* eRender */, 1 /* eMultimedia */, out device);
                if (hr != 0 || device == null) return null;

                var iid = typeof(IAudioSessionManager2).GUID;
                hr = device.Activate(ref iid, 1 /* CLSCTX_INPROC_SERVER */, IntPtr.Zero, out var mgrObj);
                if (hr != 0 || mgrObj == null) return null;
                mgr = (IAudioSessionManager2)mgrObj;

                hr = mgr.GetSessionEnumerator(out sessionEnum);
                if (hr != 0 || sessionEnum == null) return null;

                sessionEnum.GetCount(out int count);

                for (int i = 0; i < count; i++)
                {
                    sessionEnum.GetSession(i, out var session);
                    if (session is IAudioSessionControl2 ctl2)
                    {
                        ctl2.GetProcessId(out uint pid);
                        if (pid > 0)
                        {
                            try
                            {
                                var proc = Process.GetProcessById((int)pid);
                                string name = proc.ProcessName;
                                if (name.Equals("NMS", StringComparison.OrdinalIgnoreCase) ||
                                    name.IndexOf("No Man", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    if (session is ISimpleAudioVolume vol)
                                    {
                                        return vol;
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AudioDucking] Session enumeration error: {ex.Message}");
            }
            finally
            {
                if (sessionEnum != null) try { Marshal.ReleaseComObject(sessionEnum); } catch { }
                if (mgr != null) try { Marshal.ReleaseComObject(mgr); } catch { }
                if (device != null) try { Marshal.ReleaseComObject(device); } catch { }
                if (enumerator != null) try { Marshal.ReleaseComObject(enumerator); } catch { }
            }

            return null;
        }

        private static float? GetNmsMasterVolume()
        {
            var vol = FindNmsAudioVolume();
            if (vol == null) return null;

            int hr = vol.GetMasterVolume(out float level);
            return hr == 0 ? level : null;
        }

        private static void SetNmsMasterVolume(float level)
        {
            var vol = FindNmsAudioVolume();
            if (vol == null) return;

            Guid ctx = Guid.Empty;
            vol.SetMasterVolume(Math.Clamp(level, 0.0f, 1.0f), ref ctx);
        }
        #endregion
    }
}
