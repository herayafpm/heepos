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

/// <summary>Satu baris pengaturan shortcut kasir.</summary>
public sealed class ShortcutRow(ShortcutAction action) : ObservableObject
{
    private string _gesture = Shortcuts.DefaultOf(action);
    public ShortcutAction Action => action;
    public string Label => Shortcuts.LabelOf(action);
    public string Gesture { get => _gesture; set => Set(ref _gesture, value); }
}

public sealed class SettingsViewModel : ObservableObject, IRefreshable
{
    private readonly SettingsRepository _settings;
    private readonly AuthService _auth;
    private readonly BackupService _backup;
    private readonly DialogService _dialogs;
    private readonly RestoreService _restore = new();
    private readonly UpdateService _update;

    private string _storeName = "";

    /// <summary>Diisi jendela utama: kelola akun butuh keadaan keranjang dan sesi operator.</summary>
    public System.Windows.Input.ICommand? ManageAccountsCommand { get; set; }

    /// <summary>Selain Pemilik hanya kartu akun di tab Keamanan yang ditampilkan.</summary>
    public bool OwnerOnlyVisible => OperatorSession.IsOwner;
    public int SelectedTab { get => _selectedTab; set => Set(ref _selectedTab, value); }
    private int _selectedTab;
    private const int SecurityTab = 7;
    private string _storeAddress = "";
    private string _storePhone = "";
    private bool _taxEnabled;
    private string _taxRate = "";
    private bool _taxIncluded = true;
    private string _receiptProfile = "80";
    private string _receiptCustomWidth = "80";
    private string _receiptFooter = "";
    private bool _autoPrint;
    private string _backupFolder = "";
    private string _backupQuota = "";
    private string _backupIntervalMinutes = "1440";
    private string _backupUsage = "";
    private string _legacyBackupStatus = "";
    private bool _cashEnabled;
    private bool _qrisEnabled;
    private bool _transferEnabled;
    private PaymentAccount? _selectedAccount;
    private string _qrisStatus = "";
    private string _qrisMerchant = "";
    private string _qrisPaste = "";
    private string _qrisTestAmount = "";
    private BitmapImage? _qrisPreview;
    private string _status = "";
    private bool _pinEnabled;
    private bool _backupRetentionEnabled;
    private bool _autoEncryptLegacy = true;
    private string _backupRetentionDays = "30";
    private string _offsiteDays = "7";
    private string _receiptLogoPath = "";
    private bool _scaleEnabled = true;
    private string _scalePrefix = "2";
    private string _scaleMode = "price";
    private string _scaleValueDigits = "5";
    private string _scalePricePer = "gram";
    private bool _drawerEnabled;
    private string _drawerPrinter = "";
    private string _drawerPin = "0";
    private string _databaseCheckStatus = "";
    private string _updateSource = "";
    private bool _updateAutoCheck = true;
    private bool _loadingUpdateSettings;
    private string _updateStatus = "";
    private bool _updateAvailable;
    private string _updateNewVersion = "";
    private string _updateNotes = "";
    private UpdateCheckResult? _lastUpdate;

    public SettingsViewModel(SettingsRepository settings, AuthService auth, BackupService backup,
        DialogService dialogs)
    {
        _settings = settings;
        _auth = auth;
        _backup = backup;
        _dialogs = dialogs;
        _update = new UpdateService(settings);

        SaveStoreCommand = new RelayCommand(SaveStore);
        SaveScaleCommand = new RelayCommand(SaveScale);
        CopyToUsbCommand = new RelayCommand(CopyBackupToExternal);
        SaveDrawerCommand = new RelayCommand(SaveDrawer);
        TestDrawerCommand = new RelayCommand(TestDrawer);
        SaveTaxCommand = new RelayCommand(SaveTax);
        SaveReceiptCommand = new RelayCommand(SaveReceipt);
        ChooseBackupFolderCommand = new RelayCommand(ChooseBackupFolder);
        BackupNowCommand = new RelayCommand(BackupNow);
        EncryptLegacyBackupsCommand = new RelayCommand(EncryptLegacyBackups);
        ExportBackupKeyCommand = new RelayCommand(ExportBackupKey);
        SaveBackupSettingsCommand = new RelayCommand(SaveBackupConfiguration);
        RestoreCommand = new RelayCommand(Restore);
        SavePaymentsCommand = new RelayCommand(SavePayments);
        AddAccountCommand = new RelayCommand(() => Accounts.Add(new PaymentAccount { Bank = "BCA" }));
        RemoveAccountCommand = new RelayCommand(RemoveAccount, () => SelectedAccount is not null);
        UploadQrisCommand = new RelayCommand(UploadQris);
        UseQrisPayloadCommand = new RelayCommand(UseQrisPayload);
        RemoveQrisCommand = new RelayCommand(RemoveQris);
        PreviewQrisAmountCommand = new RelayCommand(PreviewQrisAmount);
        EnablePinCommand = new RelayCommand(EnablePin, () => !PinEnabled || _auth.HasPendingSupportRecovery);
        DisablePinCommand = new RelayCommand(DisablePin, () => PinEnabled);
        ResetPinTotpCommand = new RelayCommand(ResetPinTotp, () => PinEnabled);
        SupportResetCommand = new RelayCommand(SupportReset);
        ChangeTotpCommand = new RelayCommand(ChangeTotp, () => PinEnabled);
        OpenDataFolderCommand = new RelayCommand(OpenDataFolder);
        ExportPlaintextCommand = new RelayCommand(ExportPlaintext);
        ChooseReceiptLogoCommand = new RelayCommand(ChooseReceiptLogo);
        RemoveReceiptLogoCommand = new RelayCommand(RemoveReceiptLogo);
        RefreshAuditCommand = new RelayCommand(RefreshAuditLogs);
        CheckDatabaseCommand = new RelayCommand(CheckDatabase);
        OpenLogFolderCommand = new RelayCommand(OpenLogFolder);
        ChooseUpdateFolderCommand = new RelayCommand(ChooseUpdateFolder);
        CheckUpdateCommand = new RelayCommand(CheckUpdate);
        InstallUpdateCommand = new RelayCommand(InstallUpdate, () => UpdateAvailable);
        RefreshCommand = new RelayCommand(Refresh);
        SaveShortcutsCommand = new RelayCommand(SaveShortcuts);
        ResetShortcutsCommand = new RelayCommand(() => ShowShortcuts(Shortcuts.Defaults));

        Refresh();
    }

    public ObservableCollection<PaymentAccount> Accounts { get; } = new();

    public RelayCommand SaveStoreCommand { get; }
    public RelayCommand SaveScaleCommand { get; }
    public RelayCommand SaveShortcutsCommand { get; }
    public RelayCommand ResetShortcutsCommand { get; }
    public ObservableCollection<ShortcutRow> ShortcutRows { get; } =
        new(Shortcuts.Actions.Select(a => new ShortcutRow(a)));
    public RelayCommand SaveTaxCommand { get; }
    public RelayCommand SaveReceiptCommand { get; }
    public RelayCommand ChooseBackupFolderCommand { get; }
    public RelayCommand BackupNowCommand { get; }
    public RelayCommand EncryptLegacyBackupsCommand { get; }
    public RelayCommand ExportBackupKeyCommand { get; }
    public RelayCommand SaveBackupSettingsCommand { get; }
    public RelayCommand RestoreCommand { get; }
    public RelayCommand SavePaymentsCommand { get; }
    public RelayCommand AddAccountCommand { get; }
    public RelayCommand RemoveAccountCommand { get; }
    public RelayCommand UploadQrisCommand { get; }
    public RelayCommand UseQrisPayloadCommand { get; }
    public RelayCommand RemoveQrisCommand { get; }
    public RelayCommand PreviewQrisAmountCommand { get; }
    public RelayCommand EnablePinCommand { get; }
    public RelayCommand DisablePinCommand { get; }
    public RelayCommand ResetPinTotpCommand { get; }
    public RelayCommand SupportResetCommand { get; }
    public RelayCommand ChangeTotpCommand { get; }
    public RelayCommand OpenDataFolderCommand { get; }
    public RelayCommand ExportPlaintextCommand { get; }
    public RelayCommand ChooseReceiptLogoCommand { get; }
    public RelayCommand RemoveReceiptLogoCommand { get; }
    public RelayCommand RefreshAuditCommand { get; }
    public RelayCommand CheckDatabaseCommand { get; }
    public RelayCommand OpenLogFolderCommand { get; }
    public RelayCommand ChooseUpdateFolderCommand { get; }
    public RelayCommand CheckUpdateCommand { get; }
    public RelayCommand InstallUpdateCommand { get; }
    public RelayCommand RefreshCommand { get; }

    public ObservableCollection<AuditLogEntry> AuditLogs { get; } = new();

    public string StoreName { get => _storeName; set => Set(ref _storeName, value); }
    public string StoreAddress { get => _storeAddress; set => Set(ref _storeAddress, value); }
    public string StorePhone { get => _storePhone; set => Set(ref _storePhone, value); }
    public bool ScaleEnabled { get => _scaleEnabled; set => Set(ref _scaleEnabled, value); }
    public string ScalePrefix { get => _scalePrefix; set => Set(ref _scalePrefix, value); }
    public string ScaleMode { get => _scaleMode; set => Set(ref _scaleMode, value); }
    public string ScaleValueDigits { get => _scaleValueDigits; set => Set(ref _scaleValueDigits, value); }
    public bool DrawerEnabled { get => _drawerEnabled; set => Set(ref _drawerEnabled, value); }
    public string DrawerPrinter { get => _drawerPrinter; set => Set(ref _drawerPrinter, value); }
    public string DrawerPin { get => _drawerPin; set => Set(ref _drawerPin, value); }
    public IReadOnlyList<string> InstalledPrinters { get; } = ListPrinters();
    public RelayCommand SaveDrawerCommand { get; }
    public RelayCommand TestDrawerCommand { get; }

    private static IReadOnlyList<string> ListPrinters()
    {
        try
        {
            using var server = new System.Printing.LocalPrintServer();
            return server.GetPrintQueues().Select(q => q.FullName).OrderBy(n => n).ToList();
        }
        catch { return []; }
    }

    private void SaveDrawer()
    {
        if (!_dialogs.RequireOwner()) return;
        try
        {
            if (DrawerPin is not ("0" or "1")) throw new InvalidOperationException("Pin laci harus 2 atau 5.");
            _settings.SetMany([("drawer.enabled", DrawerEnabled), ("drawer.printer", (DrawerPrinter ?? "").Trim()),
                ("drawer.pin", DrawerPin)], "Pengaturan laci kas diperbarui");
            Status = "Pengaturan laci kas disimpan.";
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Laci Kas"); }
    }

    private void TestDrawer()
    {
        if (!_dialogs.RequireOwner()) return;
        SaveDrawer();
        var error = _dialogs.OpenDrawerManual("Uji buka laci dari Pengaturan");
        if (error is null) Status = "Perintah buka laci dikirim. Jika laci tidak terbuka, coba pin lain atau periksa kabel RJ11 ke printer.";
        else _dialogs.Error(error, "Laci Kas");
    }

    public string ScalePricePer { get => _scalePricePer; set => Set(ref _scalePricePer, value); }
    public bool TaxEnabled { get => _taxEnabled; set => Set(ref _taxEnabled, value); }
    public string TaxRate { get => _taxRate; set => Set(ref _taxRate, value); }
    public bool TaxIncluded { get => _taxIncluded; set => Set(ref _taxIncluded, value); }
    public string ReceiptProfile { get => _receiptProfile; set => Set(ref _receiptProfile, value); }
    public string ReceiptCustomWidth { get => _receiptCustomWidth; set => Set(ref _receiptCustomWidth, value); }
    public string ReceiptFooter { get => _receiptFooter; set => Set(ref _receiptFooter, value); }
    public bool AutoPrint { get => _autoPrint; set => Set(ref _autoPrint, value); }
    public string BackupFolder { get => _backupFolder; set => Set(ref _backupFolder, value); }
    public string BackupQuota { get => _backupQuota; set => Set(ref _backupQuota, value); }
    public string BackupIntervalMinutes { get => _backupIntervalMinutes; set => Set(ref _backupIntervalMinutes, value); }
    public string BackupUsage { get => _backupUsage; set => Set(ref _backupUsage, value); }
    public bool BackupRetentionEnabled { get => _backupRetentionEnabled; set => Set(ref _backupRetentionEnabled, value); }
    public bool AutoEncryptLegacy { get => _autoEncryptLegacy; set => Set(ref _autoEncryptLegacy, value); }
    public string OffsiteDays { get => _offsiteDays; set => Set(ref _offsiteDays, value); }
    public string OffsiteStatus => OffsiteBackup.StatusText(_settings);
    public RelayCommand CopyToUsbCommand { get; }

    /// <summary>Asks for a destination (USB) and copies the newest backup there, with verification.</summary>
    public void CopyBackupToExternal()
    {
        if (!_dialogs.RequireOwner()) return;
        try
        {
            if (OffsiteBackup.FindLatest(_settings.BackupFolder) is null)
            {
                _dialogs.Info("Belum ada file backup. Jalankan Backup Sekarang terlebih dahulu.", "Salin Backup ke USB");
                return;
            }
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Pilih folder di USB atau komputer lain" };
            if (dialog.ShowDialog() != true) return;
            var target = dialog.FolderName;
            var result = BackgroundOperationWindow.Run(AppWindows.Owner, "Salin Backup",
                (progress, _) =>
                {
                    progress.Report(new OperationProgress("Menyalin dan memverifikasi backup..."));
                    return OffsiteBackup.CopyLatest(_settings, target);
                }, allowCancellation: false);
            var message = "Backup disalin dan diverifikasi:\n" + result.TargetFile +
                "\n\nSimpan USB di tempat aman. File backup.key tidak ikut disalin; simpan terpisah (Ekspor Kunci Backup).";
            if (result.SameDriveAsData)
                message += "\n\nPERHATIAN: lokasi ini satu drive dengan data HeePOS, jadi belum aman dari kerusakan disk.";
            _dialogs.Info(message, "Salin Backup ke USB");
            OnPropertyChanged(nameof(OffsiteStatus));
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Salin Backup ke USB"); }
    }

    public string BackupRetentionDays { get => _backupRetentionDays; set => Set(ref _backupRetentionDays, value); }

    public string ReceiptLogoPath
    {
        get => _receiptLogoPath;
        set
        {
            if (!Set(ref _receiptLogoPath, value)) return;
            OnPropertyChanged(nameof(ReceiptLogoName));
            OnPropertyChanged(nameof(HasReceiptLogo));
        }
    }
    public string ReceiptLogoName => string.IsNullOrWhiteSpace(ReceiptLogoPath)
        ? "Belum ada logo"
        : Path.GetFileName(ReceiptLogoPath);
    public bool HasReceiptLogo => !string.IsNullOrWhiteSpace(ReceiptLogoPath);

    public string DatabaseCheckStatus { get => _databaseCheckStatus; set => Set(ref _databaseCheckStatus, value); }

    public string UpdateSource
    {
        get => _updateSource;
        set
        {
            if (!Set(ref _updateSource, value) || _loadingUpdateSettings) return;
            PersistUpdateSettings();
        }
    }
    public bool UpdateAutoCheck
    {
        get => _updateAutoCheck;
        set
        {
            if (!Set(ref _updateAutoCheck, value) || _loadingUpdateSettings) return;
            PersistUpdateSettings();
        }
    }
    public string UpdateStatus { get => _updateStatus; set => Set(ref _updateStatus, value); }
    public string UpdateNotes { get => _updateNotes; set => Set(ref _updateNotes, value); }
    public string UpdateNewVersion { get => _updateNewVersion; set => Set(ref _updateNewVersion, value); }
    public bool UpdateAvailable
    {
        get => _updateAvailable;
        set
        {
            if (!Set(ref _updateAvailable, value)) return;
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }
    public string ChangelogText => AppInfo.GetChangelog();
    public string VersionLabel => AppInfo.FullVersionLabel;

    public bool CashEnabled { get => _cashEnabled; set => Set(ref _cashEnabled, value); }
    public bool QrisEnabled { get => _qrisEnabled; set => Set(ref _qrisEnabled, value); }
    public bool TransferEnabled { get => _transferEnabled; set => Set(ref _transferEnabled, value); }
    private long _cashRoundingStep;
    private bool _customerDisplayEnabled;
    public long CashRoundingStep { get => _cashRoundingStep; set => Set(ref _cashRoundingStep, value); }
    public bool CustomerDisplayEnabled { get => _customerDisplayEnabled; set => Set(ref _customerDisplayEnabled, value); }
    public PaymentAccount? SelectedAccount { get => _selectedAccount; set => Set(ref _selectedAccount, value); }
    public string QrisStatus { get => _qrisStatus; set => Set(ref _qrisStatus, value); }
    public string QrisMerchant { get => _qrisMerchant; set => Set(ref _qrisMerchant, value); }
    public string QrisPaste { get => _qrisPaste; set => Set(ref _qrisPaste, value); }
    public string QrisTestAmount { get => _qrisTestAmount; set => Set(ref _qrisTestAmount, value); }
    public BitmapImage? QrisPreview { get => _qrisPreview; set => Set(ref _qrisPreview, value); }
    public string Status { get => _status; set => Set(ref _status, value); }
    public bool PinEnabled
    {
        get => _pinEnabled;
        set
        {
            if (!Set(ref _pinEnabled, value)) return;
            OnPropertyChanged(nameof(SecurityStatus));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }
    public string PinSetupLabel => _auth.HasPendingSupportRecovery ? "Lanjutkan Pemulihan PIN" : "Aktifkan PIN + Authenticator";
    public string SecurityStatus => _auth.HasPendingSupportRecovery
        ? "Pemulihan belum selesai. Lanjutkan setup PIN sebelum token kedaluwarsa; PIN lama masih berlaku."
        : PinEnabled
        ? (_auth.HasTotp ? "PIN aktif, authenticator terdaftar." : "PIN aktif, authenticator tidak terbaca.")
        : "PIN belum diaktifkan. Tindakan sensitif tidak meminta PIN.";

    public string InstallId => _auth.InstallId;
    public bool SupportConfigured => _auth.SupportConfigured;
    public string DataPath => AppPaths.DataDirectory;

    private void ShowShortcuts(Shortcuts shortcuts)
    {
        foreach (var row in ShortcutRows) row.Gesture = shortcuts[row.Action];
    }

    private void SaveShortcuts()
    {
        if (!_dialogs.RequireOwner()) return;
        try
        {
            Shortcuts.Save(_settings, ShortcutRows.ToDictionary(r => r.Action, r => r.Gesture));
            Status = "Shortcut disimpan. Berlaku saat layar Kasir dibuka.";
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Shortcut Kasir"); }
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(OwnerOnlyVisible));
        if (!OwnerOnlyVisible) SelectedTab = SecurityTab;
        ShowShortcuts(Shortcuts.Load(_settings));
        StoreName = _settings.StoreName;
        StoreAddress = _settings.StoreAddress;
        StorePhone = _settings.StorePhone;
        ScaleEnabled = _settings.GetBool("scale.enabled", true);
        ScalePrefix = _settings.Get("scale.prefix", "2");
        ScaleMode = _settings.Get("scale.mode", "price");
        ScaleValueDigits = _settings.Get("scale.value_digits", "5");
        ScalePricePer = _settings.Get("scale.price_per", "gram");
        DrawerEnabled = _settings.GetBool("drawer.enabled", false);
        DrawerPrinter = _settings.Get("drawer.printer", "");
        DrawerPin = _settings.Get("drawer.pin", "0");
        TaxEnabled = _settings.TaxEnabled;
        TaxRate = _settings.TaxRate.ToString("0.##");
        TaxIncluded = _settings.TaxIncluded;
        ReceiptProfile = _settings.ReceiptProfile;
        ReceiptCustomWidth = _settings.ReceiptCustomWidthMm.ToString();
        ReceiptFooter = _settings.ReceiptFooter;
        AutoPrint = _settings.AutoPrint;
        BackupFolder = _settings.BackupFolder;
        BackupQuota = _settings.BackupQuotaGb.ToString();
        BackupIntervalMinutes = _settings.BackupIntervalMinutes.ToString();
        BackupRetentionEnabled = _settings.BackupRetentionEnabled;
        AutoEncryptLegacy = !bool.TryParse(_settings.Get("backup.auto_encrypt_legacy", "true"), out var autoLegacy) || autoLegacy;
        BackupRetentionDays = _settings.BackupRetentionDays.ToString();
        OffsiteDays = OffsiteBackup.ReminderDays(_settings).ToString();
        ReceiptLogoPath = _settings.ReceiptLogoPath;
        CashEnabled = _settings.CashEnabled;
        QrisEnabled = _settings.QrisEnabled;
        CashRoundingStep = _settings.CashRoundingStep;
        CustomerDisplayEnabled = _settings.CustomerDisplayEnabled;
        TransferEnabled = _settings.TransferEnabled;

        Accounts.Clear();
        foreach (var account in _settings.PaymentAccounts) Accounts.Add(account);

        var validation = QrisService.Validate(_settings.QrisPayload);
        if (validation.IsValid)
        {
            QrisStatus = validation.IsDynamic
                ? $"QRIS valid, tetapi ini QR dinamis (nominal {Money.Format(validation.Amount ?? 0)}). " +
                  "Mengganti nominal mungkin ditolak penyedia. Gunakan QRIS statis untuk hasil terbaik."
                : "QRIS statis tersimpan dan valid.";
            QrisMerchant = string.IsNullOrWhiteSpace(validation.MerchantName) ? "Merchant QRIS" : validation.MerchantName;
            try
            {
                QrisPreview = UiImages.FromPng(QrisService.GeneratePng(validation.Payload, 5));
            }
            catch { QrisPreview = null; }
        }
        else
        {
            QrisStatus = string.IsNullOrWhiteSpace(_settings.QrisPayload)
                ? "Belum ada QRIS tersimpan."
                : "QRIS tersimpan tidak valid: " + validation.Message;
            QrisMerchant = "";
            QrisPreview = null;
        }

        PinEnabled = _auth.PinEnabled;
        _loadingUpdateSettings = true;
        try
        {
            UpdateSource = _settings.UpdateSourceFolder;
            UpdateAutoCheck = _settings.UpdateAutoCheck;
        }
        finally
        {
            _loadingUpdateSettings = false;
        }
        OnPropertyChanged(nameof(SecurityStatus));
        OnPropertyChanged(nameof(InstallId));
        OnPropertyChanged(nameof(SupportConfigured));
        OnPropertyChanged(nameof(PinSetupLabel));
        OnPropertyChanged(nameof(SecurityStatus));
        EnablePinCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(ChangelogText));
        OnPropertyChanged(nameof(VersionLabel));
        UpdateBackupUsage();
        RefreshAuditLogs();
    }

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

    private void ChooseBackupFolder()
    {
        if (!_dialogs.RequireOwner()) return;
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Pilih folder backup",
            InitialDirectory = Directory.Exists(BackupFolder) ? BackupFolder : AppPaths.DefaultBackupFolder
        };
        if (dialog.ShowDialog() != true) return;

        _settings.BackupFolder = dialog.FolderName;
        BackupFolder = dialog.FolderName;
        UpdateBackupUsage();
        Status = "Folder backup disimpan.";
    }

    private void BackupNow()
    {
        if (!_dialogs.RequireOwner()) return;
        try
        {
            SaveBackupSettings();
            var result = BackgroundOperationWindow.Run(AppWindows.Owner, "Backup Data",
                (progress, _) =>
                {
                    progress.Report(new OperationProgress("Membuat dan memvalidasi backup..."));
                    return _backup.BackupNow();
                }, allowCancellation: false);
            if (result.Success)
                _dialogs.Info(result.Message, "Backup");
            else
                _dialogs.Error(result.Message, "Backup");
            UpdateBackupUsage();
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Backup"); }
    }

    private void Restore()
    {
        if (!_dialogs.RequireOwner()) return;

        var path = _dialogs.PickFile(
            "Backup database (*.db)|*.db|Semua file (*.*)|*.*",
            "Pulihkan Data dari Backup");
        if (path is null) return;

        string? keyPath = null;
        if (BackupCrypto.IsEncrypted(path) && !BackupCrypto.HasKey)
        {
            keyPath = _dialogs.PickFile(
                "Kunci backup (backup.key)|backup.key|Semua file (*.*)|*.*",
                "Pilih Kunci Backup");
            if (keyPath is null)
            {
                _dialogs.Info("Backup ini terenkripsi. Pilih file backup.key dari komputer asal, " +
                    "atau salin file tersebut ke folder data HeePOS.", "Kunci Backup Diperlukan");
                return;
            }
        }
        if (keyPath is not null && !BackupCrypto.IsValidKeyFile(keyPath))
        {
            _dialogs.Error("File kunci backup tidak valid. Pilih file backup.key yang benar.", "Kunci Backup");
            return;
        }

        var validation = _restore.Validate(path, keyPath);
        if (!validation.IsValid && BackupCrypto.IsEncrypted(path) && BackupCrypto.HasKey)
        {
            // The local key belongs to this PC; let the operator pick the source key.
            var chosen = _dialogs.PickFile(
                "Kunci backup (backup.key)|backup.key|Semua file (*.*)|*.*",
                "Pilih Kunci Backup Asal");
            if (chosen is not null)
            {
                if (!BackupCrypto.IsValidKeyFile(chosen))
                {
                    _dialogs.Error("File kunci backup tidak valid. Pilih file backup.key yang benar.", "Kunci Backup");
                    return;
                }
                keyPath = chosen;
                validation = _restore.Validate(path, keyPath);
            }
        }
        if (!validation.IsValid)
        {
            _dialogs.Error(validation.Message, "Backup Tidak Valid");
            return;
        }

        var lastSale = validation.LastSale?.ToString("dd/MM/yyyy HH:mm") ?? "-";
        var message =
            $"Toko: {validation.StoreName}\n" +
            $"Produk: {validation.ProductCount:N0}\n" +
            $"Transaksi: {validation.SaleCount:N0}\n" +
            $"Transaksi terakhir: {lastSale}\n" +
            $"Skema data: {validation.SchemaVersion}\n\n" +
            "Data yang ada sekarang akan dicadangkan otomatis, lalu diganti dengan data dari backup. " +
            "Aplikasi akan ditutup setelah pemulihan.\n\nLanjutkan?";

        if (!_dialogs.Confirm(message, "Pulihkan Data")) return;

        var result = _restore.Restore(path, stopDatabaseAccess: true, keyPath);
        if (!result.Success)
        {
            _dialogs.Error(result.Message, "Pemulihan Gagal");
            return;
        }

        var info = result.Message + "\n\n";
        if (result.BackupFolder.Length > 0)
            info += "Data lama dicadangkan di:\n" + result.BackupFolder + "\n\n";
        info += "Aplikasi akan ditutup. Buka kembali untuk memakai data hasil pemulihan.";
        _dialogs.Info(info, "Pemulihan Berhasil");
        App.SkipClosePrompt = true;
        Application.Current.Shutdown();
    }

    private void EncryptLegacyBackups()
    {
        if (!_dialogs.RequireOwner()) return;
        if (!_dialogs.Confirm("Enkripsi backup lama dan backup pra-migrasi yang masih plaintext? " +
                "Setiap file divalidasi sebelum dan sesudah diganti; file tidak valid tidak diubah.",
                "Enkripsi Backup Lama"))
            return;
        try
        {
            var result = _backup.EncryptLegacyBackups();
            _dialogs.Info(result.Message, "Enkripsi Backup Lama");
            UpdateBackupUsage();
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Enkripsi Backup Lama"); }
    }

    private void ExportPlaintext()
    {
        if (!_dialogs.RequireOwner()) return;
        if (!_dialogs.Confirm("Ekspor database TANPA enkripsi (skema 11) untuk rollback ke HeePOS 1.2.7?\n\n" +
                "File hasil ekspor tidak terenkripsi. Simpan di tempat aman dan hapus setelah digunakan.",
                "Ekspor Database Plaintext"))
            return;
        var path = _dialogs.SaveFile("SQLite database (*.db)|*.db",
            $"pos-plaintext-{DateTime.Today:yyyyMMdd}.db", "Ekspor Database Plaintext");
        if (path is null) return;
        try
        {
            Db.ExportPlaintextDatabase(path, schemaVersion: 11);
            _dialogs.Info("Database plaintext skema 11 disimpan:\n" + path +
                "\n\nFile ini dapat dibuka oleh HeePOS 1.2.7. Jaga kerahasiaannya.",
                "Ekspor Database Plaintext");
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Ekspor Database Plaintext"); }
    }

    public string BackupKeyStatus => BackupKeyExport.StatusText(_settings);

    private void ExportBackupKey()
    {
        if (!_dialogs.RequireOwner()) return;
        try
        {
            if (!BackupCrypto.HasKey)
            {
                _dialogs.Info("Kunci backup belum dibuat. Lakukan backup pertama terlebih dahulu.",
                    "Ekspor Kunci Backup");
                return;
            }
            var target = _dialogs.SaveFile(
                "Kunci backup (backup.key)|backup.key|Semua file (*.*)|*.*",
                "backup.key", "Ekspor Kunci Backup");
            if (target is null) return;
            if (string.Equals(Path.GetFullPath(target), Path.GetFullPath(BackupCrypto.KeyPath),
                    StringComparison.OrdinalIgnoreCase))
            {
                _dialogs.Info("Pilih lokasi lain agar kunci asli tidak tertimpa.", "Ekspor Kunci Backup");
                return;
            }
            var sameDrive = BackupKeyExport.Export(target, _settings);
            _dialogs.Info("Kunci backup disimpan dan salinannya sudah diverifikasi. Jaga kerahasiaan file ini karena bersama backup " +
                "file ini diperlukan untuk memulihkan data di komputer lain." +
                (sameDrive ? "\n\nPERHATIAN: lokasi ini satu drive dengan data HeePOS. Salin juga ke flashdisk atau komputer lain." : ""),
                "Ekspor Kunci Backup");
            OnPropertyChanged(nameof(BackupKeyStatus));
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Ekspor Kunci Backup"); }
    }

    private void SaveBackupConfiguration()
    {
        if (!_dialogs.RequireOwner()) return;
        try
        {
            SaveBackupSettings(); UpdateBackupUsage();
            Status = "Pengaturan backup disimpan.";
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Pengaturan Backup"); }
    }

    private void SaveBackupSettings()
    {
        if (string.IsNullOrWhiteSpace(BackupFolder))
            throw new InvalidOperationException("Folder backup wajib diisi.");
        if (!long.TryParse(BackupQuota, out var quota) || quota < 1 || quota > BackupService.MaxQuotaGb)
            throw new InvalidOperationException($"Kuota backup harus 1 sampai {BackupService.MaxQuotaGb} GB.");
        if (!int.TryParse(BackupRetentionDays, out var days) || days is < 1 or > 3650)
            throw new InvalidOperationException("Retensi backup harus 1 sampai 3650 hari.");
        if (!long.TryParse(BackupIntervalMinutes, out var interval) ||
            interval is < BackupSchedule.MinIntervalMinutes or > BackupSchedule.MaxIntervalMinutes)
            throw new InvalidOperationException("Interval backup harus 15 sampai 1440 menit.");
        if (!int.TryParse(OffsiteDays, out var offsiteDays) || offsiteDays is < 0 or > 365)
            throw new InvalidOperationException("Pengingat salin backup harus 0 (nonaktif) sampai 365 hari.");
        _settings.SetMany([("backup.offsite_days", offsiteDays), ("backup.folder", BackupFolder.Trim()), ("backup.interval_minutes", interval), ("backup.quota_gb", quota),
            ("backup.retention_enabled", BackupRetentionEnabled), ("backup.retention_days", days),
            ("backup.auto_encrypt_legacy", AutoEncryptLegacy)],
            "Pengaturan backup diperbarui");
    }

    public string LegacyBackupStatus
    {
        get => _legacyBackupStatus;
        private set
        {
            if (_legacyBackupStatus == value) return;
            _legacyBackupStatus = value;
            OnPropertyChanged();
        }
    }

    private void UpdateBackupUsage()
    {
        var usage = _backup.GetUsage();
        BackupUsage = $"{BackupService.FormatSize(usage.UsedBytes)} dari batas " +
                      $"{BackupService.FormatSize(usage.QuotaBytes)} ({usage.Percent:N0}%)";
        try
        {
            var legacy = _backup.CountLegacyPlaintextBackups();
            LegacyBackupStatus = legacy > 0
                ? $"{legacy:N0} backup lama belum terenkripsi. Klik Enkripsi Backup Lama."
                : "";
        }
        catch (Exception ex)
        {
            AppLog.Warning("backup", "Pemeriksaan backup lama gagal: " + ex.Message);
            LegacyBackupStatus = "";
        }
    }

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

    private void EnablePin()
    {
        var dialog = new PinSetupWindow(_auth, _auth.HasPendingSupportRecovery) { Owner = AppWindows.Owner };
        if (dialog.ShowDialog() == true)
        {
            Refresh();
            _dialogs.Info("PIN dan authenticator aktif. Simpan aplikasi authenticator di ponsel Anda.",
                "Keamanan");
        }
    }

    private void DisablePin()
    {
        if (!_dialogs.RequireOwner()) return;
        if (!_dialogs.Confirm("Nonaktifkan PIN? Tindakan sensitif tidak akan meminta PIN lagi.", "Keamanan"))
            return;
        _auth.DisablePin();
        Refresh();
        Status = "PIN dinonaktifkan.";
    }

    private void ResetPinTotp()
    {
        var dialog = new TotpResetWindow(_auth) { Owner = AppWindows.Owner };
        if (dialog.ShowDialog() == true)
        {
            Refresh();
            _dialogs.Info("PIN berhasil direset menggunakan authenticator.", "Keamanan");
        }
    }

    private void SupportReset()
    {
        if (_auth.HasPendingSupportRecovery) { EnablePin(); return; }
        var dialog = new SupportResetWindow(_auth) { Owner = AppWindows.Owner };
        if (dialog.ShowDialog() != true) return;

        var setup = new PinSetupWindow(_auth, _auth.HasPendingSupportRecovery) { Owner = AppWindows.Owner };
        if (setup.ShowDialog() == true)
        {
            Refresh();
            _dialogs.Info("PIN baru dan authenticator baru berhasil didaftarkan.", "Bantuan Reset");
        }
        else
        {
            Refresh();
            _dialogs.Info("Pemulihan belum selesai. Gunakan Lanjutkan Pemulihan PIN di Pengaturan; " +
                          "setup dapat dilanjutkan setelah aplikasi dibuka ulang selama token belum kedaluwarsa.", "Bantuan Reset");
        }
    }

    private void ChangeTotp()
    {
        if (!_dialogs.RequireOwner()) return;
        var dialog = new TotpEnrollWindow(_auth) { Owner = AppWindows.Owner };
        if (dialog.ShowDialog() == true && dialog.ResultSecret is not null && dialog.ResultCode is not null)
        {
            try
            {
                _auth.ChangeTotp(dialog.ResultSecret, dialog.ResultCode);
                Refresh();
                _dialogs.Info("Authenticator berhasil diganti.", "Keamanan");
            }
            catch (Exception ex)
            {
                _dialogs.Error(ex.Message, "Keamanan");
            }
        }
    }

    private void OpenDataFolder()
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", AppPaths.DataDirectory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _dialogs.Error(ex.Message, "Folder Data");
        }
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

    private void RefreshAuditLogs()
    {
        AuditLogs.Clear();
        foreach (var entry in _settings.GetAuditLogs(500)) AuditLogs.Add(entry);
    }

    private void CheckDatabase()
    {
        var result = Db.CheckIntegrity();
        DatabaseCheckStatus = result.Message;
        if (result.Ok)
        {
            _dialogs.Info(result.Message, "Periksa Database");
        }
        else
        {
            _dialogs.Error(result.Message +
                "\n\nSegera buat backup, lalu pulihkan dari backup terakhir yang valid. " +
                "Jangan menambah transaksi baru sebelum data dipulihkan.", "Periksa Database");
        }
    }

    private void OpenLogFolder()
    {
        try
        {
            Directory.CreateDirectory(AppLog.Folder);
            Process.Start(new ProcessStartInfo("explorer.exe", AppLog.Folder) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _dialogs.Error(ex.Message, "Folder Log");
        }
    }

    private void ChooseUpdateFolder()
    {
        if (!_dialogs.RequireOwner()) return;
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Pilih folder sumber pembaruan",
            InitialDirectory = Directory.Exists(UpdateSource) ? UpdateSource : ""
        };
        if (dialog.ShowDialog() != true) return;

        UpdateSource = dialog.FolderName;
        Status = "Folder pembaruan disimpan.";
    }

    private void PersistUpdateSettings()
    {
        var source = UpdateSource.Trim();
        if (source == _settings.UpdateSourceFolder && UpdateAutoCheck == _settings.UpdateAutoCheck) return;
        try
        {
            _settings.SetMany([("update.source", source), ("update.auto_check", UpdateAutoCheck)],
                "Pengaturan pembaruan diperbarui");
        }
        catch (Exception ex)
        {
            AppLog.Error("settings.update", "Gagal menyimpan pengaturan pembaruan", ex);
            Status = "Gagal menyimpan pengaturan pembaruan: " + ex.Message;
        }
    }

    private void CheckUpdate()
    {
        if (!_dialogs.RequireOwner()) return;
        PersistUpdateSettings();

        var result = _update.Check(UpdateSource);
        _lastUpdate = result;
        UpdateAvailable = result.Available;
        UpdateNewVersion = result.NewVersion;
        UpdateNotes = result.Notes;
        UpdateStatus = result.Message;
        if (result.Success)
            _settings.UpdateLastCheck = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

        if (!result.Success)
        {
            _dialogs.Error(result.Message, "Periksa Pembaruan");
            return;
        }

        if (!result.Available)
        {
            _dialogs.Info(result.Message, "Periksa Pembaruan");
            return;
        }

        var size = result.PackageSize > 0 ? BackupService.FormatSize(result.PackageSize) : "-";
        _dialogs.Info(
            $"{result.Message}\n\nVersi terpasang: {AppInfo.Version}\n" +
            $"Versi baru: {result.NewVersion}\nUkuran paket: {size}\n\n" +
            "Buat backup data, lalu klik \"Pasang Pembaruan\".",
            "Pembaruan Tersedia");
    }

    private void InstallUpdate()
    {
        if (!_dialogs.RequireOwner()) return;
        if (_lastUpdate is null || !_lastUpdate.Available) return;
        if (!_dialogs.Confirm(
                $"Pasang pembaruan {_lastUpdate.NewVersion}?\n\n" +
                "Aplikasi akan ditutup, installer dijalankan senyap, lalu aplikasi dibuka kembali. " +
                "Pastikan data sudah dibackup dan jangan mematikan komputer saat proses berlangsung.",
                "Pasang Pembaruan")) return;

        try
        {
            _update.Apply(_lastUpdate);
            _dialogs.Info("Installer pembaruan sedang dijalankan. Aplikasi akan ditutup dan dibuka kembali otomatis.",
                "Pasang Pembaruan");
            App.SkipClosePrompt = true;
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            _dialogs.Error("Gagal memasang pembaruan: " + ex.Message, "Pasang Pembaruan");
        }
    }
}
