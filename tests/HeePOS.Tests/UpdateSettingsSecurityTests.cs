using HeePOS.Data;
using HeePOS.Services;
using HeePOS.ViewModels;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class UpdateSettingsSecurityTests
{
    [Fact]
    public void Update_settings_changes_are_not_persisted_until_explicit_save()
    {
        var settings = new SettingsRepository();
        var oldSource = settings.UpdateSourceFolder;
        var oldRepository = settings.UpdateGitHubRepository;
        var oldMode = settings.UpdateMode;
        var oldAuto = settings.UpdateAutoCheck;
        try
        {
            settings.SetMany([
                ("update.source", @"C:\Update Lama"),
                ("update.github_repo", "lama/repo"),
                ("update.mode", UpdateService.ModeFolder),
                ("update.auto_check", true)
            ], "uji pengaturan update");
            var auth = new AuthService(settings);
            var dialogs = new DialogService(auth, new ReceiptService(settings), settings);
            var vm = new SettingsViewModel(settings, auth, new BackupService(settings), dialogs);
            Assert.Equal(@"C:\Update Lama", vm.UpdateSource);
            Assert.Equal("lama/repo", vm.UpdateGitHubRepository);

            vm.UpdateSource = @"C:\Update Baru";
            vm.UpdateGitHubRepository = "baru/repo";
            vm.UpdateUseGitHub = true;
            vm.UpdateAutoCheck = false;
            Assert.Equal(@"C:\Update Lama", settings.UpdateSourceFolder);
            Assert.Equal("lama/repo", settings.UpdateGitHubRepository);
            Assert.Equal(UpdateService.ModeFolder, settings.UpdateMode);
            Assert.True(settings.UpdateAutoCheck);

            vm.SaveUpdateSettingsCommand.Execute(null);
            Assert.Equal(@"C:\Update Baru", settings.UpdateSourceFolder);
            Assert.Equal("baru/repo", settings.UpdateGitHubRepository);
            Assert.Equal(UpdateService.ModeGitHub, settings.UpdateMode);
            Assert.False(settings.UpdateAutoCheck);
        }
        finally
        {
            settings.SetMany([
                ("update.source", oldSource),
                ("update.github_repo", oldRepository),
                ("update.mode", oldMode),
                ("update.auto_check", oldAuto)
            ], "pulihkan pengaturan update");
        }
    }
}
