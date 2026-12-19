using System.Runtime.InteropServices;
using HeePOS.Data;
using HeePOS.Infrastructure;

namespace HeePOS.Services;

/// <summary>ESC/POS command that fires the cash drawer connected to a receipt printer (RJ11/RJ12).</summary>
public static class EscPos
{
    /// <summary>ESC p m t1 t2: pulse pin 2 (m=0) or pin 5 (m=1); on-time 120 ms, off-time 240 ms.</summary>
    public static byte[] DrawerPulse(int pin) => [0x1B, 0x70, (byte)(pin == 1 ? 1 : 0), 60, 120];
}

internal static class RawPrinter
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DocInfo
    {
        public string DocName;
        public string? OutputFile;
        public string DataType;
    }

    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool OpenPrinter(string name, out IntPtr handle, IntPtr defaults);
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr handle);
    [DllImport("winspool.drv", EntryPoint = "StartDocPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int StartDocPrinter(IntPtr handle, int level, ref DocInfo info);
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndDocPrinter(IntPtr handle);
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool StartPagePrinter(IntPtr handle);
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndPagePrinter(IntPtr handle);
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool WritePrinter(IntPtr handle, byte[] data, int count, out int written);

    /// <summary>Sends raw bytes to the named Windows printer, bypassing the driver's rendering.</summary>
    public static void Send(string printer, byte[] data)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Laci kas hanya didukung di Windows.");
        if (!OpenPrinter(printer, out var handle, IntPtr.Zero))
            throw new InvalidOperationException($"Printer \"{printer}\" tidak dapat dibuka (kode {Marshal.GetLastWin32Error()}).");
        try
        {
            var info = new DocInfo { DocName = "HeePOS laci kas", OutputFile = null, DataType = "RAW" };
            if (StartDocPrinter(handle, 1, ref info) == 0)
                throw new InvalidOperationException($"Printer menolak dokumen (kode {Marshal.GetLastWin32Error()}).");
            try
            {
                if (!StartPagePrinter(handle))
                    throw new InvalidOperationException($"Printer menolak halaman (kode {Marshal.GetLastWin32Error()}).");
                try
                {
                    if (!WritePrinter(handle, data, data.Length, out var written) || written != data.Length)
                        throw new InvalidOperationException($"Perintah laci tidak terkirim (kode {Marshal.GetLastWin32Error()}).");
                }
                finally { EndPagePrinter(handle); }
            }
            finally { EndDocPrinter(handle); }
        }
        finally { ClosePrinter(handle); }
    }
}

/// <summary>Opens the cash drawer through the receipt printer. Failures never block a sale.</summary>
public sealed class CashDrawerService
{
    private readonly SettingsRepository _settings;
    private readonly Action<string, byte[]> _send;

    public CashDrawerService(SettingsRepository settings, Action<string, byte[]>? send = null)
    {
        _settings = settings;
        _send = send ?? RawPrinter.Send;
    }

    public bool Enabled => _settings.GetBool("drawer.enabled", false);

    public string PrinterName
    {
        get
        {
            var configured = (_settings.Get("drawer.printer") ?? "").Trim();
            return configured.Length > 0 ? configured : (_settings.Get("receipt.printer") ?? "").Trim();
        }
    }

    public int Pin => _settings.Get("drawer.pin", "0") == "1" ? 1 : 0;

    /// <summary>Returns null when the drawer was opened or the feature is off; otherwise an error message.</summary>
    public string? TryOpen(bool force = false)
    {
        if (!force && !Enabled) return null;
        var printer = PrinterName;
        if (printer.Length == 0)
            return "Printer laci kas belum dipilih. Pilih printer di Pengaturan → Struk atau cetak struk sekali.";
        try
        {
            _send(printer, EscPos.DrawerPulse(Pin));
            AppLog.Info("drawer", $"laci kas dibuka printer={printer}");
            return null;
        }
        catch (Exception ex)
        {
            AppLog.Warning("drawer", "Laci kas gagal dibuka: " + ex.Message);
            return "Laci kas gagal dibuka: " + ex.Message;
        }
    }
}
