using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using UpsDeck.Models;

namespace UpsDeck.Services;

public sealed class TelemetryService : IDisposable
{
    private readonly EcoFlowUsbReader _reader = new();
    private readonly EcoFlowCloudProvider _cloudProvider = new();
    private readonly object _sync = new();
    private CancellationTokenSource? _cts;
    private Task? _loopTask;

    public LanBridgeService LanBridge { get; } = new();
    public AppSettings Settings { get; set; }
    public TelemetrySnapshot Latest { get; private set; } = new();
    public List<TelemetryHistoryPoint> History { get; } = new(180);

    // Simulator state (for safe testing without unplugging real UPS)
    public bool SimulationEnabled { get; set; }
    public int SimChargePercent { get; set; } = 65;
    public bool SimOnGrid { get; set; } = false;
    public bool SimCharging { get; set; } = false;
    public bool SimVoltageProtection { get; set; } = false;
    public double SimOutputWatts { get; set; } = 195.0;
    public double SimGridVoltage { get; set; } = 219.5;

    public event Action<TelemetrySnapshot>? TelemetryUpdated;

    public TelemetryService(AppSettings settings)
    {
        Settings = settings;
    }

    public void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        _loopTask = Task.Run(() => PollLoopAsync(_cts.Token));
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
    }

    public void TriggerImmediateRefresh()
    {
        Task.Run(() =>
        {
            var snap = CaptureSnapshot(forceRefresh: true);
            Publish(snap);
        });
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        var sw = new Stopwatch();
        while (!ct.IsCancellationRequested)
        {
            sw.Restart();
            try
            {
                var snap = CaptureSnapshot(forceRefresh: false);
                Publish(snap);
            }
            catch { }

            double intervalSec = Math.Clamp(Settings.PollIntervalSeconds, 0.5, 30.0);
            int targetMs = (int)Math.Round(intervalSec * 1000.0);
            // Always keep at least 150ms idle gap after USB I/O so EcoFlow MCU is never flooded!
            int sleepMs = Math.Max(150, targetMs - (int)sw.ElapsedMilliseconds);
            try
            {
                await Task.Delay(sleepMs, ct);
            }
            catch (TaskCanceledException)
            {
                break;
            }
        }
    }

    private TelemetrySnapshot CaptureSnapshot(bool forceRefresh)
    {
        if (SimulationEnabled)
        {
            double inW = SimOnGrid ? (SimCharging ? SimOutputWatts + 180 : SimOutputWatts) : 0;
            double acOut = Math.Max(0, SimOutputWatts - 5.2);
            int remMin = SimOnGrid && !SimCharging
                ? 5939
                : (SimOutputWatts > 5
                    ? (int)((Settings.NominalCapacityWh * (SimChargePercent / 100.0) / SimOutputWatts) * 60.0)
                    : 5939);

            return new TelemetrySnapshot
            {
                Timestamp = DateTime.Now,
                IsConnected = true,
                IsSimulated = true,
                HidOk = true,
                SerialOk = true,
                DeviceName = "Simulator UPS",
                ProviderName = "Simulator",
                StatusMessage = Loc.T("SimModeActive"),
                ChargePercent = SimChargePercent,
                AcPresent = SimOnGrid,
                BatteryPresent = true,
                Charging = SimOnGrid && SimCharging,
                Discharging = !SimOnGrid,
                FullyCharged = SimChargePercent >= 100,
                RemainingMinutes = remMin,
                SerialNumber = "SIM-UPSDECK",
                ComPort = "SIM",
                TotalInputWatts = inW,
                AcInputWatts = inW,
                SolarDcInputWatts = 0,
                TotalOutputWatts = SimOutputWatts,
                AcOutputWatts = acOut,
                UsbCOutputWatts = 5.2,
                UsbAOutputWatts = 0,
                DcOutputWatts = 0,
                GridVoltage = (SimOnGrid || SimVoltageProtection) ? SimGridVoltage : 0,
                GridFrequencyHz = (SimOnGrid || SimVoltageProtection) ? 50 : 0,
                OutputFrequencyHz = 50,
                RatedOutputWatts = 600,
                DesignCapacityMah = 12800,
                TempInverterC = 34,
                TempBatteryC = 32,
                TempExtra1C = 26,
                TempExtra2C = 25,
                HasExtraBattery = true
            };
        }

        lock (_sync)
        {
            return Settings.SourceMode switch
            {
                TelemetrySourceMode.EcoFlowUsb => _reader.PollOnce(),
                TelemetrySourceMode.WindowsHidUps => WindowsHidUpsProvider.PollOnce(),
                TelemetrySourceMode.LanBridgeClient => LanBridgeService.PollRemoteHost(Settings.LanClientHost, Settings.LanClientPort),
                TelemetrySourceMode.NutClient => NutClientProvider.PollOnce(Settings.NutHost, Settings.NutPort, Settings.NutUpsName),
                TelemetrySourceMode.EcoFlowCloudApi => _cloudProvider.PollOnce(
                    Settings.EcoFlowCloudHost, Settings.EcoFlowAccessKey, Settings.EcoFlowSecretKey, Settings.EcoFlowDeviceSn, forceRefresh),
                _ => PollAutoUsb()
            };
        }
    }

    private TelemetrySnapshot PollAutoUsb()
    {
        var ef = _reader.PollOnce();
        if (ef.IsConnected) return ef;
        if (WindowsHidUpsProvider.HasWindowsBattery())
            return WindowsHidUpsProvider.PollOnce();
        return ef;
    }

    private void Publish(TelemetrySnapshot snap)
    {
        Latest = snap;
        LanBridge.UpdateHostSnapshot(snap);
        if (snap.IsConnected)
        {
            lock (History)
            {
                History.Add(new TelemetryHistoryPoint
                {
                    Time = snap.Timestamp,
                    OutputWatts = snap.TotalOutputWatts,
                    GridVoltage = snap.GridVoltage,
                    ChargePercent = snap.ChargePercent
                });
                if (History.Count > 180)
                    History.RemoveAt(0);
            }
        }
        TelemetryUpdated?.Invoke(snap);
    }

    public void Dispose()
    {
        Stop();
        LanBridge.Dispose();
        _reader.Dispose();
    }
}
