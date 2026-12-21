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
    private void SaveScale()
    {
        if (!_dialogs.RequireOwner()) return;
        try
        {
            var prefix = (ScalePrefix ?? "").Trim();
            if (prefix.Length is < 1 or > 3 || !prefix.All(char.IsDigit))
                throw new InvalidOperationException("Prefix timbangan harus 1-3 digit angka.");
            if (ScaleMode is not ("price" or "weight"))
                throw new InvalidOperationException("Mode timbangan harus Harga atau Berat.");
            if (!int.TryParse(ScaleValueDigits, out var valueDigits) || valueDigits is < 4 or > 6)
                throw new InvalidOperationException("Digit nilai timbangan harus 4 sampai 6.");
            if (ScalePricePer is not ("gram" or "kg"))
                throw new InvalidOperationException("Satuan harga timbangan harus per gram atau per kg.");
            _settings.SetMany([("scale.enabled", ScaleEnabled), ("scale.prefix", prefix),
                ("scale.mode", ScaleMode), ("scale.value_digits", valueDigits), ("scale.price_per", ScalePricePer)],
                "Pengaturan timbangan diperbarui");
            Status = "Pengaturan timbangan disimpan.";
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Pengaturan Timbangan"); }
    }

    private void SaveStore()
    {
        if (!_dialogs.RequireOwner()) return;
        try
        {
            if (string.IsNullOrWhiteSpace(StoreName))
                throw new InvalidOperationException("Nama toko wajib diisi.");
            _settings.SetMany([("store.name", StoreName.Trim()), ("store.address", StoreAddress.Trim()),
                ("store.phone", StorePhone.Trim())], "Identitas toko diperbarui");
            Status = "Identitas toko disimpan.";
        }
        catch (Exception ex)
        {
            _dialogs.Error(ex.Message, "Simpan Toko");
        }
    }

    private void SaveTax()
    {
        if (!_dialogs.RequireOwner()) return;
        if (!decimal.TryParse(TaxRate.Replace(',', '.'), System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out var rate) || rate < 0 || rate > 100)
        {
            _dialogs.Error("Tarif pajak harus angka 0 sampai 100.", "Pajak");
            return;
        }

        _settings.SetMany([("tax.enabled", TaxEnabled), ("tax.rate", rate),
            ("tax.included", TaxIncluded)], "Pengaturan pajak diperbarui");
        Status = "Pengaturan pajak disimpan.";
    }

    private void SaveReceipt()
    {
        if (!_dialogs.RequireOwner()) return;
        if (!int.TryParse(ReceiptCustomWidth, out var width) || width is < 40 or > 300)
        {
            _dialogs.Error("Lebar struk harus 40 sampai 300 mm.", "Struk");
            return;
        }
        _settings.SetMany([("receipt.profile", ReceiptProfile), ("receipt.custom_width_mm", width),
            ("receipt.footer", ReceiptFooter), ("receipt.auto_print", AutoPrint)], "Pengaturan struk diperbarui");
        Status = "Pengaturan struk disimpan.";
    }

    private void ChooseReceiptLogo()
    {
        if (!_dialogs.RequireOwner()) return;
        var path = _dialogs.PickFile(
            "Gambar (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp",
            "Pilih Logo Toko");
        if (path is null) return;

        _settings.SetMany([("receipt.logo_path", path)], "Logo struk diperbarui");
        ReceiptLogoPath = path;
        Status = "Logo struk disimpan.";
    }

    private void RemoveReceiptLogo()
    {
        if (!_dialogs.RequireOwner()) return;
        if (!_dialogs.Confirm("Hapus logo dari struk?", "Logo Struk")) return;
        _settings.SetMany([("receipt.logo_path", "")], "Logo struk dihapus");
        ReceiptLogoPath = "";
        Status = "Logo struk dihapus.";
    }
}
