using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using UpsDeck.Models;

namespace UpsDeck.Services;

/// <summary>
/// Strictly safe, read-only USB telemetry reader for EcoFlow RIVER 3 Plus (VID_3746 & PID_FFFF).
/// - MI_00 (WinUSB): reads ONLY the 3 verified read-only HID Feature Reports (IDs 12, 7, 13)
///   using their exact descriptor byte lengths (2, 3, 3) with safe inter-request pacing.
/// - MI_01 (CDC Serial COMx): sends ONLY the standard CRC16-protected read telemetry query (r3pcomms).
///   Never toggles DTR/RTS and never sends write/control commands.
/// </summary>
public sealed class EcoFlowUsbReader : IDisposable
{
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x01;
    private const uint FILE_SHARE_WRITE = 0x02;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_OVERLAPPED = 0x40000000;
    private const uint DIGCF_PRESENT = 0x02;
    private const uint DIGCF_DEVICEINTERFACE = 0x10;
    private static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);

    private uint _serialSeq = 0;
    private string? _cachedWinUsbPath;
    private string? _cachedComPort;

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public uint cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WINUSB_SETUP_PACKET
    {
        public byte RequestType;
        public byte Request;
        public ushort Value;
        public ushort Index;
        public ushort Length;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DCB
    {
        public uint DCBlength;
        public uint BaudRate;
        public uint fFlags;
        public ushort wReserved;
        public ushort XonLim;
        public ushort XoffLim;
        public byte ByteSize;
        public byte Parity;
        public byte StopBits;
        public byte XonChar;
        public byte XoffChar;
        public byte ErrorChar;
        public byte EofChar;
        public byte EvtChar;
        public ushort wReserved1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct COMMTIMEOUTS
    {
        public uint ReadIntervalTimeout;
        public uint ReadTotalTimeoutMultiplier;
        public uint ReadTotalTimeoutConstant;
        public uint WriteTotalTimeoutMultiplier;
        public uint WriteTotalTimeoutConstant;
    }

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, IntPtr detailData, uint detailDataSize, out uint requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetCommState(IntPtr hFile, ref DCB lpDCB);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetCommState(IntPtr hFile, ref DCB lpDCB);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetCommTimeouts(IntPtr hFile, ref COMMTIMEOUTS lpCommTimeouts);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool PurgeComm(IntPtr hFile, uint dwFlags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteFile(IntPtr hFile, byte[] lpBuffer, uint nNumberOfBytesToWrite, out uint lpNumberOfBytesWritten, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(IntPtr hFile, byte[] lpBuffer, uint nNumberOfBytesToRead, out uint lpNumberOfBytesRead, IntPtr lpOverlapped);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_Initialize(IntPtr deviceHandle, out IntPtr interfaceHandle);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_Free(IntPtr interfaceHandle);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_ControlTransfer(IntPtr interfaceHandle, WINUSB_SETUP_PACKET setupPacket, byte[] buffer, uint bufferLength, out uint lengthTransferred, IntPtr overlapped);

    public TelemetrySnapshot PollOnce()
    {
        bool hidOk = false;
        int chargePct = 0;
        bool acPresent = false, battPresent = false, charging = false, discharging = false, fullyCharged = false;
        int hidRemMin = 0;
        ushort rawFlags = 0;
        string hidErr = "";

        // 1. Read verified HID Feature Reports via WinUSB (MI_00)
        try
        {
            var path = _cachedWinUsbPath ??= FindWinUsbDevicePath();
            if (!string.IsNullOrEmpty(path))
            {
                IntPtr hFile = CreateFileW(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
                if (hFile == INVALID_HANDLE_VALUE || hFile == IntPtr.Zero)
                {
                    // Device may have replugged — clear cache and retry discovery next poll
                    _cachedWinUsbPath = null;
                }
                if (hFile != INVALID_HANDLE_VALUE && hFile != IntPtr.Zero)
                {
                    try
                    {
                        if (WinUsb_Initialize(hFile, out IntPtr wh))
                        {
                            try
                            {
                                // Report 12 (0x0C): RemainingCapacity (%) - EXACT 2 bytes
                                var r12 = GetHidFeatureReport(wh, 12, 2);
                                if (r12 is { Length: >= 2 })
                                {
                                    chargePct = Math.Clamp((int)r12[1], 0, 100);
                                    hidOk = true;
                                }
                                Thread.Sleep(120);

                                // Report 7 (0x07): PresentStatus Flags - EXACT 3 bytes
                                var r7 = GetHidFeatureReport(wh, 7, 3);
                                if (r7 is { Length: >= 3 })
                                {
                                    rawFlags = BinaryPrimitives.ReadUInt16LittleEndian(r7.AsSpan(1, 2));
                                    charging = (rawFlags & 0x0001) != 0;
                                    discharging = (rawFlags & 0x0002) != 0;
                                    acPresent = (rawFlags & 0x0004) != 0;
                                    battPresent = (rawFlags & 0x0008) != 0;
                                    fullyCharged = (rawFlags & 0x0100) != 0;
                                }
                                Thread.Sleep(120);

                                // Report 13 (0x0D): RunTimeToEmpty (min) - EXACT 3 bytes
                                var r13 = GetHidFeatureReport(wh, 13, 3);
                                if (r13 is { Length: >= 3 })
                                {
                                    hidRemMin = BinaryPrimitives.ReadUInt16LittleEndian(r13.AsSpan(1, 2));
                                }
                            }
                            finally
                            {
                                WinUsb_Free(wh);
                            }
                        }
                        else
                        {
                            hidErr = $"WinUsb_Init err={Marshal.GetLastWin32Error()}";
                        }
                    }
                    finally
                    {
                        CloseHandle(hFile);
                    }
                }
                else
                {
                    hidErr = $"WinUSB open err={Marshal.GetLastWin32Error()}";
                }
            }
            else
            {
                hidErr = "WinUSB (MI_00) не знайдено";
            }
        }
        catch (Exception ex)
        {
            hidErr = ex.Message;
        }

        // 2. Read Serial telemetry via COMx (MI_01)
        bool serialOk = false;
        string comPort = (_cachedComPort ??= FindEcoFlowComPort()) ?? "";
        string serialErr = "";
        string serialNum = "";
        double totalLoad = 0, totalDraw = 0, acDraw = 0, solarDraw = 0;
        double acLoad = 0, dcLoad = 0, usbALoad = 0, usbCLoad = 0;
        double gridVoltage = 0;
        int gridFreq = 0, outFreq = 0, ratedWatts = 0, designMah = 0;
        int t0 = 0, t1 = 0, t2 = 0, t3 = 0;
        int serRemMin = 0;
        bool hasExtraBatt = false;

        try
        {
            if (!string.IsNullOrEmpty(comPort))
            {
                if (QuerySerialTelemetry(comPort, out byte[] payload, out serialErr))
                {
                    serialOk = true;
                    ParseSerialSegments(payload,
                        ref serialNum, ref totalLoad, ref totalDraw, ref acDraw, ref solarDraw,
                        ref acLoad, ref dcLoad, ref usbALoad, ref usbCLoad,
                        ref gridVoltage, ref gridFreq, ref outFreq, ref ratedWatts, ref designMah,
                        ref t0, ref t1, ref t2, ref t3, ref serRemMin, ref hasExtraBatt);
                }
                else
                {
                    _cachedComPort = null;
                }
            }
            else
            {
                serialErr = "COM-порт станції не знайдено";
            }
        }
        catch (Exception ex)
        {
            serialErr = ex.Message;
        }

        bool connected = hidOk || serialOk;
        bool driverWarning = !hidOk && serialOk;
        string statusMsg = connected
            ? (hidOk && serialOk
                ? $"WinUSB + {comPort}"
                : hidOk ? $"WinUSB ({serialErr})" : $"{comPort} ({hidErr})")
            : Loc.T("NoUsbDeviceFound");

        return new TelemetrySnapshot
        {
            Timestamp = DateTime.Now,
            IsConnected = connected,
            IsSimulated = false,
            HidOk = hidOk,
            SerialOk = serialOk,
            EcoFlowDriverWarning = driverWarning,
            DeviceName = connected ? "EcoFlow RIVER 3 Plus" : "USB UPS",
            ProviderName = "EcoFlow USB",
            StatusMessage = statusMsg,
            ChargePercent = chargePct,
            AcPresent = acPresent,
            BatteryPresent = battPresent,
            Charging = charging,
            Discharging = discharging,
            FullyCharged = fullyCharged,
            RemainingMinutes = hidOk && hidRemMin > 0 ? hidRemMin : serRemMin,
            RawFlags = rawFlags,
            SerialNumber = serialNum,
            ComPort = comPort,
            TotalInputWatts = Math.Max(0, totalDraw),
            AcInputWatts = Math.Max(0, acDraw),
            SolarDcInputWatts = Math.Max(0, solarDraw),
            TotalOutputWatts = Math.Max(0, totalLoad),
            AcOutputWatts = Math.Max(0, acLoad),
            UsbCOutputWatts = Math.Max(0, usbCLoad),
            UsbAOutputWatts = Math.Max(0, usbALoad),
            DcOutputWatts = Math.Max(0, dcLoad),
            GridVoltage = gridVoltage,
            GridFrequencyHz = gridFreq,
            OutputFrequencyHz = outFreq,
            RatedOutputWatts = ratedWatts,
            DesignCapacityMah = designMah,
            TempInverterC = t0,
            TempBatteryC = t1,
            TempExtra1C = t2,
            TempExtra2C = t3,
            HasExtraBattery = hasExtraBatt
        };
    }

    private static byte[]? GetHidFeatureReport(IntPtr winUsbHandle, byte reportId, ushort exactLength)
    {
        var pkt = new WINUSB_SETUP_PACKET
        {
            RequestType = 0xA1, // Device-to-Host | Class | Interface
            Request = 0x01,     // HID GET_REPORT
            Value = (ushort)(0x0300 | reportId), // Feature Report + ID
            Index = 0,
            Length = exactLength
        };
        var buf = new byte[exactLength];
        if (!WinUsb_ControlTransfer(winUsbHandle, pkt, buf, exactLength, out uint transferred, IntPtr.Zero))
            return null;
        if (transferred == 0) return null;
        if (transferred < exactLength)
            Array.Resize(ref buf, (int)transferred);
        return buf;
    }

    private static string? FindWinUsbDevicePath()
    {
        var guids = new List<Guid>();
        try
        {
            using var baseKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB\VID_3746&PID_FFFF&MI_00");
            if (baseKey != null)
            {
                foreach (var subName in baseKey.GetSubKeyNames())
                {
                    using var dp = baseKey.OpenSubKey(subName + @"\Device Parameters");
                    if (dp == null) continue;
                    var val = dp.GetValue("DeviceInterfaceGUIDs") ?? dp.GetValue("DeviceInterfaceGUID");
                    if (val is string[] arr)
                    {
                        foreach (var s in arr)
                            if (Guid.TryParse(s, out var g)) guids.Add(g);
                    }
                    else if (val is string s && Guid.TryParse(s, out var g))
                    {
                        guids.Add(g);
                    }
                }
            }
        }
        catch { }

        foreach (var guid in guids)
        {
            var g = guid;
            IntPtr hDev = SetupDiGetClassDevsW(ref g, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (hDev == INVALID_HANDLE_VALUE || hDev == IntPtr.Zero) continue;
            try
            {
                var did = new SP_DEVICE_INTERFACE_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                uint idx = 0;
                while (SetupDiEnumDeviceInterfaces(hDev, IntPtr.Zero, ref g, idx++, ref did))
                {
                    SetupDiGetDeviceInterfaceDetailW(hDev, ref did, IntPtr.Zero, 0, out uint reqSize, IntPtr.Zero);
                    if (reqSize <= 4) continue;
                    IntPtr buf = Marshal.AllocHGlobal((int)reqSize);
                    try
                    {
                        // cbSize for SP_DEVICE_INTERFACE_DETAIL_DATA_W is 8 on x64, 6 on x86
                        Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                        if (SetupDiGetDeviceInterfaceDetailW(hDev, ref did, buf, reqSize, out _, IntPtr.Zero))
                        {
                            string? devPath = Marshal.PtrToStringUni(IntPtr.Add(buf, 4));
                            if (!string.IsNullOrEmpty(devPath) && devPath.Contains("vid_3746", StringComparison.OrdinalIgnoreCase))
                                return devPath;
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(buf);
                    }
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(hDev);
            }
        }
        return null;
    }

    private static string? FindEcoFlowComPort()
    {
        try
        {
            using var baseKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB\VID_3746&PID_FFFF&MI_01");
            if (baseKey != null)
            {
                foreach (var subName in baseKey.GetSubKeyNames())
                {
                    using var dp = baseKey.OpenSubKey(subName + @"\Device Parameters");
                    var portName = dp?.GetValue("PortName") as string;
                    if (!string.IsNullOrWhiteSpace(portName))
                        return portName.Trim();
                }
            }
        }
        catch { }
        return null;
    }

    private bool QuerySerialTelemetry(string comPort, out byte[] deobfuscatedSegments, out string error)
    {
        deobfuscatedSegments = Array.Empty<byte>();
        error = "";

        IntPtr h = CreateFileW($@"\\.\{comPort}", GENERIC_READ | GENERIC_WRITE, 0, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (h == INVALID_HANDLE_VALUE || h == IntPtr.Zero)
        {
            error = $"Open {comPort} err={Marshal.GetLastWin32Error()}";
            return false;
        }

        try
        {
            var dcb = new DCB { DCBlength = (uint)Marshal.SizeOf<DCB>() };
            GetCommState(h, ref dcb);
            dcb.BaudRate = 115200;
            dcb.ByteSize = 8;
            dcb.Parity = 0;
            dcb.StopBits = 0;
            dcb.fFlags = 0x0001; // fBinary only — NEVER pulse DTR/RTS!
            SetCommState(h, ref dcb);

            var timeouts = new COMMTIMEOUTS
            {
                ReadIntervalTimeout = 150,
                ReadTotalTimeoutMultiplier = 0,
                ReadTotalTimeoutConstant = 1200,
                WriteTotalTimeoutMultiplier = 0,
                WriteTotalTimeoutConstant = 800
            };
            SetCommTimeouts(h, ref timeouts);
            PurgeComm(h, 0x000C); // PURGE_TXCLEAR | PURGE_RXCLEAR

            // Build exact r3pcomms read telemetry query
            byte[] bmsg = Convert.FromHexString("de2d00000000ffff220201016602");
            BinaryPrimitives.WriteUInt32LittleEndian(bmsg.AsSpan(2, 4), _serialSeq++);
            byte[] headmsg = new byte[4 + bmsg.Length];
            BinaryPrimitives.WriteUInt16LittleEndian(headmsg.AsSpan(0, 2), 0x03AA);
            BinaryPrimitives.WriteUInt16LittleEndian(headmsg.AsSpan(2, 2), (ushort)(bmsg.Length - 14));
            Buffer.BlockCopy(bmsg, 0, headmsg, 4, bmsg.Length);

            ushort crc = Crc16Arc(headmsg);
            byte[] packet = new byte[headmsg.Length + 2];
            Buffer.BlockCopy(headmsg, 0, packet, 0, headmsg.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(headmsg.Length, 2), crc);

            if (!WriteFile(h, packet, (uint)packet.Length, out uint written, IntPtr.Zero) || written != packet.Length)
            {
                error = "Serial write failed";
                return false;
            }

            byte[] hdr = ReadExact(h, 4);
            if (hdr.Length < 4)
            {
                error = "Serial timeout";
                return false;
            }

            ushort preamble = BinaryPrimitives.ReadUInt16LittleEndian(hdr.AsSpan(0, 2));
            ushort varLen = BinaryPrimitives.ReadUInt16LittleEndian(hdr.AsSpan(2, 2));
            if (preamble != 0x03AA || varLen > 2048)
            {
                error = $"Bad preamble 0x{preamble:X4}";
                return false;
            }

            int restLen = 20 + varLen - 4;
            byte[] rest = ReadExact(h, restLen);
            if (rest.Length < restLen)
            {
                error = "Short serial frame";
                return false;
            }

            byte[] full = new byte[4 + rest.Length];
            Buffer.BlockCopy(hdr, 0, full, 0, 4);
            Buffer.BlockCopy(rest, 0, full, 4, rest.Length);

            if (Crc16Arc(full) != 0)
            {
                error = "Serial CRC mismatch";
                return false;
            }

            // De-obfuscate payload from offset 18 using sequence number at offset 6..10
            uint seq = BinaryPrimitives.ReadUInt32LittleEndian(full.AsSpan(6, 4));
            byte xorKey = (byte)(seq & 0xFF);
            int msgEnd = full.Length - 2; // strip trailing CRC
            if (msgEnd <= 22)
            {
                error = "Empty telemetry payload";
                return false;
            }

            byte[] xmsg = new byte[msgEnd - 22];
            for (int i = 22; i < msgEnd; i++)
                xmsg[i - 22] = (byte)(full[i] ^ xorKey);

            deobfuscatedSegments = xmsg;
            return true;
        }
        finally
        {
            CloseHandle(h);
        }
    }

    private static byte[] ReadExact(IntPtr h, int count)
    {
        var result = new byte[count];
        var tmp = new byte[count];
        int total = 0;
        while (total < count)
        {
            if (!ReadFile(h, tmp, (uint)(count - total), out uint read, IntPtr.Zero) || read == 0)
                break;
            Buffer.BlockCopy(tmp, 0, result, total, (int)read);
            total += (int)read;
        }
        if (total < count)
            Array.Resize(ref result, total);
        return result;
    }

    private static ushort Crc16Arc(byte[] data)
    {
        ushort crc = 0x0000;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int j = 0; j < 8; j++)
                crc = (crc & 1) != 0 ? (ushort)((crc >> 1) ^ 0xA001) : (ushort)(crc >> 1);
        }
        return crc;
    }

    private static void ParseSerialSegments(
        byte[] src,
        ref string serialNum,
        ref double totalLoad, ref double totalDraw, ref double acDraw, ref double solarDraw,
        ref double acLoad, ref double dcLoad, ref double usbALoad, ref double usbCLoad,
        ref double gridVoltage, ref int gridFreq, ref int outFreq, ref int ratedWatts, ref int designMah,
        ref int t0, ref int t1, ref int t2, ref int t3, ref int serRemMin, ref bool hasExtraBatt)
    {
        int off = 0;
        while (off + 3 <= src.Length)
        {
            ushort segType = BinaryPrimitives.ReadUInt16LittleEndian(src.AsSpan(off, 2));
            byte segLen = src[off + 2];
            if (off + 3 + segLen > src.Length) break;
            var span = src.AsSpan(off + 3, segLen);
            off += 3 + segLen;

            switch (segType)
            {
                case 3 when segLen >= 4:
                    designMah = (int)BinaryPrimitives.ReadUInt32LittleEndian(span);
                    break;
                case 4 when segLen >= 4:
                    t0 = span[0]; t1 = span[1]; t2 = span[2]; t3 = span[3];
                    break;
                case 7 when segLen >= 4:
                    totalLoad = BitConverter.ToSingle(span);
                    break;
                case 8 when segLen >= 4:
                    totalDraw = BitConverter.ToSingle(span);
                    break;
                case 9 when segLen >= 4:
                    acDraw = BitConverter.ToSingle(span);
                    break;
                case 10 when segLen >= 4:
                    gridFreq = (int)BinaryPrimitives.ReadUInt32LittleEndian(span);
                    break;
                case 11 when segLen >= 4:
                    gridVoltage = BitConverter.ToSingle(span);
                    break;
                case 12 when segLen >= 4:
                    solarDraw = BitConverter.ToSingle(span);
                    break;
                case 13 when segLen >= 4:
                    ratedWatts = (int)BinaryPrimitives.ReadUInt32LittleEndian(span);
                    break;
                case 14 when segLen >= 4:
                    acLoad = -BitConverter.ToSingle(span);
                    break;
                case 15 when segLen >= 2:
                    outFreq = BinaryPrimitives.ReadUInt16LittleEndian(span);
                    break;
                case 16 when segLen >= 4:
                    dcLoad = -BitConverter.ToSingle(span);
                    break;
                case 17 when segLen >= 4:
                    usbALoad = -BitConverter.ToSingle(span);
                    break;
                case 18 when segLen >= 4:
                    usbCLoad = -BitConverter.ToSingle(span);
                    break;
                case 22 when segLen > 0:
                    serialNum = Encoding.ASCII.GetString(span).Trim('\0');
                    break;
                case 23 when segLen >= 2:
                    serRemMin = BinaryPrimitives.ReadUInt16LittleEndian(span);
                    break;
                case 24 when segLen >= 4:
                    hasExtraBatt = BinaryPrimitives.ReadUInt32LittleEndian(span) > 0;
                    break;
            }
        }
    }

    public void Dispose() { }
}
