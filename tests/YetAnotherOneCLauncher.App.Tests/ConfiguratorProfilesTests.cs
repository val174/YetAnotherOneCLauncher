using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using YetAnotherOneCLauncher.App.ViewModels;
using YetAnotherOneCLauncher.Core.Profiles;
using YetAnotherOneCLauncher.Platform.Abstractions;

namespace YetAnotherOneCLauncher.App.Tests;

/// <summary>Вкладка «Профили 1С»: сохранение, обновление и применение общих профилей конфигуратора.</summary>
public class ConfiguratorProfilesTests
{
    private static readonly JsonSerializerOptions LegacyJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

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
        var snapshot = Path.Combine(fixture.Directory, "saved-profile.zip");
        var profiles = fixture.ViewModel.ConfiguratorProfiles;
        fixture.Files.SaveAnswer = snapshot;

        await profiles.SaveCurrentCommand.ExecuteAsync(null);

        Assert.Equal(ConfiguratorProfileStore.DefaultArchiveFileName, fixture.Files.SuggestedName);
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
        fixture.Files.OpenAnswer = snapshot;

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
        var snapshot = Path.Combine(fixture.Directory, "saved-profile.zip");
        var profiles = fixture.ViewModel.ConfiguratorProfiles;
        fixture.Files.SaveAnswer = snapshot;
        await profiles.SaveCurrentCommand.ExecuteAsync(null);
        var firstManifest = ConfiguratorProfileStore.Read(snapshot).Manifest!;

        await File.WriteAllTextAsync(Path.Combine(profilesDirectory, "1cv8.pfl"), "second", ct);
        fixture.Dialogs.ConfirmAnswer = true;
        fixture.Files.OpenAnswer = snapshot;

        await profiles.UpdateSavedCommand.ExecuteAsync(null);

        Assert.Contains("обновлён", profiles.StatusText!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("second", await ReadArchiveTextAsync(snapshot, "files/1cv8.pfl"));
        var updated = ConfiguratorProfileStore.Read(snapshot).Manifest!;
        Assert.Equal(firstManifest.Id, updated.Id);
        Assert.Equal(firstManifest.CreatedAt, updated.CreatedAt);
        Assert.True(updated.UpdatedAt >= firstManifest.UpdatedAt);
        var history = Assert.Single(Directory.GetFiles(fixture.Directory, "saved-profile.history-*.zip"));
        Assert.Equal("first", await ReadArchiveTextAsync(history, "files/1cv8.pfl"));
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
        var snapshot = Path.Combine(fixture.Directory, "saved-profile.zip");
        fixture.Files.SaveAnswer = snapshot;
        var profiles = fixture.ViewModel.ConfiguratorProfiles;

        fixture.Dialogs.ConfirmAnswer = false;
        await profiles.SaveCurrentCommand.ExecuteAsync(null);

        Assert.False(ConfiguratorProfileStore.IsSnapshot(snapshot));
        var warning = Assert.Single(fixture.Dialogs.Questions);
        Assert.Contains("Продолжить", warning, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("1cv8", warning, StringComparison.Ordinal);

        fixture.Dialogs.ConfirmAnswer = true;
        fixture.Files.SaveAnswer = snapshot;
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
        var snapshot = Path.Combine(fixture.Directory, "saved-profile.zip");
        var profiles = fixture.ViewModel.ConfiguratorProfiles;
        fixture.Files.SaveAnswer = snapshot;
        await profiles.SaveCurrentCommand.ExecuteAsync(null);

        await File.WriteAllTextAsync(Path.Combine(profilesDirectory, "1cv8.pfl"), "second", ct);
        fixture.CacheUsage.Processes.Add(new PlatformProcess(4242, "1cv8", "\"C:\\1cv8\\bin\\1cv8.exe\" DESIGNER /F\"C:\\Base\""));
        fixture.Dialogs.ConfirmAnswer = true;
        fixture.Files.OpenAnswer = snapshot;

        await profiles.UpdateSavedCommand.ExecuteAsync(null);

        Assert.Contains("обновлён", profiles.StatusText!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("second", await ReadArchiveTextAsync(snapshot, "files/1cv8.pfl"));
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
        var snapshot = Path.Combine(fixture.Directory, "saved-profile.zip");
        var profiles = fixture.ViewModel.ConfiguratorProfiles;
        fixture.Files.SaveAnswer = snapshot;
        await profiles.SaveCurrentCommand.ExecuteAsync(null);
        await File.WriteAllTextAsync(Path.Combine(profilesDirectory, "1cv8.pfl"), "current", ct);

        fixture.CacheUsage.Processes.Add(new PlatformProcess(4242, "1cv8", "\"C:\\1cv8\\bin\\1cv8.exe\" DESIGNER /F\"C:\\Base\""));
        fixture.Dialogs.ConfirmAnswer = true;
        fixture.Files.OpenAnswer = snapshot;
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
        var ct = TestContext.Current.CancellationToken;
        var notProfile = Path.Combine(fixture.Directory, "not-a-profile.zip");
        await File.WriteAllTextAsync(notProfile, "не архив", ct);
        fixture.Files.OpenAnswer = notProfile;
        var profiles = fixture.ViewModel.ConfiguratorProfiles;

        await profiles.ApplySavedCommand.ExecuteAsync(null);

        Assert.False(ConfiguratorProfileStore.IsSnapshot(notProfile));
        Assert.Contains("архив", profiles.StatusText!, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(fixture.Dialogs.Messages, m => m.Contains("архив", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Apply_legacy_directory_snapshot_restores_profile()
    {
        using var fixture = new ViewModelFixture();
        var ct = TestContext.Current.CancellationToken;
        var profilesDirectory = ProfilesDirectory(fixture);
        Directory.CreateDirectory(profilesDirectory);
        await File.WriteAllTextAsync(Path.Combine(profilesDirectory, "1cv8.pfl"), "current", ct);
        var legacy = Path.Combine(fixture.Directory, "legacy-profile");
        await WriteLegacySnapshotAsync(legacy, Encoding.UTF8.GetBytes("restored"));
        fixture.Files.FolderAnswer = legacy;
        fixture.Dialogs.ConfirmAnswer = true;
        var profiles = fixture.ViewModel.ConfiguratorProfiles;

        await profiles.ApplyLegacySavedCommand.ExecuteAsync(null);

        Assert.Contains("применён", profiles.StatusText!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("restored", await File.ReadAllTextAsync(Path.Combine(profilesDirectory, "1cv8.pfl"), ct));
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
        Assert.NotNull(window.FindControl<Button>("ApplyLegacyConfiguratorProfileButton")!.Command);
        window.Close();
    }

    private static string ProfilesDirectory(ViewModelFixture fixture) =>
        Path.Combine(fixture.Directory, "1C", "1cv8");

    private static async Task<string> ReadArchiveTextAsync(string archivePath, string entryPath)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        var entry = archive.GetEntry(entryPath) ?? throw new InvalidOperationException($"В архиве нет записи «{entryPath}».");
        await using var stream = entry.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return await reader.ReadToEndAsync();
    }

    private static async Task WriteLegacySnapshotAsync(string directory, byte[] pfl)
    {
        var filesDirectory = Path.Combine(directory, "files");
        Directory.CreateDirectory(filesDirectory);
        await File.WriteAllBytesAsync(Path.Combine(filesDirectory, "1cv8.pfl"), pfl);
        var manifest = new ConfiguratorProfileManifest
        {
            Format = ConfiguratorProfileStore.FormatName,
            Version = ConfiguratorProfileStore.LegacyVersion,
            Id = Guid.NewGuid().ToString("D"),
            Name = "Старый профиль",
            CreatedAt = DateTimeOffset.Now,
            UpdatedAt = DateTimeOffset.Now,
            Files =
            [
                new ConfiguratorProfileFile
                {
                    Name = "1cv8.pfl",
                    StoredPath = "files/1cv8.pfl",
                    Sha256 = Convert.ToHexStringLower(SHA256.HashData(pfl)),
                    Size = pfl.Length,
                },
            ],
        };
        await File.WriteAllBytesAsync(
            Path.Combine(directory, ConfiguratorProfileStore.ManifestFileName),
            JsonSerializer.SerializeToUtf8Bytes(manifest, LegacyJsonOptions));
    }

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
