using System.Diagnostics;
using System.IO;
using System.Text;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;

namespace HeePOS.Services;

/// <summary>
/// Struk digital tanpa server: PDF lokal + tautan WhatsApp (wa.me) / email (mailto).
/// Aplikasi tidak mengirim pesan otomatis; pengguna menekan kirim di WhatsApp/email.
/// </summary>
public static class DigitalReceiptService
{
    public static string ReceiptFolder => Path.Combine(AppPaths.DataDirectory, "Struk");

    public static string ReceiptText(Sale sale, SettingsRepository? settings = null)
    {
        settings ??= new SettingsRepository();
        var sb = new StringBuilder();
        sb.AppendLine("*" + settings.StoreName + "*");
        if (!string.IsNullOrWhiteSpace(settings.StoreAddress)) sb.AppendLine(settings.StoreAddress);
        if (!string.IsNullOrWhiteSpace(settings.StorePhone)) sb.AppendLine(settings.StorePhone);
        sb.AppendLine($"No: {sale.Number}");
        sb.AppendLine($"Tanggal: {sale.CreatedAt:dd/MM/yyyy HH:mm}");
        sb.AppendLine("------------------------------");
        foreach (var item in sale.Items)
            sb.AppendLine($"{item.Name} {item.Qty:N0} x {item.UnitPrice:N0} = {item.LineTotal:N0}");
        sb.AppendLine("------------------------------");
        sb.AppendLine($"Subtotal: {sale.Subtotal:N0}");
        if (sale.ItemDiscountTotal > 0) sb.AppendLine($"Diskon item: -{sale.ItemDiscountTotal:N0}");
        if (sale.TransactionDiscount > 0) sb.AppendLine($"Diskon: -{sale.TransactionDiscount:N0}");
        if (sale.MemberDiscount > 0) sb.AppendLine($"Poin member: -{sale.MemberDiscount:N0}");
        if (sale.TierDiscount > 0) sb.AppendLine($"Diskon tier: -{sale.TierDiscount:N0}");
        if (sale.VoucherDiscount > 0) sb.AppendLine($"Voucher {sale.VoucherCode}: -{sale.VoucherDiscount:N0}");
        if (sale.TaxAmount > 0) sb.AppendLine($"Pajak: {sale.TaxAmount:N0}");
        if (sale.Rounding > 0) sb.AppendLine($"Pembulatan: -{sale.Rounding:N0}");
        sb.AppendLine($"TOTAL: {sale.Total:N0}");
        foreach (var payment in sale.Payments.Count > 0 ? sale.Payments : new List<SalePayment> { new() { Method = sale.PaymentMethod, Amount = sale.PaidAmount } })
            sb.AppendLine($"{payment.Method}: {payment.Amount:N0}");
        if (sale.ChangeAmount > 0) sb.AppendLine($"Kembali: {sale.ChangeAmount:N0}");
        sb.AppendLine("------------------------------");
        sb.AppendLine(settings.ReceiptFooter);
        return sb.ToString().TrimEnd();
    }

    public static string SavePdf(Sale sale, SettingsRepository? settings = null, string? path = null)
    {
        settings ??= new SettingsRepository();
        Directory.CreateDirectory(ReceiptFolder);
        path ??= Path.Combine(ReceiptFolder, $"Struk-{Sanitize(sale.Number)}-{sale.CreatedAt:yyyyMMdd-HHmmss}.pdf");
        new ReceiptService(settings).SaveReceiptPdf(sale, path);
        return path;
    }

    public static string NormalizePhone(string phone)
    {
        var digits = new string((phone ?? "").Where(char.IsDigit).ToArray());
        if (digits.StartsWith("0", StringComparison.Ordinal)) digits = "62" + digits[1..];
        else if (digits.StartsWith("8", StringComparison.Ordinal)) digits = "62" + digits;
        return digits;
    }

    public static string WhatsAppUrl(string phone, Sale sale, SettingsRepository? settings = null, string? pdfPath = null)
    {
        var number = NormalizePhone(phone);
        if (number.Length < 8) throw new InvalidOperationException("Nomor WhatsApp tidak valid.");
        var text = ReceiptText(sale, settings);
        if (!string.IsNullOrWhiteSpace(pdfPath)) text += "\n\nPDF struk tersimpan di komputer toko: " + pdfPath;
        return $"https://wa.me/{number}?text={Uri.EscapeDataString(text)}";
    }

    public static string MailtoUrl(string email, Sale sale, SettingsRepository? settings = null, string? pdfPath = null)
    {
        email = (email ?? "").Trim();
        if (!email.Contains('@') || email.StartsWith('@') || email.EndsWith('@'))
            throw new InvalidOperationException("Alamat email tidak valid.");
        var subject = $"Struk {sale.Number} - {(settings ?? new SettingsRepository()).StoreName}";
        var body = ReceiptText(sale, settings);
        if (!string.IsNullOrWhiteSpace(pdfPath)) body += "\n\nPDF struk tersimpan di komputer toko: " + pdfPath;
        return $"mailto:{Uri.EscapeDataString(email)}?subject={Uri.EscapeDataString(subject)}&body={Uri.EscapeDataString(body)}";
    }

    public static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Warning("receipt", "Gagal membuka tautan struk digital: " + ex.Message);
            throw new InvalidOperationException("Tidak dapat membuka aplikasi WhatsApp/email di komputer ini. Salin PDF struk secara manual.");
        }
    }

    private static string Sanitize(string value)
        => new(value.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch).ToArray());
}
