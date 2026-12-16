using System;
using System.Runtime.InteropServices;
using UpsDeck.Models;

namespace UpsDeck.Services;

/// <summary>
/// Universal zero-driver provider for any standard Windows HID UPS (APC, CyberPower, Eaton,
/// EcoFlow DELTA 3 Plus with native HID, etc.) or laptop battery via Win32 GetSystemPowerStatus.
/// </summary>
public static class WindowsHidUpsProvider
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;        // 0=Offline, 1=Online, 255=Unknown
        public byte BatteryFlag;         // 1=High, 2=Low, 4=Crit, 8=Charging, 128=NoBattery, 255=Unknown
        public byte BatteryLifePercent;  // 0..100, 255=Unknown
        public byte SystemStatusFlag;    // 0=Off, 1=BatterySaverOn
        public int BatteryLifeTime;      // seconds remaining, -1=Unknown
        public int BatteryFullLifeTime;  // seconds full, -1=Unknown
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS sps);

    public static bool HasWindowsBattery()
    {
        if (!GetSystemPowerStatus(out var sps)) return false;
        return (sps.BatteryFlag & 128) == 0 && sps.BatteryFlag != 255 && sps.BatteryLifePercent <= 100;
    }

    public static TelemetrySnapshot PollOnce()
    {
        if (!GetSystemPowerStatus(out var sps) || (sps.BatteryFlag & 128) != 0 || sps.BatteryLifePercent > 100)
        {
            return new TelemetrySnapshot
            {
                Timestamp = DateTime.Now,
                IsConnected = false,
                DeviceName = "Windows HID UPS",
                ProviderName = "Windows HID UPS",
                StatusMessage = Loc.T("NoHidBatteryFound")
            };
        }

        bool acOnline = sps.ACLineStatus == 1;
        bool charging = (sps.BatteryFlag & 8) != 0;
        bool discharging = !acOnline;
        int remMin = sps.BatteryLifeTime > 0 ? sps.BatteryLifeTime / 60 : 0;

        return new TelemetrySnapshot
        {
            Timestamp = DateTime.Now,
            IsConnected = true,
            HidOk = true,
            SerialOk = false,
            DeviceName = "Windows HID UPS",
            ProviderName = "Windows HID UPS",
            StatusMessage = Loc.T("ConnectedWinHid"),
            ChargePercent = Math.Clamp((int)sps.BatteryLifePercent, 0, 100),
            AcPresent = acOnline,
            BatteryPresent = true,
            Charging = charging,
            Discharging = discharging,
            FullyCharged = acOnline && !charging && sps.BatteryLifePercent >= 99,
            RemainingMinutes = remMin
        };
    }
}
