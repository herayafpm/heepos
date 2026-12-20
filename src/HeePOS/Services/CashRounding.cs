namespace HeePOS.Services;

/// <summary>
/// Pembulatan tunai selalu ke bawah agar tidak pernah merugikan pembeli.
/// Hanya berlaku untuk pembayaran tunai penuh; nontunai dibayar sesuai angka asli.
/// </summary>
public static class CashRounding
{
    public const long MinStep = 100;
    public const long MaxStep = 500;

    /// <summary>Potongan yang perlu dikurangkan dari total; 0 bila nonaktif atau hasilnya akan nol.</summary>
    public static long Amount(long total, long step)
    {
        if (step is not (MinStep or MaxStep) || total < step) return 0;
        return total % step;
    }
}
