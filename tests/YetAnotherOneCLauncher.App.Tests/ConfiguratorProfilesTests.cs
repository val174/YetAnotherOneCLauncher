using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using YetAnotherOneCLauncher.App.ViewModels;
using YetAnotherOneCLauncher.Core.Profiles;
using YetAnotherOneCLauncher.Platform.Abstractions;

namespace YetAnotherOneCLauncher.App.Tests;

/// <summary>Вкладка «Профили 1С»: сохранение, обновление и применение общих профилей конфигуратора.</summary>
public class ConfiguratorProfilesTests
{
    [Fact]
    public async Task Save_current_then_apply_snapshot_restores_profiles_and_templates()
    {
        using var fixture = new ViewModelFixture();
        var ct = TestContext.Current.CancellationToken;
        var profilesDirectory = ProfilesDirectory(fixture);
        Directory.CreateDirectory(profilesDirectory);
        var templateFile = Path.Combine(fixture.Directory, "Мой шаблон.st");
        await File.WriteAllTextAsync(templateFile, "шаблон", ct);
        await File.WriteAllTextAsync(Path.Combine(profilesDirectory, "1cv8.pfl"), "current-pfl", ct);
        await File.WriteAllTextAsync(
            Path.Combine(profilesDirectory, "1cv8cmn.pfl"),
            CmnWithTemplate(new Uri(templateFile).AbsoluteUri), ct);
        var snapshot = Path.Combine(fixture.Directory, "saved-profile");
        var profiles = fixture.ViewModel.ConfiguratorProfiles;
        fixture.Files.FolderAnswer = snapshot;

        await profiles.SaveCurrentCommand.ExecuteAsync(null);

        Assert.True(profiles.HasStatus);
        Assert.Contains("сохранён", profiles.StatusText!, StringComparison.OrdinalIgnoreCase);
        Assert.True(ConfiguratorProfileStore.IsSnapshot(snapshot));
        var manifest = ConfiguratorProfileStore.Read(snapshot).Manifest!;
        Assert.Equal("saved-profile", manifest.Name);
        Assert.Single(manifest.Templates);

        await File.WriteAllTextAsync(Path.Combine(profilesDirectory, "1cv8.pfl"), "replace-me", ct);
        await File.WriteAllTextAsync(Path.Combine(profilesDirectory, "1cv8cmn.pfl"), "replace-cmn", ct);
        File.Delete(templateFile);
        fixture.Dialogs.ConfirmAnswer = true;
        fixture.Files.FolderAnswer = snapshot;

        await profiles.ApplySavedCommand.ExecuteAsync(null);

        Assert.Contains("применён", profiles.StatusText!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("current-pfl", await File.ReadAllTextAsync(Path.Combine(profilesDirectory, "1cv8.pfl"), ct));
        var restoredCmn = await File.ReadAllTextAsync(Path.Combine(profilesDirectory, "1cv8cmn.pfl"), ct);
        Assert.DoesNotContain(new Uri(templateFile).AbsoluteUri, restoredCmn, StringComparison.Ordinal);
        Assert.Contains(ConfiguratorProfileStore.TemplatesInstallFolderName, restoredCmn, StringComparison.Ordinal);
        var backups = Directory.GetDirectories(profiles.BackupsDirectory);
        var backup = Assert.Single(backups);
        Assert.Equal("replace-me", await File.ReadAllTextAsync(Path.Combine(backup, "1cv8.pfl"), ct));
        Assert.True(File.Exists(Path.Combine(backup, "1cv8cmn.pfl")));
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(profilesDirectory, ConfiguratorProfileStore.TemplatesInstallFolderName), "*.st", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Update_saved_snapshot_overwrites_it_with_current_settings_and_keeps_history()
    {
        using var fixture = new ViewModelFixture();
        var ct = TestContext.Current.CancellationToken;
        var profilesDirectory = ProfilesDirectory(fixture);
        Directory.CreateDirectory(profilesDirectory);
        await File.WriteAllTextAsync(Path.Combine(profilesDirectory, "1cv8.pfl"), "first", ct);
        var snapshot = Path.Combine(fixture.Directory, "saved-profile");
        var profiles = fixture.ViewModel.ConfiguratorProfiles;
        fixture.Files.FolderAnswer = snapshot;
        await profiles.SaveCurrentCommand.ExecuteAsync(null);
        var firstManifest = ConfiguratorProfileStore.Read(snapshot).Manifest!;

        await File.WriteAllTextAsync(Path.Combine(profilesDirectory, "1cv8.pfl"), "second", ct);
        fixture.Dialogs.ConfirmAnswer = true;
        fixture.Files.FolderAnswer = snapshot;

        await profiles.UpdateSavedCommand.ExecuteAsync(null);

        Assert.Contains("обновлён", profiles.StatusText!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("second", await File.ReadAllTextAsync(Path.Combine(snapshot, "files", "1cv8.pfl"), ct));
        var updated = ConfiguratorProfileStore.Read(snapshot).Manifest!;
        Assert.Equal(firstManifest.Id, updated.Id);
        Assert.Equal(firstManifest.CreatedAt, updated.CreatedAt);
        Assert.True(updated.UpdatedAt >= firstManifest.UpdatedAt);
        var history = Assert.Single(Directory.GetDirectories(Path.Combine(snapshot, ConfiguratorProfileStore.HistoryFolderName)));
        Assert.Equal("first", await File.ReadAllTextAsync(Path.Combine(history, "files", "1cv8.pfl"), ct));
    }

    [Fact]
    public async Task Running_1C_warns_on_save_and_allows_cancel_or_continue()
    {
        using var fixture = new ViewModelFixture();
        var ct = TestContext.Current.CancellationToken;
        var profilesDirectory = ProfilesDirectory(fixture);
        Directory.CreateDirectory(profilesDirectory);
        await File.WriteAllTextAsync(Path.Combine(profilesDirectory, "1cv8.pfl"), "current", ct);
        fixture.CacheUsage.Processes.Add(new PlatformProcess(4242, "1cv8", "\"C:\\1cv8\\bin\\1cv8.exe\" DESIGNER /F\"C:\\Base\""));
        var snapshot = Path.Combine(fixture.Directory, "saved-profile");
        fixture.Files.FolderAnswer = snapshot;
        var profiles = fixture.ViewModel.ConfiguratorProfiles;

        fixture.Dialogs.ConfirmAnswer = false;
        await profiles.SaveCurrentCommand.ExecuteAsync(null);

        Assert.False(ConfiguratorProfileStore.IsSnapshot(snapshot));
        var warning = Assert.Single(fixture.Dialogs.Questions);
        Assert.Contains("Продолжить", warning, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("1cv8", warning, StringComparison.Ordinal);

        fixture.Dialogs.ConfirmAnswer = true;
        fixture.Files.FolderAnswer = snapshot;
        await profiles.SaveCurrentCommand.ExecuteAsync(null);

        Assert.True(ConfiguratorProfileStore.IsSnapshot(snapshot));
        Assert.Contains("сохранён", profiles.StatusText!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(2, fixture.Dialogs.Questions.Count);
    }

    [Fact]
    public async Task Running_1C_warns_on_update_snapshot_but_allows_continue()
    {
        using var fixture = new ViewModelFixture();
        var ct = TestContext.Current.CancellationToken;
        var profilesDirectory = ProfilesDirectory(fixture);
        Directory.CreateDirectory(profilesDirectory);
        await File.WriteAllTextAsync(Path.Combine(profilesDirectory, "1cv8.pfl"), "first", ct);
        var snapshot = Path.Combine(fixture.Directory, "saved-profile");
        var profiles = fixture.ViewModel.ConfiguratorProfiles;
        fixture.Files.FolderAnswer = snapshot;
        await profiles.SaveCurrentCommand.ExecuteAsync(null);

        await File.WriteAllTextAsync(Path.Combine(profilesDirectory, "1cv8.pfl"), "second", ct);
        fixture.CacheUsage.Processes.Add(new PlatformProcess(4242, "1cv8", "\"C:\\1cv8\\bin\\1cv8.exe\" DESIGNER /F\"C:\\Base\""));
        fixture.Dialogs.ConfirmAnswer = true;
        fixture.Files.FolderAnswer = snapshot;

        await profiles.UpdateSavedCommand.ExecuteAsync(null);

        Assert.Contains("обновлён", profiles.StatusText!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("second", await File.ReadAllTextAsync(Path.Combine(snapshot, "files", "1cv8.pfl"), ct));
        Assert.Contains(fixture.Dialogs.Questions, q => q.Contains("Продолжить", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Running_1C_blocks_apply_even_after_confirmation()
    {
        using var fixture = new ViewModelFixture();
        var ct = TestContext.Current.CancellationToken;
        var profilesDirectory = ProfilesDirectory(fixture);
        Directory.CreateDirectory(profilesDirectory);
        await File.WriteAllTextAsync(Path.Combine(profilesDirectory, "1cv8.pfl"), "saved", ct);
        var snapshot = Path.Combine(fixture.Directory, "saved-profile");
        var profiles = fixture.ViewModel.ConfiguratorProfiles;
        fixture.Files.FolderAnswer = snapshot;
        await profiles.SaveCurrentCommand.ExecuteAsync(null);
        await File.WriteAllTextAsync(Path.Combine(profilesDirectory, "1cv8.pfl"), "current", ct);

        fixture.CacheUsage.Processes.Add(new PlatformProcess(4242, "1cv8", "\"C:\\1cv8\\bin\\1cv8.exe\" DESIGNER /F\"C:\\Base\""));
        fixture.Dialogs.ConfirmAnswer = true;
        fixture.Files.FolderAnswer = snapshot;
        await profiles.ApplySavedCommand.ExecuteAsync(null);

        Assert.Equal("current", await File.ReadAllTextAsync(Path.Combine(profilesDirectory, "1cv8.pfl"), ct));
        Assert.Contains("Закройте", profiles.StatusText!, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(fixture.Dialogs.Messages, m => m.Contains("1cv8", StringComparison.Ordinal));
        Assert.DoesNotContain(fixture.Dialogs.Questions, q => q.Contains("Заменить", StringComparison.Ordinal));
        Assert.False(Directory.Exists(profiles.BackupsDirectory));
    }

    [Fact]
    public async Task Apply_requires_existing_snapshot_and_shows_clear_error()
    {
        using var fixture = new ViewModelFixture();
        var emptyDirectory = Path.Combine(fixture.Directory, "not-a-profile");
        Directory.CreateDirectory(emptyDirectory);
        fixture.Files.FolderAnswer = emptyDirectory;
        var profiles = fixture.ViewModel.ConfiguratorProfiles;

        await profiles.ApplySavedCommand.ExecuteAsync(null);

        Assert.False(ConfiguratorProfileStore.IsSnapshot(emptyDirectory));
        Assert.Contains("manifest.json", profiles.StatusText!, StringComparison.Ordinal);
        Assert.Contains(fixture.Dialogs.Messages, m => m.Contains("manifest.json", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public void Settings_window_has_configurator_profiles_tab_with_commands()
    {
        using var fixture = new ViewModelFixture();
        var form = new SettingsViewModel(
            new SettingsValues(),
            backups: fixture.ViewModel.Backups,
            configuratorProfiles: fixture.ViewModel.ConfiguratorProfiles);
        var window = new SettingsWindow(form);
        window.Show();
        var tabs = window.FindControl<TabControl>("Tabs")!;
        tabs.SelectedItem = window.FindControl<TabItem>("ConfiguratorProfilesTab");
        MainWindowTests.Render();

        Assert.Same(fixture.ViewModel.ConfiguratorProfiles, form.ConfiguratorProfiles);
        Assert.NotNull(window.FindControl<Button>("SaveConfiguratorProfileButton")!.Command);
        Assert.NotNull(window.FindControl<Button>("UpdateConfiguratorProfileButton")!.Command);
        Assert.NotNull(window.FindControl<Button>("ApplyConfiguratorProfileButton")!.Command);
        window.Close();
    }

    private static string ProfilesDirectory(ViewModelFixture fixture) =>
        Path.Combine(fixture.Directory, "1C", "1cv8");

    private static string CmnWithTemplate(string url) => """
        {
        {""},
        {
        {"TxtEdt",
        {"AutoSearchTemplateFiles",
        {"B",1},"AutoPlacementFilesRU1",
        {"S","{1,
        {""__URL__"",0}
        }"},""},
        {
        {""}
        }
        },
        {""}
        }
        }
        """.Replace("__URL__", url, StringComparison.Ordinal);
}
