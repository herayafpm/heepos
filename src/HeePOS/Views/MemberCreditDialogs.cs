using System.Windows;
using System.Windows.Controls;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Views;

/// <summary>Dialog kasbon pelanggan: batas, terima pembayaran, riwayat.</summary>
internal static class MemberCreditDialogs
{
    private static Window? Owner => AppWindows.Owner;

    internal static bool SetLimit(Member member, MemberCreditRepository repo)
    {
        var d = new TradingDialog("Batas kasbon", 520, 420) { Owner = Owner };
        d.Hint($"{member.Name} · utang saat ini {Money.Format(Math.Max(0, member.CreditBalance))}. Isi 0 untuk menutup kasbon. Hanya pemilik yang dapat mengubah batas.");
        var limit = d.Field("Batas kasbon (Rp)", MoneyInput.Enable(new HintBox { Hint = "Contoh: 500000", Text = member.CreditLimit > 0 ? member.CreditLimit.ToString() : "" }));
        d.Action("Batal", () => d.DialogResult = false);
        d.Action("Simpan", () =>
        {
            var text = limit.Text.Trim();
            long value = 0;
            if (text.Length > 0 && !Money.TryParse(text, out value)) throw new InvalidOperationException("Nominal batas tidak valid.");
            repo.SetCreditLimit(member.Id, value);
            d.DialogResult = true;
        });
        return d.ShowDialog() == true;
    }

    internal static bool ReceivePayment(Member member, MemberCreditRepository repo)
    {
        var balance = repo.GetBalance(member.Id);
        var d = new TradingDialog("Terima pembayaran kasbon", 540, 560) { Owner = Owner };
        d.Hint($"{member.Name} · utang {Money.Format(Math.Max(0, balance))}. Pembayaran tunai masuk ke laci shift yang sedang terbuka.");
        var amount = d.Field("Nominal dibayar (Rp)", MoneyInput.Enable(new HintBox { Hint = "Contoh: 100000", Text = balance > 0 ? balance.ToString() : "" }));
        var method = d.Field("Metode", new ComboBox { ItemsSource = MemberCreditRepository.PaymentMethods, SelectedIndex = 0 });
        var reference = d.Field("Referensi transfer (jika transfer)", new HintBox { Hint = "No. referensi / bukti", MaxLength = 200 });
        var note = d.Field("Catatan (opsional)", new HintBox { Hint = "Mis. dibayar oleh istri", MaxLength = 1000 });
        d.Action("Batal", () => d.DialogResult = false);
        d.Action("Terima", () =>
        {
            if (!Money.TryParse(amount.Text, out var value)) throw new InvalidOperationException("Nominal tidak valid.");
            repo.ReceivePayment(member.Id, value, (string)method.SelectedItem, reference.Text, note.Text);
            d.DialogResult = true;
        });
        return d.ShowDialog() == true;
    }

    internal static bool Adjust(Member member, MemberCreditRepository repo)
    {
        var d = new TradingDialog("Koreksi saldo kasbon", 540, 480) { Owner = Owner };
        d.Hint("Hanya pemilik. Nominal negatif mengurangi utang (mis. penghapusan piutang), positif menambah. Setiap koreksi tercatat di audit.");
        var amount = d.Field("Nominal koreksi (Rp, boleh negatif)", MoneyInput.Enable(new HintBox { Hint = "Contoh: -50.000" }, allowNegative: true));
        var reason = d.Field("Alasan", new HintBox { Hint = "Wajib diisi", MaxLength = 1000 });
        d.Action("Batal", () => d.DialogResult = false);
        d.Action("Simpan", () =>
        {
            var text = amount.Text.Trim();
            var negative = text.StartsWith('-');
            if (!Money.TryParse(negative ? text[1..] : text, out var value)) throw new InvalidOperationException("Nominal tidak valid.");
            repo.Adjust(member.Id, negative ? -value : value, reason.Text);
            d.DialogResult = true;
        });
        return d.ShowDialog() == true;
    }

    internal static void History(Member member, MemberCreditRepository repo)
    {
        var d = new TradingDialog("Riwayat kasbon", 860, 560) { Owner = Owner };
        d.Hint($"{member.Name} · saldo {Money.Format(repo.GetBalance(member.Id))} (positif = berutang, negatif = kelebihan bayar). Menampilkan 100 entri terbaru.");
        var rows = repo.GetEntries(member.Id, 0, 100).Select(e => new
        {
            Waktu = e.CreatedAt.ToString("dd/MM/yyyy HH:mm"),
            Jenis = e.KindLabel,
            Nominal = Money.Format(e.Amount),
            Struk = e.SaleNumber,
            Metode = e.Method,
            Keterangan = string.Join(" · ", new[] { e.Reference, e.Note }.Where(x => x.Length > 0)),
            Petugas = e.OperatorName
        }).ToList();
        d.Body.Children.Add(new DataGrid { ItemsSource = rows, IsReadOnly = true, MinHeight = 300, AutoGenerateColumns = true, HeadersVisibility = DataGridHeadersVisibility.Column });
        d.Action("Tutup", () => d.DialogResult = true);
        d.ShowDialog();
    }
}
