using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.ViewModels;

namespace HeePOS;

public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\HeePOS.SingleInstance";
    private static SingleInstanceGuard? _instanceGuard;

    internal static bool IsApplicationProcess =>
        string.Equals(Assembly.GetEntryAssembly()?.GetName().Name, "HeePOS", StringComparison.OrdinalIgnoreCase);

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
            _instanceGuard = SingleInstanceGuard.TryAcquire(SingleInstanceMutexName);
        }
        catch (Exception ex)
        {
            AppLog.Warning("app", "Pemeriksaan instance tunggal gagal: " + ex.Message);
        }
        if (_instanceGuard is null)
        {
            AppLog.Warning("app", "HeePOS lain sudah berjalan; instance baru dihentikan.");
            MessageBox.Show("HeePOS sudah berjalan di komputer ini. Gunakan jendela aplikasi yang sudah terbuka.",
                "HeePOS", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(0);
            return;
        }

        try
        {
            Db.Initialize();
            var viewModel = new MainViewModel();
            var window = new MainWindow { DataContext = viewModel };
            MainWindow = window;
            window.Show();
            AppLog.Info("app", "Jendela utama terbuka");
        }
        catch (Exception ex)
        {
            AppLog.Error("app", "Aplikasi gagal dimulai", ex);
            MessageBox.Show(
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
        MessageBox.Show("Terjadi kesalahan tak terduga:\n\n" + e.Exception.Message,
            "HeePOS", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
