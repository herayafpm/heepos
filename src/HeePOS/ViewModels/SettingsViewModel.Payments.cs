using System.Text.Json;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.Views;

namespace HeePOS.ViewModels;

public sealed partial class SettingsViewModel
{
    private void SavePayments()
    {
        if (!_dialogs.RequireOwner()) return;

        if (!CashEnabled && !QrisEnabled && !TransferEnabled)
        {
            _dialogs.Info("Aktifkan minimal satu metode pembayaran.", "Metode Pembayaran");
            return;
        }

        _settings.SetMany([("payment.cash", CashEnabled), ("payment.qris", QrisEnabled),
            ("payment.transfer", TransferEnabled), ("cash.rounding_step", CashRoundingStep),
            ("display.customer", CustomerDisplayEnabled), ("transfer.accounts", JsonSerializer.Serialize(Accounts
                .Where(a => !string.IsNullOrWhiteSpace(a.AccountNumber)).ToList()))],
            "Metode pembayaran diperbarui");
        Status = "Metode pembayaran disimpan.";
    }

    private void RemoveAccount()
    {
        if (SelectedAccount is not null) Accounts.Remove(SelectedAccount);
    }

    private void UploadQris()
    {
        if (!_dialogs.RequireOwner()) return;
        var path = _dialogs.PickFile("Gambar QR (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp",
            "Pilih Gambar QRIS");
        if (path is null) return;

        var payload = QrisService.DecodeFromFile(path);
        if (payload is null)
        {
            _dialogs.Error("QR tidak terbaca dari gambar. Coba gambar yang lebih jelas, " +
                           "atau tempel payload QRIS secara manual.", "QRIS");
            return;
        }

        ApplyQrisPayload(payload);
    }

    private void UseQrisPayload()
    {
        if (!_dialogs.RequireOwner()) return;
        if (string.IsNullOrWhiteSpace(QrisPaste))
        {
            _dialogs.Info("Tempel payload QRIS terlebih dahulu.", "QRIS");
            return;
        }
        ApplyQrisPayload(QrisPaste.Trim());
    }

    private void ApplyQrisPayload(string payload)
    {
        var validation = QrisService.Validate(payload);
        if (!validation.IsValid)
        {
            _dialogs.Error(validation.Message, "QRIS Tidak Valid");
            return;
        }

        var dynamicWarning = validation.IsDynamic
            ? $"\n\nPERHATIAN: QRIS ini sudah dinamis (nominal {Money.Format(validation.Amount ?? 0)}). " +
              "Aplikasi akan mengganti nominalnya, tetapi sebagian penyedia menolak QR dinamis yang diubah. " +
              "Gunakan QRIS statis untuk hasil yang lebih aman."
            : "";

        if (!_dialogs.Confirm(
                $"Gunakan QRIS merchant \"{(string.IsNullOrWhiteSpace(validation.MerchantName) ? "Tanpa nama" : validation.MerchantName)}\"?\n\n" +
                "Uji pembayaran dengan nominal kecil sebelum dipakai di toko." + dynamicWarning,
                "Simpan QRIS")) return;

        _settings.SetMany([("qris.payload", validation.Payload), ("qris.merchant", validation.MerchantName)],
            "QRIS diperbarui");
        QrisPaste = "";
        Refresh();
        Status = "QRIS disimpan. Uji dulu dengan aplikasi pembayaran.";
    }

    private void RemoveQris()
    {
        if (!_dialogs.RequireOwner()) return;
        if (!_dialogs.Confirm("Hapus QRIS tersimpan?", "QRIS")) return;
        _settings.SetMany([("qris.payload", ""), ("qris.merchant", "")], "QRIS dihapus");
        Refresh();
        Status = "QRIS dihapus.";
    }

    private void PreviewQrisAmount()
    {
        var payload = _settings.QrisPayload;
        if (string.IsNullOrWhiteSpace(payload))
        {
            _dialogs.Info("Simpan QRIS terlebih dahulu.", "QRIS");
            return;
        }

        if (!Money.TryParse(QrisTestAmount, out var amount) || amount <= 0)
            amount = 1000;

        var modified = QrisService.BuildWithAmount(payload, amount);
        if (modified is null)
        {
            _dialogs.Error("Gagal membuat QR bernominal.", "QRIS");
            return;
        }

        try
        {
            QrisPreview = UiImages.FromPng(QrisService.GeneratePng(modified, 7));
            Status = $"Pratinjau QRIS nominal {Money.Format(amount)}. Uji scan dengan aplikasi bank.";
        }
        catch (Exception ex)
        {
            _dialogs.Error(ex.Message, "QRIS");
        }
    }
}
