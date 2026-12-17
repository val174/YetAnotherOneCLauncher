using System.Text;
using YetAnotherOneCLauncher.Core.Backup;
using YetAnotherOneCLauncher.Core.Settings;

namespace YetAnotherOneCLauncher.App.Tests;

public class BackupTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 11, 0, 0, TimeSpan.FromHours(3));

    [Fact]
    public async Task Create_backup_saves_to_backup_folder_and_lists_it()
    {
        using var fixture = new ViewModelFixture();
        var backups = fixture.ViewModel.Backups;
        backups.IncludePersonalList = true;

        await backups.CreateBackupCommand.ExecuteAsync(null);

        var directory = backups.DirectoryPath!;
        var file = Assert.Single(Directory.GetFiles(directory, "yaocl-backup-*.zip"));
        var result = SettingsBackup.Read(await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken));
        Assert.True(result.Ok);
        Assert.NotNull(result.Payload!.PersonalList);
        Assert.Equal("вручную", result.Payload.Manifest.Note);
        Assert.NotEmpty(backups.Items);
        Assert.Contains(backups.Items, item => item.Path == file);
    }

    [Fact]
    public async Task Create_backup_can_exclude_personal_list()
    {
        using var fixture = new ViewModelFixture();
        var backups = fixture.ViewModel.Backups;
        backups.IncludePersonalList = false;

        await backups.CreateBackupCommand.ExecuteAsync(null);

        var file = Assert.Single(Directory.GetFiles(backups.DirectoryPath!, "yaocl-backup-*.zip"));
        var result = SettingsBackup.Read(await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken));
        Assert.True(result.Ok);
        Assert.Null(result.Payload!.PersonalList);
        Assert.False(result.Payload.Manifest.Includes.PersonalList);
    }

    [Fact]
    public async Task Restore_list_item_replaces_settings_list_and_keeps_auto_backup()
    {
        using var fixture = new ViewModelFixture();
        var backups = fixture.ViewModel.Backups;
        var settingsJson = SettingsStore.Serialize(new LauncherSettings
        {
            Ui = new UiSettings { Theme = ThemeMode.Light, ToolbarPlacement = ToolbarPlacement.Top },
        });
        var listBytes = Encoding.UTF8.GetBytes("[Новая]\r\nConnect=File=\"C:\\New\";\r\n");
        var archive = SettingsBackup.Create(settingsJson, listBytes, null, "0.5.0", Now, "до импорта пресета");
        Directory.CreateDirectory(backups.DirectoryPath!);
        var sourcePath = Path.Combine(backups.DirectoryPath!, "yaocl-backup-test.zip");
        await File.WriteAllBytesAsync(sourcePath, archive, TestContext.Current.CancellationToken);
        backups.Refresh();
        var item = Assert.Single(backups.Items);
        fixture.Dialogs.ConfirmAnswer = true;

        await backups.RestoreItemCommand.ExecuteAsync(item);

        var directory = Path.GetDirectoryName(fixture.ListPath)!;
        Assert.Equal(settingsJson, await File.ReadAllBytesAsync(
            Path.Combine(directory, "settings.json"), TestContext.Current.CancellationToken));
        Assert.Equal(listBytes, await File.ReadAllBytesAsync(
            fixture.ListPath, TestContext.Current.CancellationToken));
        var auto = Assert.Single(Directory.GetFiles(backups.DirectoryPath!, "auto-before-restore-*.zip"));
        var autoResult = SettingsBackup.Read(await File.ReadAllBytesAsync(auto, TestContext.Current.CancellationToken));
        Assert.Equal("перед восстановлением", autoResult.Payload!.Manifest.Note);
        Assert.Contains(fixture.Dialogs.Messages, m => m.Contains("Закройте и откройте", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Restore_can_skip_automatic_backup_before_restore()
    {
        using var fixture = new ViewModelFixture();
        var backups = fixture.ViewModel.Backups;
        backups.BeforeRestore = false;
        var archive = SettingsBackup.Create(
            SettingsStore.Serialize(new LauncherSettings()), null, null, "0.5.0", Now);
        Directory.CreateDirectory(backups.DirectoryPath!);
        var path = Path.Combine(backups.DirectoryPath!, "yaocl-backup-skip-auto.zip");
        await File.WriteAllBytesAsync(path, archive, TestContext.Current.CancellationToken);
        backups.Refresh();
        fixture.Dialogs.ConfirmAnswer = true;

        await backups.RestoreItemCommand.ExecuteAsync(backups.Items.Single());

        Assert.False(fixture.Settings.Settings.Backups.BeforeRestore);
        Assert.Empty(Directory.GetFiles(backups.DirectoryPath!, "auto-before-restore-*.zip"));
    }

    [Fact]
    public async Task Corrupted_backup_file_is_not_applied()
    {
        using var fixture = new ViewModelFixture();
        var backups = fixture.ViewModel.Backups;
        var before = await File.ReadAllBytesAsync(fixture.ListPath, TestContext.Current.CancellationToken);
        var path = Path.Combine(Path.GetTempPath(), "yaocl-backup-" + Guid.NewGuid().ToString("N") + ".zip");
        await File.WriteAllTextAsync(path, "not a backup", TestContext.Current.CancellationToken);
        fixture.Files.OpenAnswer = path;
        fixture.Dialogs.ConfirmAnswer = true;

        try
        {
            await backups.RestoreFileCommand.ExecuteAsync(null);

            Assert.Equal(before, await File.ReadAllBytesAsync(fixture.ListPath, TestContext.Current.CancellationToken));
            Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(fixture.ListPath)!, "settings.json")));
            Assert.Contains(fixture.Dialogs.Messages, m => m.Contains("не похож", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Weekly_backup_is_created_once_per_week_when_enabled()
    {
        using var fixture = new ViewModelFixture();
        var backups = fixture.ViewModel.Backups;
        backups.Weekly = true;

        await backups.EnsureWeeklyAsync();
        await backups.EnsureWeeklyAsync();

        var file = Assert.Single(Directory.GetFiles(backups.DirectoryPath!, "weekly-*.zip"));
        var result = SettingsBackup.Read(await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken));
        Assert.Equal("еженедельно", result.Payload!.Manifest.Note);
        Assert.True(result.Payload.Manifest.Includes.PersonalList);
    }

    [Fact]
    public async Task Open_folder_opens_backup_directory()
    {
        using var fixture = new ViewModelFixture();
        var backups = fixture.ViewModel.Backups;

        await backups.OpenFolderCommand.ExecuteAsync(null);

        Assert.Contains(backups.DirectoryPath!, fixture.Processes.OpenedFolders);
    }
}
