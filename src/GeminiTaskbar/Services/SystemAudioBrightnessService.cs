using System.Runtime.InteropServices;

namespace GeminiTaskbar.Services;

/// <summary>
/// Dependency-free Windows master audio (CoreAudio COM) and display brightness (WMI) controller.
/// </summary>
public static class SystemAudioBrightnessService
{
    private const int ERender = 0;
    private const int ERoleMultimedia = 1;
    private static readonly Guid ClsidMMDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");

    public static bool TrySetMasterVolume(int percent, out string? errorMessage)
    {
        errorMessage = null;
        int clamped = Math.Clamp(percent, 0, 100);
        float scalar = clamped / 100.0f;

        IAudioEndpointVolume? volume = null;
        try
        {
            volume = GetEndpointVolume();
            if (volume is null)
            {
                errorMessage = "Varsayılan ses çıkış aygıtı bulunamadı.";
                return false;
            }

            Guid ctx = Guid.Empty;
            int hr = volume.SetMasterVolumeLevelScalar(scalar, ref ctx);
            if (hr != 0)
            {
                errorMessage = $"Ses seviyesi ayarlanamadı (HRESULT: 0x{hr:X8}).";
                return false;
            }

            if (clamped > 0)
            {
                _ = volume.SetMute(false, ref ctx);
            }

            return true;
        }
        catch (Exception ex)
        {
            errorMessage = $"Ses ayarı başarısız: {ex.Message}";
            return false;
        }
        finally
        {
            if (volume is not null)
            {
                Marshal.ReleaseComObject(volume);
            }
        }
    }

    public static bool TrySetMute(bool mute, out string? errorMessage)
    {
        errorMessage = null;
        IAudioEndpointVolume? volume = null;
        try
        {
            volume = GetEndpointVolume();
            if (volume is null)
            {
                errorMessage = "Varsayılan ses çıkış aygıtı bulunamadı.";
                return false;
            }

            Guid ctx = Guid.Empty;
            int hr = volume.SetMute(mute, ref ctx);
            if (hr != 0)
            {
                errorMessage = $"Sessiz durumu ayarlanamadı (HRESULT: 0x{hr:X8}).";
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            errorMessage = $"Ses kapatma/açma başarısız: {ex.Message}";
            return false;
        }
        finally
        {
            if (volume is not null)
            {
                Marshal.ReleaseComObject(volume);
            }
        }
    }

    public static bool TryAdjustMasterVolume(int deltaPercent, out int newPercent, out string? errorMessage)
    {
        newPercent = 0;
        errorMessage = null;
        IAudioEndpointVolume? volume = null;
        try
        {
            volume = GetEndpointVolume();
            if (volume is null)
            {
                errorMessage = "Varsayılan ses çıkış aygıtı bulunamadı.";
                return false;
            }

            int hrGet = volume.GetMasterVolumeLevelScalar(out float current);
            if (hrGet != 0)
            {
                errorMessage = $"Mevcut ses seviyesi okunamadı (HRESULT: 0x{hrGet:X8}).";
                return false;
            }

            newPercent = Math.Clamp((int)Math.Round(current * 100.0f) + deltaPercent, 0, 100);
            Guid ctx = Guid.Empty;
            int hrSet = volume.SetMasterVolumeLevelScalar(newPercent / 100.0f, ref ctx);
            if (hrSet != 0)
            {
                errorMessage = $"Ses seviyesi güncellenemedi (HRESULT: 0x{hrSet:X8}).";
                return false;
            }

            if (deltaPercent > 0 && newPercent > 0)
            {
                _ = volume.SetMute(false, ref ctx);
            }

            return true;
        }
        catch (Exception ex)
        {
            errorMessage = $"Ses güncelleme başarısız: {ex.Message}";
            return false;
        }
        finally
        {
            if (volume is not null)
            {
                Marshal.ReleaseComObject(volume);
            }
        }
    }

    public static bool TryGetMasterVolume(out int percent, out bool isMuted, out string? errorMessage)
    {
        percent = 0;
        isMuted = false;
        errorMessage = null;
        IAudioEndpointVolume? volume = null;
        try
        {
            volume = GetEndpointVolume();
            if (volume is null)
            {
                errorMessage = "Varsayılan ses çıkış aygıtı bulunamadı.";
                return false;
            }

            int hrVol = volume.GetMasterVolumeLevelScalar(out float current);
            int hrMute = volume.GetMute(out bool muted);
            if (hrVol != 0)
            {
                errorMessage = $"Ses seviyesi okunamadı (HRESULT: 0x{hrVol:X8}).";
                return false;
            }

            percent = Math.Clamp((int)Math.Round(current * 100.0f), 0, 100);
            isMuted = hrMute == 0 && muted;
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = $"Ses okunamadı: {ex.Message}";
            return false;
        }
        finally
        {
            if (volume is not null)
            {
                Marshal.ReleaseComObject(volume);
            }
        }
    }

    public static bool TryAdjustBrightness(int deltaPercent, out int newPercent, out string? errorMessage)
    {
        newPercent = 50;
        errorMessage = null;

        if (!TryGetBrightness(out int current, out _))
        {
            current = 50;
        }

        newPercent = Math.Clamp(current + deltaPercent, 0, 100);
        return TrySetBrightness(newPercent, out errorMessage);
    }

    public static bool TryGetBrightness(out int percent, out string? errorMessage)
    {
        percent = 0;
        errorMessage = null;

        try
        {
            Type? locatorType = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
            if (locatorType is not null)
            {
                dynamic locator = Activator.CreateInstance(locatorType)!;
                try
                {
                    dynamic services = locator.ConnectServer(".", @"root\WMI");
                    dynamic instances = services.ExecQuery("SELECT CurrentBrightness FROM WmiMonitorBrightness");
                    foreach (dynamic obj in instances)
                    {
                        try
                        {
                            percent = Math.Clamp((int)Convert.ToByte(obj.CurrentBrightness), 0, 100);
                            Marshal.ReleaseComObject(obj);
                            Marshal.ReleaseComObject(instances);
                            Marshal.ReleaseComObject(services);
                            return true;
                        }
                        catch
                        {
                            Marshal.ReleaseComObject(obj);
                        }
                    }

                    Marshal.ReleaseComObject(instances);
                    Marshal.ReleaseComObject(services);
                }
                finally
                {
                    Marshal.ReleaseComObject(locator);
                }
            }
        }
        catch
        {
            // Fall through.
        }

        errorMessage = "Mevcut ekran parlaklığı okunamadı.";
        return false;
    }

    public static bool TrySetBrightness(int percent, out string? errorMessage)
    {
        errorMessage = null;
        byte target = (byte)Math.Clamp(percent, 0, 100);

        // Laptop internal displays support WMI brightness directly via built-in COM WbemScripting (zero extra packages).
        try
        {
            Type? locatorType = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
            if (locatorType is not null)
            {
                dynamic locator = Activator.CreateInstance(locatorType)!;
                try
                {
                    dynamic services = locator.ConnectServer(".", @"root\WMI");
                    dynamic instances = services.ExecQuery("SELECT * FROM WmiMonitorBrightnessMethods");
                    bool updated = false;
                    foreach (dynamic obj in instances)
                    {
                        try
                        {
                            obj.WmiSetBrightness((uint)1, target);
                            updated = true;
                        }
                        finally
                        {
                            Marshal.ReleaseComObject(obj);
                        }
                    }

                    Marshal.ReleaseComObject(instances);
                    Marshal.ReleaseComObject(services);

                    if (updated)
                    {
                        return true;
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(locator);
                }
            }
        }
        catch
        {
            // Fall through to DDC/CI fallback for supported external monitors.
        }

        // Fallback via DDC/CI (dxva2.dll) for supported external monitors.
        if (TrySetMonitorBrightnessDdc(target))
        {
            return true;
        }

        errorMessage = "Bu ekran için parlaklık kontrolü desteklenmiyor.";
        return false;
    }

    private static bool TrySetMonitorBrightnessDdc(uint targetPercent)
    {
        bool anySet = false;
        try
        {
            EnumDisplayMonitors(
                IntPtr.Zero,
                IntPtr.Zero,
                (IntPtr hMonitor, IntPtr hdc, ref RECT rect, IntPtr data) =>
                {
                    if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) || count == 0)
                    {
                        return true;
                    }

                    var monitors = new PHYSICAL_MONITOR[count];
                    if (!GetPhysicalMonitorsFromHMONITOR(hMonitor, count, monitors))
                    {
                        return true;
                    }

                    try
                    {
                        foreach (var mon in monitors)
                        {
                            if (GetMonitorBrightness(mon.hPhysicalMonitor, out uint min, out _, out uint max) && max > min)
                            {
                                uint scaled = min + (uint)Math.Round((max - min) * (targetPercent / 100.0));
                                if (SetMonitorBrightness(mon.hPhysicalMonitor, scaled))
                                {
                                    anySet = true;
                                }
                            }
                        }
                    }
                    finally
                    {
                        _ = DestroyPhysicalMonitors(count, monitors);
                    }

                    return true;
                },
                IntPtr.Zero);
        }
        catch
        {
            return false;
        }

        return anySet;
    }

    private static IAudioEndpointVolume? GetEndpointVolume()
    {
        Type? enumeratorType = Type.GetTypeFromCLSID(ClsidMMDeviceEnumerator);
        if (enumeratorType is null)
        {
            return null;
        }

        object? enumeratorObj = Activator.CreateInstance(enumeratorType);
        if (enumeratorObj is not IMMDeviceEnumerator enumerator)
        {
            return null;
        }

        IMMDevice? device = null;
        try
        {
            int hr = enumerator.GetDefaultAudioEndpoint(ERender, ERoleMultimedia, out device);
            if (hr != 0 || device is null)
            {
                return null;
            }

            Guid iid = typeof(IAudioEndpointVolume).GUID;
            hr = device.Activate(ref iid, 0x17 /* CLSCTX_ALL */, IntPtr.Zero, out object? obj);
            return hr == 0 ? obj as IAudioEndpointVolume : null;
        }
        finally
        {
            if (device is not null) Marshal.ReleaseComObject(device);
            Marshal.ReleaseComObject(enumerator);
        }
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object? ppInterface);
    }

    [ComImport]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IntPtr pNotify);
        int UnregisterControlChangeNotify(IntPtr pNotify);
        int GetChannelCount(out int pnChannelCount);
        int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
        int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
        int GetMasterVolumeLevel(out float pfLevelDB);
        int GetMasterVolumeLevelScalar(out float pfLevel);
        int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
        int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
        int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
        int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szPhysicalMonitorDescription;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint pdwNumberOfPhysicalMonitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint dwPhysicalMonitorArraySize, [Out] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, [In] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetMonitorBrightness(IntPtr hMonitor, out uint pdwMinimumBrightness, out uint pdwCurrentBrightness, out uint pdwMaximumBrightness);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool SetMonitorBrightness(IntPtr hMonitor, uint dwNewBrightness);
}
