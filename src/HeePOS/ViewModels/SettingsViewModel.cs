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

public sealed partial class SettingsViewModel : ObservableObject, IRefreshable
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
    private string _idleLockMinutes = "0";
    private bool _backupRetentionEnabled;
    private bool _autoEncryptLegacy = true;
    private bool _backupAutoCopy = true;
    private string _backupDestinationsText = "";
    private bool _reportExportEnabled;
    private string _reportExportFolder = "";
    private string _reportExportIntervalMinutes = "1440";
    private string _reportExportDays = "1";
    private bool _reportExportPdf = true;
    private string _reportExportKeepDays = "30";
    private string _reportExportStatus = "";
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
    private bool _updateUseGitHub;
    private string _updateGitHubRepository = UpdateService.DefaultGitHubRepository;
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
        ChooseReportExportFolderCommand = new RelayCommand(ChooseReportExportFolder);
        SaveReportExportSettingsCommand = new RelayCommand(SaveReportExportConfiguration);
        ReportExportNowCommand = new RelayCommand(ExportReportNow);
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
        SaveIdleLockCommand = new RelayCommand(SaveIdleLock);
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
    public RelayCommand ChooseReportExportFolderCommand { get; }
    public RelayCommand SaveReportExportSettingsCommand { get; }
    public RelayCommand ReportExportNowCommand { get; }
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
    public RelayCommand SaveIdleLockCommand { get; }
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
    public bool BackupAutoCopy { get => _backupAutoCopy; set => Set(ref _backupAutoCopy, value); }
    public string BackupDestinationsText { get => _backupDestinationsText; set => Set(ref _backupDestinationsText, value); }
    public string BackupDestinationStatus => BackupDestinationsService.StatusText(_settings);
    public bool ReportExportEnabled { get => _reportExportEnabled; set => Set(ref _reportExportEnabled, value); }
    public string ReportExportFolder { get => _reportExportFolder; set => Set(ref _reportExportFolder, value); }
    public string ReportExportIntervalMinutes { get => _reportExportIntervalMinutes; set => Set(ref _reportExportIntervalMinutes, value); }
    public string ReportExportDays { get => _reportExportDays; set => Set(ref _reportExportDays, value); }
    public bool ReportExportPdf { get => _reportExportPdf; set => Set(ref _reportExportPdf, value); }
    public string ReportExportKeepDays { get => _reportExportKeepDays; set => Set(ref _reportExportKeepDays, value); }
    public string ReportExportStatus { get => _reportExportStatus; set => Set(ref _reportExportStatus, value); }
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
    public bool UpdateUseGitHub
    {
        get => _updateUseGitHub;
        set
        {
            if (!Set(ref _updateUseGitHub, value) || _loadingUpdateSettings) return;
            PersistUpdateSettings();
        }
    }
    public string UpdateGitHubRepository
    {
        get => _updateGitHubRepository;
        set
        {
            if (!Set(ref _updateGitHubRepository, value) || _loadingUpdateSettings) return;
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
    public string IdleLockMinutes { get => _idleLockMinutes; set => Set(ref _idleLockMinutes, value); }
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
        BackupAutoCopy = BackupDestinationsService.AutoCopyEnabled(_settings);
        BackupDestinationsText = string.Join(Environment.NewLine, BackupDestinationsService.GetDestinations(_settings));
        ReportExportEnabled = _settings.GetBool(ScheduledReportExportService.EnabledSetting, false);
        ReportExportFolder = _settings.Get(ScheduledReportExportService.FolderSetting, "");
        ReportExportIntervalMinutes = _settings.Get(ScheduledReportExportService.IntervalSetting, "1440");
        ReportExportDays = _settings.Get(ScheduledReportExportService.DaysSetting, "1");
        ReportExportPdf = !bool.TryParse(_settings.Get(ScheduledReportExportService.PdfSetting, "true"), out var exportPdf) || exportPdf;
        ReportExportKeepDays = _settings.Get(ScheduledReportExportService.KeepDaysSetting, "30");
        ReportExportStatus = ScheduledReportExportService.StatusText(_settings);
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
        IdleLockMinutes = IdleLockPolicy.Timeout(_settings).TotalMinutes
            .ToString("0", System.Globalization.CultureInfo.InvariantCulture);
        _loadingUpdateSettings = true;
        try
        {
            UpdateSource = _settings.UpdateSourceFolder;
            UpdateGitHubRepository = _settings.UpdateGitHubRepository;
            UpdateUseGitHub = _settings.UpdateUseGitHub;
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
}
