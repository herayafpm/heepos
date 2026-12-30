using System.Windows;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.Views;
using Microsoft.Win32;

namespace HeePOS.ViewModels;

public sealed class DiscountInput
{
    public bool IsPercent { get; init; }
    public long Value { get; init; }
}

public sealed class DialogService
{
    private readonly AuthService _auth;
    private readonly ReceiptService _receipt;
    private readonly SettingsRepository _settings;

    public DialogService(AuthService auth, ReceiptService receipt, SettingsRepository settings)
    {
        _auth = auth;
        _receipt = receipt;
        _settings = settings;
    }

    private static Window? Owner => AppWindows.Owner;

    public bool PrintReport(string title, string body) => _receipt.PrintReport(title, body);

    public void SaveReportPdf(string title, string body, string defaultName)
    {
        var path = SaveFile("PDF (*.pdf)|*.pdf", defaultName, "Simpan PDF");
        if (path is null) return;
        try
        {
            _receipt.SaveReportPdf(title, body, path);
            Info("PDF disimpan:\n" + path, "Simpan PDF");
        }
        catch (Exception ex) { Error(ex.Message, "Simpan PDF"); }
    }

    public void SaveReceiptPdf(Sale sale, string defaultName, bool reprint = false)
    {
        var path = SaveFile("PDF (*.pdf)|*.pdf", defaultName, "Simpan Struk PDF");
        if (path is null) return;
        try
        {
            _receipt.SaveReceiptPdf(sale, path, reprint);
            Info("PDF disimpan:\n" + path, "Simpan Struk PDF");
        }
        catch (Exception ex) { Error(ex.Message, "Simpan Struk PDF"); }
    }

    private CashDrawerService? _drawer;
    private CashDrawerService Drawer => _drawer ??= new CashDrawerService(_settings);

    public bool DrawerEnabled => Drawer.Enabled;

    /// <summary>Opens the drawer after a sale with cash. Returns an error text, or null on success/disabled.</summary>
    public string? OpenDrawerForSale() => Drawer.TryOpen();

    /// <summary>Manual "no sale" opening; audited because it is a common fraud vector.</summary>
    public string? OpenDrawerManual(string reason)
    {
        var error = Drawer.TryOpen(force: true);
        try
        {
            using var conn = Db.Open();
            using var tx = conn.BeginTransaction();
            AuditLog.Write(conn, tx, "drawer.open", error is null ? reason : reason + " (gagal: " + error + ")");
            tx.Commit();
        }
        catch (Exception ex) { AppLog.Warning("drawer", "Audit laci kas gagal: " + ex.Message); }
        return error;
    }

    public bool RequireOwner() => RequireRole(OperatorSession.IsOwner, "Masuk sebagai pemilik untuk tindakan ini.");
    public bool RequireManager() => RequireRole(OperatorSession.IsManager, "Masuk sebagai pemilik atau admin untuk tindakan ini.");
    private bool RequireRole(bool allowed, string error)
    {
        if (!allowed) { Error(error); return false; }
        // PIN milik Pemilik; Admin sudah dibuktikan dengan kata sandi akunnya.
        if (!_auth.PinEnabled || !OperatorSession.IsOwner) return true;

        var dialog = new PinDialog(_auth)
        {
            Owner = Owner
        };
        return dialog.ShowDialog() == true;
    }

    public IDisposable? ApproveAction(string action, string subject)
    {
        if(OperatorSession.IsManager) return RequireManager() ? OperatorSession.BeginApproval(action,OperatorSession.Current?.Name ?? "Pemilik lokal") : null;
        var d=new TradingDialog("Persetujuan pemilik / admin",560,460){Owner=Owner};
        d.Hint(subject + "\nIdentitas kasir tetap digunakan. Persetujuan hanya untuk tindakan ini.");
        var user=d.Field("Username pemilik atau admin",new HintBox { Hint = "Username pemilik atau admin", MaxLength=50 });
        var password=d.Field("Kata sandi",HintPassword.Create("Kata sandi"));
        d.Action("Setujui",()=>{
            if(!OperatorSession.Approve(user.Text,password.Password)) throw new InvalidOperationException("Akun pemilik/admin atau kata sandi tidak valid.");
            d.DialogResult=true;
        });
        return d.ShowDialog()==true ? OperatorSession.BeginApproval(action,user.Text.Trim()) : null;
    }

    public bool Confirm(string message, string title = "Konfirmasi")
        => AppMessageBox.Show(Owner, message, title, MessageBoxButton.YesNo,
            MessageBoxImage.Question) == MessageBoxResult.Yes;

    public string? AskSecret(string title, string message)
    {
        var dialog = new TradingDialog(title, 480, 280) { Owner = Owner };
        dialog.Hint(message);
        var password = dialog.Field("Kata sandi", HintPassword.Create("Kata sandi"));
        string? result = null;
        dialog.Action("Buka", () =>
        {
            if (password.Password.Length == 0) throw new InvalidOperationException("Kata sandi wajib diisi.");
            result = password.Password;
            dialog.DialogResult = true;
        });
        dialog.Action("Batal", () => dialog.DialogResult = false);
        return dialog.ShowDialog() == true ? result : null;
    }

    public string? AskNewSecret(string title, string message)
    {
        var dialog = new TradingDialog(title, 500, 340) { Owner = Owner };
        dialog.Hint(message);
        var password = dialog.Field("Kata sandi (minimal 8 karakter)", HintPassword.Create("Minimal 8 karakter"));
        var confirm = dialog.Field("Ulangi kata sandi", HintPassword.Create("Ketik ulang kata sandi"));
        string? result = null;
        dialog.Action("Lanjut", () =>
        {
            if (password.Password.Length < 8) throw new InvalidOperationException("Kata sandi minimal 8 karakter.");
            if (password.Password != confirm.Password) throw new InvalidOperationException("Kata sandi dan ulangi kata sandi tidak sama.");
            result = password.Password;
            dialog.DialogResult = true;
        });
        dialog.Action("Batal", () => dialog.DialogResult = false);
        return dialog.ShowDialog() == true ? result : null;
    }

    public void Info(string message, string title = "Informasi")
        => AppMessageBox.Show(Owner, message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    public void Error(string message, string title = "Terjadi Kesalahan")
    {
        AppLog.Warning("ui.error", title + ": " + message.ReplaceLineEndings(" "));
        AppMessageBox.Show(Owner, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    public DiscountInput? AskDiscount(string title, string subject)
    {
        using var approval = ApproveAction("discount",subject);
        if (approval is null) return null;
        var dialog = new DiscountDialog(title, subject) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }

    public void ShowPaymentSuccess(Sale sale)
    {
        var dialog = new PaymentSuccessDialog(sale, _receipt, _settings.AutoPrint) { Owner = Owner };
        dialog.ShowDialog();
    }

    public string? PickFile(string filter, string title)
    {
        var dialog = new OpenFileDialog { Filter = filter, Title = title, CheckFileExists = true };
        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
    }

    public string? SaveFile(string filter, string defaultName, string title)
    {
        var dialog = new SaveFileDialog { Filter = filter, FileName = defaultName, Title = title };
        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
    }
}
