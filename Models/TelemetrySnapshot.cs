using System;

namespace UpsDeck.Models;

public enum PowerFlowState
{
    Disconnected,
    Bypass,       // AC present, not charging/discharging (stable)
    Charging,     // AC present, charging
    Discharging   // Battery only (grid lost!)
}

public sealed class TelemetrySnapshot
{
    public DateTime Timestamp { get; init; } = DateTime.Now;
    public bool IsConnected { get; init; }
    public bool IsSimulated { get; init; }
    public bool HidOk { get; init; }
    public bool SerialOk { get; init; }
    public bool EcoFlowDriverWarning { get; init; }
    public string DeviceName { get; init; } = "Power Station";
    public string ProviderName { get; init; } = "";
    public string StatusMessage { get; init; } = "";

    // HID (MI_00)
    public int ChargePercent { get; init; }
    public bool AcPresent { get; init; }
    public bool BatteryPresent { get; init; }
    public bool Charging { get; init; }
    public bool Discharging { get; init; }
    public bool FullyCharged { get; init; }
    public int RemainingMinutes { get; init; }
    public ushort RawFlags { get; init; }

    // Serial (MI_01 / COMx)
    public string SerialNumber { get; init; } = "";
    public string ComPort { get; init; } = "";
    public double TotalInputWatts { get; init; }
    public double AcInputWatts { get; init; }
    public double SolarDcInputWatts { get; init; }
    public double TotalOutputWatts { get; init; }
    public double AcOutputWatts { get; init; }
    public double UsbCOutputWatts { get; init; }
    public double UsbAOutputWatts { get; init; }
    public double DcOutputWatts { get; init; }

    public double GridVoltage { get; init; }
    public int GridFrequencyHz { get; init; }
    public int OutputFrequencyHz { get; init; }
    public int RatedOutputWatts { get; init; }
    public int DesignCapacityMah { get; init; }

    public int TempInverterC { get; init; }
    public int TempBatteryC { get; init; }
    public int TempExtra1C { get; init; }
    public int TempExtra2C { get; init; }
    public bool HasExtraBattery { get; init; }

    public PowerFlowState FlowState
    {
        get
        {
            if (!IsConnected) return PowerFlowState.Disconnected;
            // Determine real AC presence from HID flag or live grid voltage/input
            bool onGrid = HidOk ? AcPresent : (GridVoltage > 50 || AcInputWatts > 1);
            if (!onGrid || Discharging) return PowerFlowState.Discharging;
            if (Charging || (TotalInputWatts - TotalOutputWatts) > 8.0) return PowerFlowState.Charging;
            return PowerFlowState.Bypass;
        }
    }

    public string FlowStateLabel => FlowState switch
    {
        PowerFlowState.Bypass => Services.Loc.T("StateBypass"),
        PowerFlowState.Charging => Services.Loc.T("StateCharging"),
        PowerFlowState.Discharging => Services.Loc.T("StateDischarging"),
        _ => Services.Loc.T("Offline")
    };

    public string FormattedRemainingTime
    {
        get
        {
            if (!IsConnected || RemainingMinutes <= 0) return "—";
            bool en = Services.Loc.CurrentLang == "en";
            bool ru = Services.Loc.CurrentLang == "ru";
            string dU = en ? "d" : "д";
            string hU = en ? "h" : (ru ? "ч" : "г");
            string mU = en ? "m" : (ru ? "м" : "хв");

            int minsTotal = (RemainingMinutes >= 5939 && FlowState == PowerFlowState.Bypass) ? 5939 : RemainingMinutes;
            int days = minsTotal / 1440;
            int hours = (minsTotal % 1440) / 60;
            int mins = minsTotal % 60;
            if (days > 0) return $"{days}{dU} {hours:D2}{hU} {mins:D2}{mU}";
            if (hours > 0) return $"{hours}{hU} {mins:D2}{mU}";
            return $"{mins} {mU}";
        }
    }
}

public sealed class TelemetryHistoryPoint
{
    public DateTime Time { get; init; }
    public double OutputWatts { get; init; }
    public double GridVoltage { get; init; }
    public int ChargePercent { get; init; }
}
