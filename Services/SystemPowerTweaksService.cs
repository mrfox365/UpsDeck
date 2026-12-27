using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;
using UpsDeck.Models;

namespace UpsDeck.Services;

/// <summary>
/// Applies multi-lever PC power-saving profiles safely without admin privileges:
/// - Windows Power Plan (powercfg)
/// - Windows 11 Energy Saver & Power Mode Overlay (Best Power Efficiency / Balanced)
/// - Windows Transparency Effects toggle (saves desktop GPU)
/// - CPU Turbo Boost mode (PERFBOOSTMODE) & Max Processor State (PROCTHROTTLEMAX)
/// - Display Refresh Rate (Hz via ChangeDisplaySettingsEx — keeps current resolution, never touches monitor power)
/// - Display Brightness (DDC/CI VCP 0x10 or Twinkle Tray)
/// - Steam Wallpaper Engine CLI (-control play / pause / stop)
/// </summary>
public static class SystemPowerTweaksService
{
    private static readonly Guid OverlayBestEfficiency = new("961cc777-2547-4f9d-8174-7d86181b8a7a");
    private static readonly Guid OverlayBalanced = Guid.Empty;

    private const string SubEnergySaver = "de830923-a562-41af-a086-e3a2c6bad2da";
    private const string SettingEsThreshold = "e69653ca-cf7f-4f05-aa73-cb833fa90ad4";
    private const string SettingPerfBoost = "be337238-0d82-4146-a960-4f3749d470c7";

    private const int ENUM_CURRENT_SETTINGS = -1;
    private const int DM_DISPLAYFREQUENCY = 0x00400000;
    private const int CDS_UPDATEREGISTRY = 0x00000001;
    private const int DISP_CHANGE_SUCCESSFUL = 0;

    [DllImport("powrprof.dll", EntryPoint = "PowerSetActiveOverlayScheme")]
    private static extern uint PowerSetActiveOverlayScheme(Guid overlaySchemeGuid);

    [DllImport("powrprof.dll", EntryPoint = "PowerGetActualOverlayScheme")]
    private static extern uint PowerGetActualOverlayScheme(out Guid effectiveOverlayGuid);

    public static bool IsBestEfficiencyOverlayActive()
    {
        try
        {
            if (PowerGetActualOverlayScheme(out Guid current) == 0)
                return current == OverlayBestEfficiency;
        }
        catch { }
        return false;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODEW
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
        public ushort dmSpecVersion;
        public ushort dmDriverVersion;
        public ushort dmSize;
        public ushort dmDriverExtra;
        public uint dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public uint dmDisplayOrientation;
        public uint dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel;
        public uint dmPelsWidth;
        public uint dmPelsHeight;
        public uint dmDisplayFlags;
        public uint dmDisplayFrequency;
        public uint dmICMMethod;
        public uint dmICMIntent;
        public uint dmMediaType;
        public uint dmDitherType;
        public uint dmReserved1;
        public uint dmReserved2;
        public uint dmPanningWidth;
        public uint dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettingsW(string? lpszDeviceName, int iModeNum, ref DEVMODEW lpDevMode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsExW(string? lpszDeviceName, ref DEVMODEW lpDevMode, IntPtr hwnd, uint dwflags, IntPtr lParam);

    public static void ApplyProfileAsync(AppSettings settings, PowerProfileConfig profile)
    {
        Task.Run(() => ApplyProfile(settings, profile));
    }

    /// <summary>
    /// Ensures Windows Power Mode overlay, Energy Saver threshold, CPU Turbo Boost, and Max CPU %
    /// match the Normal profile on AC startup (without touching display brightness or Wallpaper Engine).
    /// Prevents leftover CPU boost caps when rebooting on AC after running in LowEco on the same Balanced plan.
    /// </summary>
    public static void EnsureNormalCpuPowerAsync(AppSettings settings)
    {
        Task.Run(() =>
        {
            var normal = settings.GetProfile(PowerProfileId.Normal);
            try
            {
                PowerSetActiveOverlayScheme(normal.WindowsEnergySaver ? OverlayBestEfficiency : OverlayBalanced);
                int esThresh = normal.WindowsEnergySaver ? 100 : 0;
                RunPowerCfg($"/setacvalueindex SCHEME_CURRENT {SubEnergySaver} {SettingEsThreshold} {esThresh}");

                if (normal.CpuBoost != CpuBoostOption.NoChange)
                {
                    int boostVal = normal.CpuBoost switch
                    {
                        CpuBoostOption.Disabled => 0,
                        CpuBoostOption.Efficient => 4,
                        CpuBoostOption.Aggressive => 2,
                        _ => 2
                    };
                    RunPowerCfg($"/setacvalueindex SCHEME_CURRENT SUB_PROCESSOR {SettingPerfBoost} {boostVal}");
                }

                if (normal.MaxCpuPercent >= 30 && normal.MaxCpuPercent <= 100)
                    RunPowerCfg($"/setacvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMAX {normal.MaxCpuPercent}");

                RunPowerCfg("/setactive SCHEME_CURRENT");
            }
            catch { }
        });
    }

    public static void ApplyProfile(AppSettings settings, PowerProfileConfig profile)
    {
        // 1. Windows Power Plan
        if (settings.AutoSwitchPowerPlan && !string.IsNullOrWhiteSpace(profile.PowerPlanGuid))
        {
            PowerControlService.SetPowerPlan(profile.PowerPlanGuid);
        }

        // 2. Windows 11 Energy Saver & Power Mode Overlay
        bool energySaverChanged = false;
        try
        {
            PowerSetActiveOverlayScheme(profile.WindowsEnergySaver ? OverlayBestEfficiency : OverlayBalanced);
            int esThresh = profile.WindowsEnergySaver ? 100 : 0;
            RunPowerCfg($"/setacvalueindex SCHEME_CURRENT {SubEnergySaver} {SettingEsThreshold} {esThresh}");
            energySaverChanged = true;
        }
        catch { }

        // 3. CPU Turbo Boost & Max Processor State
        bool needCommit = energySaverChanged;
        if (profile.CpuBoost != CpuBoostOption.NoChange)
        {
            int boostVal = profile.CpuBoost switch
            {
                CpuBoostOption.Disabled => 0,
                CpuBoostOption.Efficient => 4,
                CpuBoostOption.Aggressive => 2,
                _ => 2
            };
            RunPowerCfg($"/setacvalueindex SCHEME_CURRENT SUB_PROCESSOR {SettingPerfBoost} {boostVal}");
            needCommit = true;
        }

        if (profile.MaxCpuPercent >= 30 && profile.MaxCpuPercent <= 100)
        {
            RunPowerCfg($"/setacvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMAX {profile.MaxCpuPercent}");
            needCommit = true;
        }

        if (needCommit)
        {
            RunPowerCfg("/setactive SCHEME_CURRENT");
        }

        // 4. Windows Transparency Effects (subtle desktop GPU saver)
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize", writable: true);
            key?.SetValue("EnableTransparency", profile.DisableTransparency ? 0 : 1, RegistryValueKind.DWord);
        }
        catch { }

        // 5. Monitor Refresh Rate (e.g., 240Hz -> 120Hz or 60Hz drops GPU idle VRAM draw by 20-40W!)
        if (profile.ApplyRefreshRate && profile.RefreshRateHz >= 30)
        {
            SetPrimaryRefreshRate(profile.RefreshRateHz);
        }

        // 6. Monitor Brightness (safe smooth DDC/CI VCP 0x10 or Twinkle Tray, non-blocking!)
        if (settings.TwinkleTrayEnabled && profile.ApplyBrightness)
        {
            MonitorBrightnessService.ApplyBrightnessAsync(settings, profile.BrightnessPercent);
        }

        // 7. Wallpaper Engine CLI control
        if (settings.WallpaperEngineEnabled && profile.WallpaperAction != WallpaperEngineAction.NoChange)
        {
            ControlWallpaperEngine(settings.WallpaperEngineExePath, profile.WallpaperAction);
        }
    }

    public static List<int> GetSupportedRefreshRates()
    {
        var rates = new HashSet<int>();
        try
        {
            var current = new DEVMODEW { dmSize = (ushort)Marshal.SizeOf<DEVMODEW>() };
            if (!EnumDisplaySettingsW(null, ENUM_CURRENT_SETTINGS, ref current))
                return new List<int>();

            uint curW = current.dmPelsWidth;
            uint curH = current.dmPelsHeight;
            uint curBpp = current.dmBitsPerPel;

            var dm = new DEVMODEW { dmSize = (ushort)Marshal.SizeOf<DEVMODEW>() };
            int idx = 0;
            while (EnumDisplaySettingsW(null, idx++, ref dm))
            {
                if (dm.dmPelsWidth == curW && dm.dmPelsHeight == curH && dm.dmBitsPerPel == curBpp && dm.dmDisplayFrequency >= 30)
                    rates.Add((int)dm.dmDisplayFrequency);
            }
        }
        catch { }
        return rates.OrderBy(r => r).ToList();
    }

    public static int GetCurrentRefreshRate()
    {
        try
        {
            var current = new DEVMODEW { dmSize = (ushort)Marshal.SizeOf<DEVMODEW>() };
            if (EnumDisplaySettingsW(null, ENUM_CURRENT_SETTINGS, ref current))
                return (int)current.dmDisplayFrequency;
        }
        catch { }
        return 60;
    }

    public static bool SetPrimaryRefreshRate(int targetHz)
    {
        try
        {
            var current = new DEVMODEW { dmSize = (ushort)Marshal.SizeOf<DEVMODEW>() };
            if (!EnumDisplaySettingsW(null, ENUM_CURRENT_SETTINGS, ref current))
                return false;

            if ((int)current.dmDisplayFrequency == targetHz)
                return true;

            // Verify targetHz is genuinely supported at current resolution before switching
            var supported = GetSupportedRefreshRates();
            if (!supported.Contains(targetHz))
                return false;

            current.dmDisplayFrequency = (uint)targetHz;
            current.dmFields = DM_DISPLAYFREQUENCY;
            return ChangeDisplaySettingsExW(null, ref current, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero) == DISP_CHANGE_SUCCESSFUL;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Auto-detects official Steam Wallpaper Engine (wallpaper64.exe / wallpaper32.exe)
    /// across running processes, Steam Registry, and all Steam libraryfolders.vdf drives.
    /// </summary>
    public static string FindWallpaperEngineExe()
    {
        // 1. Already-running Wallpaper Engine process (fastest & works regardless of install drive!)
        try
        {
            foreach (var name in new[] { "wallpaper64", "wallpaper32" })
            {
                foreach (var p in Process.GetProcessesByName(name))
                {
                    try
                    {
                        string? path = p.MainModule?.FileName;
                        if (!string.IsNullOrEmpty(path) && File.Exists(path))
                            return path;
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
        }
        catch { }

        // 2. Steam Registry + libraryfolders.vdf scan across all Steam libraries
        var steamRoots = new List<string>();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            var sp = key?.GetValue("SteamPath") as string;
            if (!string.IsNullOrWhiteSpace(sp))
                steamRoots.Add(sp.Replace('/', '\\'));
        }
        catch { }

        steamRoots.Add(@"C:\Program Files (x86)\Steam");
        steamRoots.Add(@"C:\Program Files\Steam");

        var libraryFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in steamRoots)
        {
            if (Directory.Exists(root))
            {
                libraryFolders.Add(root);
                string vdfPath = Path.Combine(root, "steamapps", "libraryfolders.vdf");
                if (File.Exists(vdfPath))
                {
                    try
                    {
                        string vdf = File.ReadAllText(vdfPath);
                        foreach (Match m in Regex.Matches(vdf, @"""path""\s+""([^""]+)"""))
                        {
                            string libPath = m.Groups[1].Value.Replace(@"\\", @"\");
                            if (Directory.Exists(libPath)) libraryFolders.Add(libPath);
                        }
                    }
                    catch { }
                }
            }
        }

        foreach (var lib in libraryFolders)
        {
            foreach (var exeName in new[] { "wallpaper64.exe", "wallpaper32.exe" })
            {
                string candidate = Path.Combine(lib, "steamapps", "common", "wallpaper_engine", exeName);
                if (File.Exists(candidate)) return candidate;
            }
        }

        return "";
    }

    public static bool IsWallpaperEngineRunning()
    {
        try
        {
            return Process.GetProcessesByName("wallpaper64").Length > 0
                || Process.GetProcessesByName("wallpaper32").Length > 0;
        }
        catch { return false; }
    }

    public static bool ControlWallpaperEngine(string exePath, WallpaperEngineAction action)
    {
        if (action == WallpaperEngineAction.NoChange) return true;
        // Only send control commands if Wallpaper Engine is actually running (don't launch it unexpectedly)
        if (!IsWallpaperEngineRunning()) return false;

        string path = string.IsNullOrWhiteSpace(exePath) ? FindWallpaperEngineExe() : exePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;

        string cmd = action switch
        {
            WallpaperEngineAction.Play => "-control play",
            WallpaperEngineAction.Pause => "-control pause",
            WallpaperEngineAction.Stop => "-control stop",
            _ => ""
        };
        if (string.IsNullOrEmpty(cmd)) return false;

        try
        {
            var psi = new ProcessStartInfo(path, cmd)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void RunPowerCfg(string args)
    {
        try
        {
            var psi = new ProcessStartInfo("powercfg.exe", args)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(2500);
        }
        catch { }
    }
}
