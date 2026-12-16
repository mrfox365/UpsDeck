using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using UpsDeck.Models;

namespace UpsDeck.Services;

public sealed class PowerPlanInfo
{
    public string Guid { get; init; } = "";
    public string Name { get; init; } = "";
    public bool IsActive { get; init; }
    public override string ToString() => IsActive ? $"{Name} (активна)" : Name;
}

public static class PowerControlService
{
    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

    private const string AutostartKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string AutostartValueName = "UpsDeck";
    private const string ScheduledTaskName = "UpsDeck_HighPriorityStart";

    public static bool IsHighPriorityTaskInstalled()
    {
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe", $"/Query /TN \"{ScheduledTaskName}\"")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(3000);
            return p?.ExitCode == 0;
        }
        catch { return false; }
    }

    public static StartupPriorityMode DetectStartupMode()
    {
        if (IsHighPriorityTaskInstalled()) return StartupPriorityMode.HighPriority;
        if (IsAutostartEnabled()) return StartupPriorityMode.Normal;
        return StartupPriorityMode.Disabled;
    }

    public static bool ApplyStartupMode(StartupPriorityMode mode, bool startMinimized, out string statusMessage)
    {
        string exe = Environment.ProcessPath ?? "";
        string args = startMinimized ? "--minimized" : "";

        if (mode == StartupPriorityMode.Disabled)
        {
            SetRegistryAutostart(false, false);
            if (IsHighPriorityTaskInstalled())
            {
                if (!RunElevatedSchtasks($"/Delete /TN \"{ScheduledTaskName}\" /F", out string err))
                {
                    statusMessage = err;
                    return false;
                }
            }
            statusMessage = Loc.T("StartupStatusDisabled");
            return true;
        }

        if (mode == StartupPriorityMode.Normal)
        {
            SetRegistryAutostart(true, startMinimized);
            if (IsHighPriorityTaskInstalled())
                RunElevatedSchtasks($"/Delete /TN \"{ScheduledTaskName}\" /F", out _);
            statusMessage = Loc.T("StartupStatusNormal");
            return true;
        }

        // HighPriority: Task Scheduler ONLOGON with Priority=4 (AboveNormal) & zero startup delay (like Wallpaper Engine)
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
        {
            statusMessage = "Executable path not found";
            return false;
        }

        try
        {
            string appDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UpsDeck");
            Directory.CreateDirectory(appDir);
            string xmlPath = Path.Combine(appDir, "high_priority_task.xml");
            string userId = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
            string workDir = Path.GetDirectoryName(exe) ?? appDir;

            string escapedExe = System.Security.SecurityElement.Escape(exe) ?? exe;
            string escapedArgs = System.Security.SecurityElement.Escape(args) ?? "";
            string escapedWorkDir = System.Security.SecurityElement.Escape(workDir) ?? workDir;
            string escapedUser = System.Security.SecurityElement.Escape(userId) ?? userId;

            string xml = $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.4"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <Description>UpsDeck High-Priority Logon Startup (instant launch without Windows Startup Delay)</Description>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
      <UserId>{escapedUser}</UserId>
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id=""Author"">
      <UserId>{escapedUser}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>LeastPrivilege</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>false</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>4</Priority>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{escapedExe}</Command>
      {(string.IsNullOrEmpty(escapedArgs) ? "" : $"<Arguments>{escapedArgs}</Arguments>")}
      <WorkingDirectory>{escapedWorkDir}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>";

            File.WriteAllText(xmlPath, xml, Encoding.Unicode);

            if (!RunElevatedSchtasks($"/Create /TN \"{ScheduledTaskName}\" /XML \"{xmlPath}\" /F", out string err))
            {
                statusMessage = err;
                return false;
            }

            // Remove duplicate HKCU Run entry when Task Scheduler takes over
            SetRegistryAutostart(false, false);
            statusMessage = Loc.T("StartupStatusHigh");
            return true;
        }
        catch (Exception ex)
        {
            statusMessage = ex.Message;
            return false;
        }
    }

    private static bool RunElevatedSchtasks(string arguments, out string error)
    {
        error = "";
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe", arguments)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using var p = Process.Start(psi);
            if (p == null)
            {
                error = "Failed to start schtasks";
                return false;
            }
            p.WaitForExit(15000);
            if (p.ExitCode != 0)
            {
                error = $"Task Scheduler exit code: {p.ExitCode}";
                return false;
            }
            return true;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            error = Loc.T("StartupUacCancelled");
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static void SetAutostart(bool enable, bool startMinimized) => SetRegistryAutostart(enable, startMinimized);

    private static void SetRegistryAutostart(bool enable, bool startMinimized)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(AutostartKeyPath, writable: true);
            if (key == null) return;
            if (enable)
            {
                string exe = Environment.ProcessPath ?? "";
                if (!string.IsNullOrWhiteSpace(exe))
                {
                    string args = startMinimized ? " --minimized" : "";
                    key.SetValue(AutostartValueName, $"\"{exe}\"{args}");
                }
            }
            else
            {
                key.DeleteValue(AutostartValueName, false);
            }
        }
        catch { }
    }

    public static bool IsAutostartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(AutostartKeyPath, false);
            return key?.GetValue(AutostartValueName) != null;
        }
        catch { return false; }
    }

    public static bool CreateDesktopShortcut(out string error)
    {
        error = "";
        try
        {
            string exe = Environment.ProcessPath ?? "";
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
            {
                error = "Executable path not found";
                return false;
            }
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string lnkPath = Path.Combine(desktop, "UpsDeck.lnk");
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null)
            {
                error = "WScript.Shell unavailable";
                return false;
            }
            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic shortcut = shell.CreateShortcut(lnkPath);
            shortcut.TargetPath = exe;
            shortcut.WorkingDirectory = Path.GetDirectoryName(exe) ?? "";
            shortcut.IconLocation = $"{exe},0";
            shortcut.Description = "UpsDeck — UPS & Power Station Monitor";
            shortcut.Save();
            Marshal.FinalReleaseComObject(shortcut);
            Marshal.FinalReleaseComObject(shell);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static List<PowerPlanInfo> GetPowerPlans()
    {
        var list = new List<PowerPlanInfo>();
        try
        {
            var psi = new ProcessStartInfo("powercfg.exe", "/list")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.GetEncoding(866)
            };
            using var p = Process.Start(psi);
            if (p == null) return list;
            string output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(3000);

            var rx = new Regex(@"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\s+\((.+?)\)(\s*\*)?");
            foreach (Match m in rx.Matches(output))
            {
                list.Add(new PowerPlanInfo
                {
                    Guid = m.Groups[1].Value,
                    Name = m.Groups[2].Value.Trim(),
                    IsActive = !string.IsNullOrWhiteSpace(m.Groups[3].Value)
                });
            }
        }
        catch { }
        return list;
    }

    public static bool SetPowerPlan(string guid)
    {
        if (string.IsNullOrWhiteSpace(guid)) return false;
        try
        {
            var psi = new ProcessStartInfo("powercfg.exe", $"/setactive {guid}")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(3000);
            return p?.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static void ExecuteCriticalAction(CriticalActionType action)
    {
        try
        {
            switch (action)
            {
                case CriticalActionType.Hibernate:
                    if (!SetSuspendState(true, false, false))
                        Process.Start(new ProcessStartInfo("shutdown.exe", "/h") { UseShellExecute = false, CreateNoWindow = true });
                    break;
                case CriticalActionType.Sleep:
                    SetSuspendState(false, false, false);
                    break;
                case CriticalActionType.Shutdown:
                    Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 0") { UseShellExecute = false, CreateNoWindow = true });
                    break;
            }
        }
        catch { }
    }

    /// <summary>
    /// Auto-detects Twinkle Tray executable. Strictly used ONLY for safe brightness adjustment (--Set=N),
    /// NEVER sends monitor power/standby commands (safe for Samsung Odyssey G7 broken buttons).
    /// </summary>
    public static string FindTwinkleTrayExe()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] candidates =
        {
            Path.Combine(local, "Programs", "twinkle-tray", "Twinkle Tray.exe"),
            Path.Combine(local, "Microsoft", "WindowsApps", "Twinkle Tray.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Twinkle Tray", "Twinkle Tray.exe")
        };
        foreach (var c in candidates)
            if (File.Exists(c)) return c;

        // Check Store app install folders inside ProgramFiles\WindowsApps or LocalAppData
        try
        {
            var appDataDir = Path.Combine(local, "Programs");
            if (Directory.Exists(appDataDir))
            {
                foreach (var dir in Directory.GetDirectories(appDataDir, "*twinkle*"))
                {
                    var exe = Path.Combine(dir, "Twinkle Tray.exe");
                    if (File.Exists(exe)) return exe;
                }
            }
        }
        catch { }

        return "";
    }

    public static bool SetBrightnessViaTwinkleTray(string exePath, int percent)
    {
        percent = Math.Clamp(percent, 5, 100);
        string path = string.IsNullOrWhiteSpace(exePath) ? FindTwinkleTrayExe() : exePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;

        try
        {
            var psi = new ProcessStartInfo(path, $"--All --Set={percent}")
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
}
