using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using UpsDeck.Models;

namespace UpsDeck.Services;

/// <summary>
/// Safe monitor brightness controller with smooth cancellable transitions.
/// Strictly adjusts ONLY Luminance/Brightness (DDC/CI VCP 0x10 / SetMonitorBrightness)
/// or Twinkle Tray --Set=N. NEVER touches monitor power state (VCP 0xD6) or OSD.
/// </summary>
public static class MonitorBrightnessService
{
    private const byte VCP_LUMINANCE = 0x10;

    private static readonly object FadeSync = new();
    private static CancellationTokenSource? _fadeCts;
    private static int _lastKnownPercent = -1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szPhysicalMonitorDescription;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, IntPtr lprcMonitor, IntPtr dwData);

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

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool SetVCPFeature(IntPtr hMonitor, byte bVCPCode, uint dwNewValue);

    public static void ApplyBrightnessAsync(AppSettings settings, int percent)
    {
        percent = Math.Clamp(percent, 5, 100);
        double fadeSec = Math.Clamp(settings.BrightnessFadeDurationSeconds, 0.0, 10.0);

        CancellationToken token;
        lock (FadeSync)
        {
            try { _fadeCts?.Cancel(); } catch { }
            try { _fadeCts?.Dispose(); } catch { }
            _fadeCts = new CancellationTokenSource();
            token = _fadeCts.Token;
        }

        Task.Run(() => ApplyBrightnessInternal(settings, percent, fadeSec, token, out _), token);
    }

    public static bool ApplyBrightness(AppSettings settings, int percent, out string statusMessage)
    {
        percent = Math.Clamp(percent, 5, 100);
        double fadeSec = Math.Clamp(settings.BrightnessFadeDurationSeconds, 0.0, 10.0);

        CancellationToken token;
        lock (FadeSync)
        {
            try { _fadeCts?.Cancel(); } catch { }
            try { _fadeCts?.Dispose(); } catch { }
            _fadeCts = new CancellationTokenSource();
            token = _fadeCts.Token;
        }

        return ApplyBrightnessInternal(settings, percent, fadeSec, token, out statusMessage);
    }

    private static bool ApplyBrightnessInternal(AppSettings settings, int targetPercent, double fadeSec, CancellationToken ct, out string statusMessage)
    {
        if (settings.BrightnessProvider == MonitorBrightnessProvider.BuiltInDdcCi)
            return SetBuiltInDdcCiBrightnessSmooth(targetPercent, fadeSec, ct, out statusMessage);

        return SetTwinkleTrayBrightnessSmooth(settings.TwinkleTrayExePath, targetPercent, fadeSec, ct, out statusMessage);
    }

    public static bool SetBuiltInDdcCiBrightness(int percent, out string statusMessage) =>
        SetBuiltInDdcCiBrightnessSmooth(percent, 0.0, CancellationToken.None, out statusMessage);

    private static bool SetBuiltInDdcCiBrightnessSmooth(int targetPercent, double fadeSec, CancellationToken ct, out string statusMessage)
    {
        targetPercent = Math.Clamp(targetPercent, 5, 100);

        var monitors = new List<IntPtr>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMon, _, _, _) =>
        {
            monitors.Add(hMon);
            return true;
        }, IntPtr.Zero);

        var openedGroups = new List<PHYSICAL_MONITOR[]>();
        var handles = new List<(IntPtr Handle, uint Min, uint Max, int StartPct)>();

        try
        {
            foreach (var hMon in monitors)
            {
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint count) || count == 0)
                    continue;

                var phys = new PHYSICAL_MONITOR[count];
                if (!GetPhysicalMonitorsFromHMONITOR(hMon, count, phys))
                    continue;

                openedGroups.Add(phys);
                foreach (var pm in phys)
                {
                    if (GetMonitorBrightness(pm.hPhysicalMonitor, out uint minB, out uint curB, out uint maxB) && maxB > minB)
                    {
                        int curPct = (int)Math.Round((curB - minB) * 100.0 / (maxB - minB));
                        handles.Add((pm.hPhysicalMonitor, minB, maxB, Math.Clamp(curPct, 0, 100)));
                    }
                    else
                    {
                        int fallbackStart = _lastKnownPercent >= 0 ? _lastKnownPercent : targetPercent;
                        handles.Add((pm.hPhysicalMonitor, 0, 100, fallbackStart));
                    }
                }
            }

            if (handles.Count == 0)
            {
                statusMessage = "Не знайдено фізичних DDC/CI моніторів";
                return false;
            }

            int durationMs = (int)Math.Round(fadeSec * 1000.0);
            int maxDelta = 0;
            foreach (var h in handles)
                maxDelta = Math.Max(maxDelta, Math.Abs(targetPercent - h.StartPct));

            // Instant mode or negligible delta
            if (durationMs < 100 || maxDelta <= 1)
            {
                int okCount = ApplyStepToMonitors(handles, targetPercent);
                if (okCount > 0)
                {
                    _lastKnownPercent = targetPercent;
                    statusMessage = $"DDC/CI: {targetPercent}% ({okCount}/{handles.Count})";
                    return true;
                }
                statusMessage = $"Монітор ({handles.Count}) не відповів на DDC/CI — спробуйте Twinkle Tray";
                return false;
            }

            // Smooth DDC/CI ramp (~70ms per I2C write — safe for Samsung Odyssey G7 & standard monitors)
            const int minStepIntervalMs = 70;
            int steps = Math.Clamp(durationMs / minStepIntervalMs, 2, maxDelta);
            int stepDelayMs = Math.Max(minStepIntervalMs, durationMs / steps);

            int[] lastSent = new int[handles.Count];
            for (int i = 0; i < handles.Count; i++)
                lastSent[i] = handles[i].StartPct;

            int anyOk = 0;
            var sw = Stopwatch.StartNew();

            for (int s = 1; s <= steps; s++)
            {
                if (ct.IsCancellationRequested)
                {
                    statusMessage = "Brightness fade cancelled";
                    return true;
                }

                double t = (double)s / steps;
                // Smooth cubic ease-in-out
                double eased = t * t * (3.0 - 2.0 * t);

                for (int i = 0; i < handles.Count; i++)
                {
                    var m = handles[i];
                    int val = (s == steps)
                        ? targetPercent
                        : Math.Clamp((int)Math.Round(m.StartPct + (targetPercent - m.StartPct) * eased), 5, 100);

                    if (val == lastSent[i] && s != steps) continue;
                    lastSent[i] = val;

                    uint scaled = m.Min + (uint)Math.Round((m.Max - m.Min) * (val / 100.0));
                    bool ok = SetMonitorBrightness(m.Handle, scaled);
                    if (!ok)
                        ok = SetVCPFeature(m.Handle, VCP_LUMINANCE, (uint)val);

                    if (ok)
                    {
                        anyOk++;
                        _lastKnownPercent = val;
                    }
                }

                if (s < steps)
                {
                    int expectedMs = s * stepDelayMs;
                    int waitMs = expectedMs - (int)sw.ElapsedMilliseconds;
                    if (waitMs > 5)
                    {
                        if (ct.WaitHandle.WaitOne(waitMs))
                        {
                            statusMessage = "Brightness fade cancelled";
                            return true;
                        }
                    }
                }
            }

            if (anyOk > 0)
            {
                _lastKnownPercent = targetPercent;
                statusMessage = $"DDC/CI: {targetPercent}% ({fadeSec:0.#}s)";
                return true;
            }

            statusMessage = $"Монітор ({handles.Count}) не відповів на DDC/CI — спробуйте Twinkle Tray";
            return false;
        }
        finally
        {
            foreach (var group in openedGroups)
            {
                try { DestroyPhysicalMonitors((uint)group.Length, group); } catch { }
            }
        }
    }

    private static int ApplyStepToMonitors(List<(IntPtr Handle, uint Min, uint Max, int StartPct)> handles, int percent)
    {
        int updated = 0;
        foreach (var m in handles)
        {
            uint scaled = m.Min + (uint)Math.Round((m.Max - m.Min) * (percent / 100.0));
            bool ok = SetMonitorBrightness(m.Handle, scaled);
            if (!ok)
                ok = SetVCPFeature(m.Handle, VCP_LUMINANCE, (uint)percent);
            if (ok) updated++;
        }
        return updated;
    }

    private static bool SetTwinkleTrayBrightnessSmooth(string exePath, int targetPercent, double fadeSec, CancellationToken ct, out string statusMessage)
    {
        targetPercent = Math.Clamp(targetPercent, 5, 100);
        int durationMs = (int)Math.Round(fadeSec * 1000.0);

        // If instant or no known starting brightness, invoke once directly
        if (durationMs < 350 || _lastKnownPercent < 0 || Math.Abs(targetPercent - _lastKnownPercent) <= 4)
        {
            bool ok = SetTwinkleTrayBrightness(exePath, targetPercent, out statusMessage);
            if (ok) _lastKnownPercent = targetPercent;
            return ok;
        }

        // Gentle 2..6 step ramp (>= 400ms apart so we don't spam Electron process spawns)
        int startPct = _lastKnownPercent;
        int steps = Math.Clamp(durationMs / 400, 2, 6);
        int delayMs = Math.Max(350, durationMs / steps);
        bool lastOk = false;
        statusMessage = "";

        for (int s = 1; s <= steps; s++)
        {
            if (ct.IsCancellationRequested) return true;
            double t = (double)s / steps;
            int val = (s == steps)
                ? targetPercent
                : Math.Clamp((int)Math.Round(startPct + (targetPercent - startPct) * t), 5, 100);

            lastOk = SetTwinkleTrayBrightness(exePath, val, out statusMessage);
            if (!lastOk) return false;
            _lastKnownPercent = val;

            if (s < steps && ct.WaitHandle.WaitOne(delayMs))
                return true;
        }
        return lastOk;
    }

    public static string FindTwinkleTrayExe()
    {
        // 1. Check already-running Twinkle Tray process (works for BOTH Store and normal install!)
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.ProcessName.Contains("Twinkle Tray", StringComparison.OrdinalIgnoreCase))
                    {
                        string? path = p.MainModule?.FileName;
                        if (!string.IsNullOrEmpty(path) && File.Exists(path))
                            return path;
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }
        }
        catch { }

        // 2. Standard desktop / Store alias locations
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] candidates =
        {
            Path.Combine(local, "Programs", "twinkle-tray", "Twinkle Tray.exe"),
            Path.Combine(local, "Microsoft", "WindowsApps", "Twinkle Tray.exe"),
            Path.Combine(local, "Microsoft", "WindowsApps", "twinkle-tray.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Twinkle Tray", "Twinkle Tray.exe")
        };
        foreach (var c in candidates)
            if (File.Exists(c)) return c;

        // 3. Microsoft Store package (38002AlexanderFrangos.TwinkleTray) via PowerShell Get-AppxPackage
        try
        {
            var psi = new ProcessStartInfo("powershell.exe",
                "-NoProfile -Command \"(Get-AppxPackage | Where-Object { $_.Name -like '*TwinkleTray*' } | Select-Object -First 1 -ExpandProperty InstallLocation)\"")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            if (p != null)
            {
                string dir = p.StandardOutput.ReadToEnd().Trim();
                p.WaitForExit(3000);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    string[] subPaths =
                    {
                        Path.Combine(dir, "app", "Twinkle Tray.exe"),
                        Path.Combine(dir, "Twinkle Tray.exe")
                    };
                    foreach (var sp in subPaths)
                        if (File.Exists(sp)) return sp;

                    var found = Directory.GetFiles(dir, "Twinkle Tray.exe", SearchOption.AllDirectories);
                    if (found.Length > 0) return found[0];
                }
            }
        }
        catch { }

        return "";
    }

    public static bool SetTwinkleTrayBrightness(string exePath, int percent, out string statusMessage)
    {
        percent = Math.Clamp(percent, 5, 100);
        string path = string.IsNullOrWhiteSpace(exePath) ? FindTwinkleTrayExe() : exePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            statusMessage = "Не знайдено Twinkle Tray.exe (перевірте шлях або перемкніть на Вбудований DDC/CI)";
            return false;
        }

        try
        {
            var psi = new ProcessStartInfo(path, $"--All --Set={percent}")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            Process.Start(psi);
            statusMessage = $"Twinkle Tray: {percent}%";
            return true;
        }
        catch (Exception ex)
        {
            statusMessage = $"Помилка Twinkle Tray: {ex.Message}";
            return false;
        }
    }
}
