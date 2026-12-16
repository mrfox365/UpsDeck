using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using UpsDeck.Models;

namespace UpsDeck.Services;

public sealed class DiscoveredLanHost
{
    public string IpAddress { get; init; } = "";
    public int Port { get; init; } = 47392;
    public string MachineName { get; init; } = "";
    public string DeviceName { get; init; } = "";
    public override string ToString() => $"{MachineName} ({IpAddress}:{Port}) — {DeviceName}";
}

/// <summary>
/// Built-in local Wi-Fi / LAN telemetry bridge (OFF by default).
/// Host shares live JSON telemetry over TCP + responds to UDP broadcast discovery (port 47391).
/// Clients on the same Wi-Fi auto-discover the host in 1 click without internet or cloud!
/// </summary>
public sealed class LanBridgeService : IDisposable
{
    public const int DiscoveryUdpPort = 47391;
    private const string DiscoverMagic = "UPSDECK_DISCOVER";
    private const string ReplyPrefix = "UPSDECK_HOST|";

    private CancellationTokenSource? _serverCts;
    private TcpListener? _tcpListener;
    private UdpClient? _udpResponder;
    private volatile TelemetrySnapshot _latestSnapshot = new();
    private int _runningPort;

    public bool IsServerRunning => _serverCts != null && !_serverCts.IsCancellationRequested;

    public static string GetLocalIpAddress()
    {
        try
        {
            using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0);
            s.Connect("8.8.8.8", 65530);
            if (s.LocalEndPoint is IPEndPoint ep)
                return ep.Address.ToString();
        }
        catch { }
        try
        {
            foreach (var ip in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
                if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                    return ip.ToString();
        }
        catch { }
        return "127.0.0.1";
    }

    public void UpdateHostSnapshot(TelemetrySnapshot snap) => _latestSnapshot = snap;

    public void ConfigureServer(bool enabled, int port)
    {
        port = Math.Clamp(port, 1024, 65535);
        if (!enabled)
        {
            StopServer();
            return;
        }
        if (IsServerRunning && _runningPort == port) return;
        StopServer();
        StartServer(port);
    }

    private void StartServer(int port)
    {
        _runningPort = port;
        _serverCts = new CancellationTokenSource();
        var ct = _serverCts.Token;

        // TCP JSON snapshot responder
        Task.Run(async () =>
        {
            try
            {
                _tcpListener = new TcpListener(IPAddress.Any, port);
                _tcpListener.Start();
                while (!ct.IsCancellationRequested)
                {
                    var client = await _tcpListener.AcceptTcpClientAsync(ct);
                    _ = Task.Run(async () =>
                    {
                        using (client)
                        {
                            try
                            {
                                client.SendTimeout = 2000;
                                string json = JsonSerializer.Serialize(_latestSnapshot);
                                byte[] bytes = Encoding.UTF8.GetBytes(json + "\n");
                                await client.GetStream().WriteAsync(bytes, ct);
                            }
                            catch { }
                        }
                    }, ct);
                }
            }
            catch { }
        }, ct);

        // UDP auto-discovery responder (port 47391)
        Task.Run(async () =>
        {
            try
            {
                _udpResponder = new UdpClient();
                _udpResponder.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _udpResponder.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryUdpPort));
                while (!ct.IsCancellationRequested)
                {
                    var res = await _udpResponder.ReceiveAsync(ct);
                    string msg = Encoding.UTF8.GetString(res.Buffer).Trim();
                    if (msg == DiscoverMagic)
                    {
                        var snap = _latestSnapshot;
                        string reply = $"{ReplyPrefix}{Environment.MachineName}|{snap.DeviceName}|{_runningPort}";
                        byte[] data = Encoding.UTF8.GetBytes(reply);
                        await _udpResponder.SendAsync(data, data.Length, res.RemoteEndPoint);
                    }
                }
            }
            catch { }
        }, ct);
    }

    public void StopServer()
    {
        try { _serverCts?.Cancel(); } catch { }
        try { _tcpListener?.Stop(); } catch { }
        try { _udpResponder?.Close(); } catch { }
        _serverCts = null;
        _tcpListener = null;
        _udpResponder = null;
    }

    public static async Task<List<DiscoveredLanHost>> DiscoverHostsAsync(int timeoutMs = 1800)
    {
        var results = new List<DiscoveredLanHost>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var udp = new UdpClient { EnableBroadcast = true };
            udp.Client.ReceiveTimeout = 500;
            byte[] req = Encoding.UTF8.GetBytes(DiscoverMagic);
            await udp.SendAsync(req, req.Length, new IPEndPoint(IPAddress.Broadcast, DiscoveryUdpPort));

            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                var remaining = deadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero) break;

                using var cts = new CancellationTokenSource(remaining);
                try
                {
                    var res = await udp.ReceiveAsync(cts.Token);
                    string text = Encoding.UTF8.GetString(res.Buffer).Trim();
                    if (text.StartsWith(ReplyPrefix, StringComparison.Ordinal))
                    {
                        var parts = text[ReplyPrefix.Length..].Split('|');
                        string ip = res.RemoteEndPoint.Address.ToString();
                        int port = parts.Length >= 3 && int.TryParse(parts[2], out int p) ? p : 47392;
                        string key = $"{ip}:{port}";
                        if (seen.Add(key))
                        {
                            results.Add(new DiscoveredLanHost
                            {
                                IpAddress = ip,
                                Port = port,
                                MachineName = parts.Length >= 1 ? parts[0] : ip,
                                DeviceName = parts.Length >= 2 ? parts[1] : "UpsDeck Host"
                            });
                        }
                    }
                }
                catch { break; }
            }
        }
        catch { }

        return results;
    }

    public static TelemetrySnapshot PollRemoteHost(string host, int port)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return new TelemetrySnapshot
            {
                Timestamp = DateTime.Now,
                IsConnected = false,
                DeviceName = "LAN Host",
                ProviderName = "LAN",
                StatusMessage = Loc.T("LanHostNotConfigured")
            };
        }

        try
        {
            using var client = new TcpClient();
            var ar = client.BeginConnect(host.Trim(), Math.Clamp(port, 1024, 65535), null, null);
            if (!ar.AsyncWaitHandle.WaitOne(2000))
                throw new TimeoutException("Connection timeout");
            client.EndConnect(ar);
            client.ReceiveTimeout = 2000;

            using var reader = new StreamReader(client.GetStream(), Encoding.UTF8);
            string? line = reader.ReadLine();
            if (!string.IsNullOrWhiteSpace(line))
            {
                var snap = JsonSerializer.Deserialize<TelemetrySnapshot>(line);
                if (snap != null)
                {
                    return new TelemetrySnapshot
                    {
                        Timestamp = DateTime.Now,
                        IsConnected = snap.IsConnected,
                        HidOk = snap.HidOk,
                        SerialOk = snap.SerialOk,
                        DeviceName = string.IsNullOrWhiteSpace(snap.DeviceName) ? $"LAN ({host})" : snap.DeviceName,
                        ProviderName = $"LAN ({host})",
                        StatusMessage = $"LAN ({host}:{port})",
                        ChargePercent = snap.ChargePercent,
                        AcPresent = snap.AcPresent,
                        BatteryPresent = snap.BatteryPresent,
                        Charging = snap.Charging,
                        Discharging = snap.Discharging,
                        FullyCharged = snap.FullyCharged,
                        RemainingMinutes = snap.RemainingMinutes,
                        RawFlags = snap.RawFlags,
                        SerialNumber = snap.SerialNumber,
                        TotalInputWatts = snap.TotalInputWatts,
                        AcInputWatts = snap.AcInputWatts,
                        SolarDcInputWatts = snap.SolarDcInputWatts,
                        TotalOutputWatts = snap.TotalOutputWatts,
                        AcOutputWatts = snap.AcOutputWatts,
                        UsbCOutputWatts = snap.UsbCOutputWatts,
                        UsbAOutputWatts = snap.UsbAOutputWatts,
                        DcOutputWatts = snap.DcOutputWatts,
                        GridVoltage = snap.GridVoltage,
                        GridFrequencyHz = snap.GridFrequencyHz,
                        OutputFrequencyHz = snap.OutputFrequencyHz,
                        RatedOutputWatts = snap.RatedOutputWatts,
                        DesignCapacityMah = snap.DesignCapacityMah,
                        TempInverterC = snap.TempInverterC,
                        TempBatteryC = snap.TempBatteryC,
                        TempExtra1C = snap.TempExtra1C,
                        TempExtra2C = snap.TempExtra2C,
                        HasExtraBattery = snap.HasExtraBattery
                    };
                }
            }
        }
        catch (Exception ex)
        {
            return new TelemetrySnapshot
            {
                Timestamp = DateTime.Now,
                IsConnected = false,
                DeviceName = $"LAN ({host})",
                ProviderName = "LAN",
                StatusMessage = $"LAN: {ex.Message}"
            };
        }

        return new TelemetrySnapshot
        {
            Timestamp = DateTime.Now,
            IsConnected = false,
            DeviceName = $"LAN ({host})",
            ProviderName = "LAN",
            StatusMessage = "LAN: empty response"
        };
    }

    public void Dispose() => StopServer();
}
