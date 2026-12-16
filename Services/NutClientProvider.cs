using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using UpsDeck.Models;

namespace UpsDeck.Services;

/// <summary>
/// Pure .NET client for Network UPS Tools (NUT / upsd TCP port 3493).
/// Supports 1,000+ UPS models connected to NAS (Synology/QNAP/TrueNAS) or Linux servers.
/// </summary>
public static class NutClientProvider
{
    public static TelemetrySnapshot PollOnce(string host, int port, string upsName)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return new TelemetrySnapshot
            {
                Timestamp = DateTime.Now,
                IsConnected = false,
                DeviceName = "NUT UPS",
                ProviderName = "NUT",
                StatusMessage = "NUT host not configured"
            };
        }

        try
        {
            using var client = new TcpClient();
            var ar = client.BeginConnect(host.Trim(), Math.Clamp(port, 1, 65535), null, null);
            if (!ar.AsyncWaitHandle.WaitOne(2200))
                throw new TimeoutException("NUT timeout");
            client.EndConnect(ar);
            client.ReceiveTimeout = 2200;
            client.SendTimeout = 2200;

            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            using var writer = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true, NewLine = "\n" };

            string targetUps = upsName.Trim();
            if (string.IsNullOrEmpty(targetUps))
            {
                writer.WriteLine("LIST UPS");
                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.StartsWith("END LIST UPS", StringComparison.Ordinal)) break;
                    if (line.StartsWith("UPS ", StringComparison.Ordinal))
                    {
                        var parts = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 2)
                        {
                            targetUps = parts[1];
                            break;
                        }
                    }
                    if (line.StartsWith("ERR ", StringComparison.Ordinal))
                        throw new InvalidOperationException(line);
                }
            }

            if (string.IsNullOrEmpty(targetUps))
                throw new InvalidOperationException("No UPS found on NUT server");

            writer.WriteLine($"LIST VAR {targetUps}");
            var vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string? vline;
            while ((vline = reader.ReadLine()) != null)
            {
                if (vline.StartsWith("END LIST VAR", StringComparison.Ordinal)) break;
                if (vline.StartsWith("ERR ", StringComparison.Ordinal))
                    throw new InvalidOperationException(vline);
                if (vline.StartsWith("VAR ", StringComparison.Ordinal))
                {
                    int q1 = vline.IndexOf('"');
                    int q2 = vline.LastIndexOf('"');
                    if (q1 > 0 && q2 > q1)
                    {
                        string prefix = vline[..q1].Trim();
                        var p = prefix.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (p.Length >= 3)
                            vars[p[2]] = vline[(q1 + 1)..q2];
                    }
                }
            }

            double GetD(string k, double def = 0) =>
                vars.TryGetValue(k, out var s) && double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : def;
            string GetS(string k, string def = "") => vars.TryGetValue(k, out var s) ? s : def;

            string status = GetS("ups.status", "OL").ToUpperInvariant();
            bool onLine = status.Contains("OL");
            bool onBatt = status.Contains("OB");
            bool chrg = status.Contains("CHRG");
            int soc = (int)Math.Round(GetD("battery.charge", 0));
            int runtimeMin = (int)Math.Round(GetD("battery.runtime", 0) / 60.0);

            double outW = GetD("ups.realpower", 0);
            if (outW <= 0)
            {
                double loadPct = GetD("ups.load", 0);
                double nomW = GetD("ups.realpower.nominal", 600);
                if (loadPct > 0) outW = nomW * (loadPct / 100.0);
            }

            double inVolt = GetD("input.voltage", 0);
            int inFreq = (int)Math.Round(GetD("input.frequency", 50));
            int temp = (int)Math.Round(GetD("ups.temperature", GetD("battery.temperature", 0)));
            string model = GetS("ups.model", GetS("device.model", targetUps));

            return new TelemetrySnapshot
            {
                Timestamp = DateTime.Now,
                IsConnected = true,
                HidOk = true,
                SerialOk = true,
                DeviceName = model,
                ProviderName = "NUT",
                StatusMessage = $"NUT ({host}:{port} • {targetUps})",
                ChargePercent = Math.Clamp(soc, 0, 100),
                AcPresent = onLine && !onBatt,
                BatteryPresent = true,
                Charging = chrg,
                Discharging = onBatt,
                FullyCharged = onLine && !chrg && soc >= 99,
                RemainingMinutes = runtimeMin,
                SerialNumber = GetS("ups.serial", targetUps),
                TotalInputWatts = onLine ? outW : 0,
                AcInputWatts = onLine ? outW : 0,
                TotalOutputWatts = outW,
                AcOutputWatts = outW,
                GridVoltage = inVolt,
                GridFrequencyHz = inFreq,
                OutputFrequencyHz = inFreq,
                RatedOutputWatts = (int)Math.Round(GetD("ups.realpower.nominal", 600)),
                TempInverterC = temp,
                TempBatteryC = temp
            };
        }
        catch (Exception ex)
        {
            return new TelemetrySnapshot
            {
                Timestamp = DateTime.Now,
                IsConnected = false,
                DeviceName = "NUT UPS",
                ProviderName = "NUT",
                StatusMessage = $"NUT: {ex.Message}"
            };
        }
    }
}
