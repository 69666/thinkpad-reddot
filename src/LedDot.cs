// LedDot.exe — ThinkPad lid "red dot" LED control (one-shot).
//
// Replicates exactly what valinet/ThinkPadLEDControl writes to the embedded
// controller (EC) for the "RedDot" LED, then exits immediately. No GUI, no
// background process, no event polling.
//
// EC protocol (from valinet's Form1.cs):
//   control port 0x66, data port 0x62, write-command 0x81, IBF status bit 0x02.
//   The LED command byte is written to EC register 0x0C (TP_LED_OFFSET).
//   Byte value = <state> | <led>, where RedDot led = 0x0A and
//   state Off=0x00, On=0x80, Blink=0xC0.  => OFF = 0x0A written to 0x0C.
//
// Hardware access is provided by WinRing0x64.dll / WinRing0x64.sys placed
// next to this exe. Requires administrator rights (to load the kernel driver).
//
// Usage:  LedDot.exe [off|on|blink]      (default: off)

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

internal static class Program
{
    // ---- WinRing0 exports (undecorated, __stdcall) ----
    [DllImport("WinRing0x64.dll")] private static extern uint InitializeOls();
    [DllImport("WinRing0x64.dll")] private static extern void DeinitializeOls();
    [DllImport("WinRing0x64.dll")] private static extern byte ReadIoPortByte(ushort port);
    [DllImport("WinRing0x64.dll")] private static extern void WriteIoPortByte(ushort port, byte value);

    // ---- EC constants ----
    private const ushort EC_DATAPORT       = 0x62;
    private const ushort EC_CTRLPORT       = 0x66;
    private const byte   EC_CTRLPORT_WRITE = 0x81;
    private const byte   EC_STAT_IBF       = 0x02; // input buffer full
    private const byte   EC_STAT_OBF       = 0x01; // output buffer full
    private const byte   TP_LED_OFFSET     = 0x0C; // EC register that holds the LED command
    private const byte   LED_REDDOT        = 0x0A; // "i" red dot on the lid logo

    // Wait until the given status bits on the control port are clear (0).
    private static bool WaitStatusClear(byte mask, int timeoutMs = 1000)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if ((ReadIoPortByte(EC_CTRLPORT) & mask) == 0) return true;
            Thread.Sleep(1);
        }
        return false;
    }

    // Write one byte to an EC register using the ACPI EC write command.
    private static bool WriteByteToEC(byte offset, byte data)
    {
        if (!WaitStatusClear((byte)(EC_STAT_IBF | EC_STAT_OBF))) return false;
        WriteIoPortByte(EC_CTRLPORT, EC_CTRLPORT_WRITE);
        if (!WaitStatusClear(EC_STAT_IBF)) return false;
        WriteIoPortByte(EC_DATAPORT, offset);
        if (!WaitStatusClear(EC_STAT_IBF)) return false;
        WriteIoPortByte(EC_DATAPORT, data);
        if (!WaitStatusClear(EC_STAT_IBF)) return false;
        return true;
    }

    private static int Main(string[] args)
    {
        string mode = (args.Length > 0 ? args[0] : "off").Trim().ToLowerInvariant();
        byte state;
        switch (mode)
        {
            case "off":   state = 0x00; break;
            case "on":    state = 0x80; break;
            case "blink": state = 0xC0; break;
            default:
                Console.Error.WriteLine("Usage: LedDot.exe [off|on|blink]   (default: off)");
                return 2;
        }
        byte data = (byte)(state | LED_REDDOT);

        if (InitializeOls() == 0)
        {
            Console.Error.WriteLine("WinRing0 init failed. Run as administrator and keep "
                + "WinRing0x64.dll + WinRing0x64.sys next to this exe.");
            return 3;
        }

        try
        {
            if (!WriteByteToEC(TP_LED_OFFSET, data))
            {
                Console.Error.WriteLine("EC write timed out (embedded controller busy).");
                return 4;
            }
            Console.WriteLine("Red dot LED -> " + mode
                + "  (wrote 0x" + data.ToString("X2") + " to EC reg 0x0C)");
            return 0;
        }
        finally
        {
            DeinitializeOls();
        }
    }
}
