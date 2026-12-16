using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using UpsDeck.Models;

namespace UpsDeck.Services;

/// <summary>
/// Safe monitor brightness controller.
/// Strictly adjusts ONLY Luminance/Brightness (DDC/CI VCP 0x10 / SetMonitorBrightness)
/// or Twinkle Tray --Set=N. NEVER touches monitor power state (VCP 0xD6) or OSD.
/// </summary>
public static class MonitorBrightnessService
{
    private const byte VCP_LUMINANCE = 0x10;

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
        Task.Run(() => ApplyBrightness(settings, percent, out _));
    }

    public static bool ApplyBrightness(AppSettings settings, int percent, out string statusMessage)
    {
        percent = Math.Clamp(percent, 5, 100);
        if (settings.BrightnessProvider == MonitorBrightnessProvider.BuiltInDdcCi)
        {
            return SetBuiltInDdcCiBrightness(percent, out statusMessage);
        }

        bool ok = SetTwinkleTrayBrightness(settings.TwinkleTrayExePath, percent, out statusMessage);
        return ok;
    }

    public static bool SetBuiltInDdcCiBrightness(int percent, out string statusMessage)
    {
        percent = Math.Clamp(percent, 5, 100);
        int updated = 0;
        int total = 0;

        var monitors = new List<IntPtr>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMon, _, _, _) =>
        {
            monitors.Add(hMon);
            return true;
        }, IntPtr.Zero);

        foreach (var hMon in monitors)
        {
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint count) || count == 0)
                continue;

            var phys = new PHYSICAL_MONITOR[count];
            if (!GetPhysicalMonitorsFromHMONITOR(hMon, count, phys))
                continue;

            try
            {
                foreach (var pm in phys)
                {
                    total++;
                    bool ok = false;
                    if (GetMonitorBrightness(pm.hPhysicalMonitor, out uint minB, out _, out uint maxB) && maxB > minB)
                    {
                        uint scaled = minB + (uint)Math.Round((maxB - minB) * (percent / 100.0));
                        ok = SetMonitorBrightness(pm.hPhysicalMonitor, scaled);
                    }

                    if (!ok)
                    {
                        // Direct VCP 0x10 (Luminance ONLY — never 0xD6 power!)
                        ok = SetVCPFeature(pm.hPhysicalMonitor, VCP_LUMINANCE, (uint)percent);
                    }

                    if (ok) updated++;
                }
            }
            finally
            {
                DestroyPhysicalMonitors(count, phys);
            }
        }

        if (updated > 0)
        {
            statusMessage = $"DDC/CI: яскравість {percent}% застосовано ({updated}/{total} моніторів)";
            return true;
        }

        statusMessage = total == 0
            ? "Не знайдено фізичних DDC/CI моніторів"
            : $"Монітор ({total}) не відповів на DDC/CI — спробуйте режим Twinkle Tray";
        return false;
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
            statusMessage = $"Twinkle Tray: надіслано яскравість {percent}%";
            return true;
        }
        catch (Exception ex)
        {
            statusMessage = $"Помилка Twinkle Tray: {ex.Message}";
            return false;
        }
    }
}
