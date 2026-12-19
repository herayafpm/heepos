namespace HeePOS.Services;

/// <summary>Menyusun pesan pengingat kasbon dan tautan WhatsApp (wa.me) untuk member berutang.</summary>
public static class CreditReminder
{
    /// <summary>Nomor Indonesia ke format internasional tanpa tanda plus; null bila tidak masuk akal.</summary>
    public static string? NormalizePhone(string? phone)
    {
        var digits = new string((phone ?? "").Where(char.IsDigit).ToArray());
        if (digits.StartsWith("0")) digits = "62" + digits[1..];
        else if (digits.StartsWith("8")) digits = "62" + digits;
        if (!digits.StartsWith("62") || digits.Length is < 10 or > 15) return null;
        return digits;
    }

    public static string BuildMessage(string storeName, string memberName, long balance) =>
        $"Halo {memberName}, kami dari {storeName}. Pengingat: utang kasbon Anda saat ini {Money.Format(balance)}. " +
        "Mohon pembayarannya saat berkunjung ke toko. Terima kasih.";

    public static string? BuildLink(string? phone, string message)
    {
        var number = NormalizePhone(phone);
        return number is null ? null : $"https://wa.me/{number}?text={Uri.EscapeDataString(message)}";
    }
}
