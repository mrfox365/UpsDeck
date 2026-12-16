using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using UpsDeck.Models;

namespace UpsDeck.Services;

/// <summary>
/// Official EcoFlow IoT Open Platform REST API provider (HMAC-SHA256 signed).
/// Works remotely over Wi-Fi without USB for EcoFlow stations (RIVER 2/3, DELTA 2/3/Pro, etc.)
/// using free developer credentials from developer.ecoflow.com.
/// </summary>
public sealed class EcoFlowCloudProvider
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(6) };
    private DateTime _lastPollUtc = DateTime.MinValue;
    private TelemetrySnapshot? _cached;

    public TelemetrySnapshot PollOnce(string hostUrl, string accessKey, string secretKey, string sn, bool forceRefresh = false)
    {
        if (string.IsNullOrWhiteSpace(accessKey) || string.IsNullOrWhiteSpace(secretKey) || string.IsNullOrWhiteSpace(sn))
        {
            return new TelemetrySnapshot
            {
                Timestamp = DateTime.Now,
                IsConnected = false,
                DeviceName = "EcoFlow Cloud",
                ProviderName = "EcoFlow Cloud",
                StatusMessage = Loc.T("CloudKeysMissing")
            };
        }

        // Gentle rate-limit protection: minimum 5s between cloud HTTP requests
        if (!forceRefresh && _cached != null && (DateTime.UtcNow - _lastPollUtc).TotalSeconds < 5.0)
            return _cached;

        try
        {
            string baseHost = string.IsNullOrWhiteSpace(hostUrl) ? "https://api-e.ecoflow.com" : hostUrl.Trim().TrimEnd('/');
            string deviceSn = sn.Trim();
            string ak = accessKey.Trim();
            string sk = secretKey.Trim();

            string nonce = Random.Shared.Next(100000, 999999).ToString(CultureInfo.InvariantCulture);
            string timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);

            // EcoFlow Open API signature: sorted query params + sorted auth headers
            string signStr = $"sn={deviceSn}&accessKey={ak}&nonce={nonce}&timestamp={timestamp}";
            string sign = ComputeHmacSha256Hex(signStr, sk);

            using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseHost}/iot-open/sign/device/quota/all?sn={Uri.EscapeDataString(deviceSn)}");
            req.Headers.Add("accessKey", ak);
            req.Headers.Add("nonce", nonce);
            req.Headers.Add("timestamp", timestamp);
            req.Headers.Add("sign", sign);

            using var resp = Http.Send(req);
            string body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            string code = root.TryGetProperty("code", out var cProp) ? cProp.ToString() : "";
            if (code != "0")
            {
                string msg = root.TryGetProperty("message", out var mProp) ? mProp.GetString() ?? code : $"HTTP {(int)resp.StatusCode}";
                throw new InvalidOperationException($"API error {code}: {msg}");
            }

            var flat = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            if (root.TryGetProperty("data", out var dataElem) && dataElem.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in dataElem.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetDouble(out double d))
                        flat[prop.Name] = d;
                    else if (prop.Value.ValueKind == JsonValueKind.String && double.TryParse(prop.Value.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out double ds))
                        flat[prop.Name] = ds;
                }
            }

            double Pick(params string[] keys)
            {
                foreach (var k in keys)
                    if (flat.TryGetValue(k, out double v)) return v;
                return 0;
            }

            int soc = (int)Math.Round(Pick("cmsBattSoc", "bms_bmsStatus.soc", "pd.soc", "soc", "f32ShowSoc"));
            double inW = Pick("powInSumW", "pd.wattsInSum", "inv.inputWatts", "wattsInSum");
            double outW = Pick("powOutSumW", "pd.wattsOutSum", "inv.outputWatts", "wattsOutSum");
            double acInW = Pick("powGetAcIn", "inv.inputWatts");
            double acOutW = Math.Abs(Pick("powGetAcOut", "inv.outputWatts"));
            double solarW = Pick("powGetPv", "powGetPvH", "mppt.inWatts");
            double usbCW = Math.Abs(Pick("powGetTypec1", "pd.typec1Watts")) + Math.Abs(Pick("powGetTypec2", "pd.typec2Watts"));
            double usbAW = Math.Abs(Pick("powGetQcusb1", "pd.qcUsb1Watts")) + Math.Abs(Pick("powGetUsb1", "pd.usb1Watts"));
            double dcW = Math.Abs(Pick("powGet12v", "pd.carWatts"));

            double gridV = Pick("plugInInfoAcInVol", "inv.acInVol");
            if (gridV > 1000) gridV /= 1000.0; // Some EcoFlow models report mV (e.g. 220000 mV)
            int gridHz = (int)Math.Round(Pick("plugInInfoAcInFeq", "inv.acInFreq"));
            if (gridHz <= 0 && gridV > 50) gridHz = 50;

            int remMin = (int)Math.Round(Pick("cmsDsgRemTime", "bmsDsgRemTime", "pd.remainTime"));
            int tempBatt = (int)Math.Round(Pick("bms_bmsStatus.temp", "bmsTemp", "temp"));
            int tempInv = (int)Math.Round(Pick("inv.outTemp", "invTemp", "temp"));

            bool acPresent = gridV > 50 || acInW > 1.0;
            bool charging = inW > outW + 5.0;
            bool discharging = !acPresent && outW > 0.5;

            var snap = new TelemetrySnapshot
            {
                Timestamp = DateTime.Now,
                IsConnected = true,
                HidOk = true,
                SerialOk = true,
                DeviceName = $"EcoFlow ({deviceSn[^Math.Min(4, deviceSn.Length)..]})",
                ProviderName = "EcoFlow Cloud",
                StatusMessage = $"EcoFlow Cloud API ({deviceSn})",
                ChargePercent = Math.Clamp(soc, 0, 100),
                AcPresent = acPresent,
                BatteryPresent = true,
                Charging = charging,
                Discharging = discharging,
                FullyCharged = acPresent && !charging && soc >= 99,
                RemainingMinutes = remMin,
                SerialNumber = deviceSn,
                TotalInputWatts = Math.Max(0, inW),
                AcInputWatts = Math.Max(0, acInW > 0 ? acInW : (acPresent ? inW : 0)),
                SolarDcInputWatts = Math.Max(0, solarW),
                TotalOutputWatts = Math.Max(0, outW),
                AcOutputWatts = acOutW > 0 ? acOutW : outW,
                UsbCOutputWatts = usbCW,
                UsbAOutputWatts = usbAW,
                DcOutputWatts = dcW,
                GridVoltage = gridV,
                GridFrequencyHz = gridHz,
                OutputFrequencyHz = gridHz > 0 ? gridHz : 50,
                RatedOutputWatts = 600,
                TempInverterC = tempInv,
                TempBatteryC = tempBatt
            };

            _lastPollUtc = DateTime.UtcNow;
            _cached = snap;
            return snap;
        }
        catch (Exception ex)
        {
            return new TelemetrySnapshot
            {
                Timestamp = DateTime.Now,
                IsConnected = false,
                DeviceName = "EcoFlow Cloud",
                ProviderName = "EcoFlow Cloud",
                StatusMessage = $"Cloud API: {ex.Message}"
            };
        }
    }

    private static string ComputeHmacSha256Hex(string data, string secretKey)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secretKey));
        byte[] hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(data));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
