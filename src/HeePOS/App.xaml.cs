using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Services;
using HeePOS.ViewModels;

namespace HeePOS;

public partial class App : Application
{
    private static SingleInstanceGuard? _instanceGuard;

    internal static bool IsApplicationProcess =>
        string.Equals(Assembly.GetEntryAssembly()?.GetName().Name, "HeePOS", StringComparison.OrdinalIgnoreCase);

    /// <summary>Penutupan oleh aplikasi sendiri (restore, pembaruan, batal masuk, logoff) tidak ditanyakan.</summary>
    internal static bool SkipClosePrompt { get; set; }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        SkipClosePrompt = true;
        base.OnSessionEnding(e);
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var culture = CultureInfo.GetCultureInfo("id-ID");
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        System.Threading.Thread.CurrentThread.CurrentCulture = culture;
        System.Threading.Thread.CurrentThread.CurrentUICulture = culture;
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage(culture.IetfLanguageTag)));

        DispatcherUnhandledException += OnUnhandledException;

        AppLog.Info("app", $"Mulai {AppInfo.FullVersionLabel}");
        if (!IsApplicationProcess)
        {
            AppLog.Info("app", "Hosted startup; shell aplikasi tidak dibuka.");
            return;
        }

        try
        {
            _instanceGuard = SingleInstanceGuard.TryAcquire(
                SingleInstanceGuard.NameForDataDirectory(AppPaths.DataDirectory));
        }
        catch (Exception ex)
        {
            AppLog.Warning("app", "Pemeriksaan instance tunggal gagal: " + ex.Message);
        }
        if (_instanceGuard is null)
        {
            AppLog.Warning("app", "HeePOS lain sudah berjalan; instance baru dihentikan.");
            AppMessageBox.Show("HeePOS sudah berjalan di komputer ini. Gunakan jendela aplikasi yang sudah terbuka.",
                "HeePOS", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(0);
            return;
        }

        try
        {
            var cleaned = TemporaryFileCleanup.CleanupStartup();
            if (cleaned > 0) AppLog.Info("app", $"Berkas sementara dibersihkan: {cleaned} entri");
            BackupCrypto.HardenExistingKey();
            Db.Initialize();
            var viewModel = new MainViewModel();
            var window = new MainWindow { DataContext = viewModel };
            MainWindow = window;
            if (!window.SignIn())
            {
                Shutdown(0);
                return;
            }
            window.Show();
            AppLog.Info("app", "Jendela utama terbuka");
        }
        catch (Exception ex)
        {
            AppLog.Error("app", "Aplikasi gagal dimulai", ex);
            AppMessageBox.Show(
                "Aplikasi gagal dimulai.\n\n" + ex.Message +
                "\n\nJika masalah berlanjut, periksa folder data: " + AppPaths.DataDirectory,
                "HeePOS", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (!DatabaseAccess.RestartRequired && MainWindow?.DataContext is MainViewModel viewModel)
            viewModel.BackupOnExit();
        AppLog.Info("app", "Aplikasi ditutup");
        _instanceGuard?.Dispose();
        _instanceGuard = null;
        base.OnExit(e);
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLog.Error("app", "Kesalahan tak terduga", e.Exception);
        AppMessageBox.Show("Terjadi kesalahan tak terduga:\n\n" + e.Exception.Message,
            "HeePOS", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
