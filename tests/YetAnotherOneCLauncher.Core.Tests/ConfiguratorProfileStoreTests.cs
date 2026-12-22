using System.Text;
using YetAnotherOneCLauncher.Core.Profiles;
using YetAnotherOneCLauncher.Core.Text;

namespace YetAnotherOneCLauncher.Core.Tests;

/// <summary>Снимок общих профилей конфигуратора 1С и шаблонов текста.</summary>
public class ConfiguratorProfileStoreTests
{
    private static readonly DateTimeOffset FirstTime = new(2026, 12, 18, 9, 0, 0, TimeSpan.FromHours(3));

    private static readonly DateTimeOffset SecondTime = FirstTime.AddHours(1);

    [Fact]
    public async Task Save_copies_common_profiles_and_writes_manifest()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("source");
        Directory.CreateDirectory(source);
        var pfl = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("{\r\n{\"\",{}}\r\n}")).ToArray();
        var cmn = Encoding.UTF8.GetBytes("[common]\r\nValue=1\r\n");
        await File.WriteAllBytesAsync(source + Path.DirectorySeparatorChar + "1cv8.pfl", pfl);
        await File.WriteAllBytesAsync(source + Path.DirectorySeparatorChar + "1CV8CMN.PFL", cmn);
        await File.WriteAllTextAsync(source + Path.DirectorySeparatorChar + "other.pfl", "не профиль");
        var snapshot = temp.Combine("snapshots", "Рабочий");

        var result = await ConfiguratorProfileStore.SaveAsync(source, snapshot, "Рабочий", appVersion: "1.2.3", now: FirstTime);

        Assert.True(result.Success, result.Error);
        Assert.False(result.Overwritten);
        Assert.Null(result.PreviousVersionPath);
        Assert.Empty(result.Warnings);
        Assert.Equal("Рабочий", result.Manifest!.Name);
        Assert.Equal("1.2.3", result.Manifest.AppVersion);
        Assert.Equal(FirstTime, result.Manifest.CreatedAt);
        Assert.Equal(FirstTime, result.Manifest.UpdatedAt);
        Assert.True(ConfiguratorProfileStore.IsSnapshot(snapshot));
        Assert.Equal(2, result.Manifest.Files.Count);
        Assert.DoesNotContain(result.Manifest.Files, f => f.Name.Contains("other", StringComparison.OrdinalIgnoreCase));

        var read = ConfiguratorProfileStore.Read(snapshot);
        Assert.True(read.Ok, read.Error);
        var savedPfl = read.Manifest!.Files.Single(f => f.Name.Equals("1cv8.pfl", StringComparison.OrdinalIgnoreCase));
        var savedCmn = read.Manifest.Files.Single(f => f.Name.Equals("1cv8cmn.pfl", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(pfl, await File.ReadAllBytesAsync(Path.Combine(snapshot, savedPfl.StoredPath)));
        Assert.Equal(cmn, await File.ReadAllBytesAsync(Path.Combine(snapshot, savedCmn.StoredPath)));
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(pfl)), savedPfl.Sha256);
        Assert.False(File.Exists(Path.Combine(snapshot, "files", "other.pfl")));
    }

    [Fact]
    public async Task Save_includes_attached_text_templates_but_not_recent_files()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("source");
        var templates = temp.Combine("My Templates");
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(templates);
        var firstTemplate = Path.Combine(templates, "Первый шаблон.st");
        var secondTemplate = Path.Combine(templates, "second.st");
        await File.WriteAllTextAsync(firstTemplate, "шаблон один");
        await File.WriteAllTextAsync(secondTemplate, "шаблон два");
        var firstUrl = new Uri(firstTemplate).AbsoluteUri;
        var secondUrl = new Uri(secondTemplate).AbsoluteUri;
        await File.WriteAllTextAsync(Path.Combine(source, "1cv8.pfl"), "{\r\n{\"\"},\r\n{\r\n{ \"\" }\r\n}\r\n}");
        await File.WriteAllTextAsync(Path.Combine(source, "1cv8cmn.pfl"), CmnWithTemplates(firstUrl, secondUrl));
        var snapshot = temp.Combine("snapshot");

        var result = await ConfiguratorProfileStore.SaveAsync(source, snapshot, now: FirstTime);

        Assert.True(result.Success, result.Error);
        Assert.Empty(result.Warnings);
        var manifest = ConfiguratorProfileStore.Read(snapshot).Manifest!;
        Assert.Equal(2, manifest.Templates.Count);
        var savedFirst = manifest.Templates.Single(t => t.SourceUrl == firstUrl);
        Assert.Equal(Path.GetFullPath(firstTemplate), savedFirst.OriginalPath);
        Assert.Equal("шаблон один", await File.ReadAllTextAsync(Path.Combine(snapshot, savedFirst.StoredPath)));
        Assert.DoesNotContain(manifest.Templates, t => t.OriginalPath.EndsWith(".epf", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(manifest.Templates, t => t.SourceUrl.Contains("recent.epf", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Save_reports_missing_template_as_warning_and_keeps_other_templates()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("source");
        Directory.CreateDirectory(source);
        var existing = temp.Combine("exists.st");
        await File.WriteAllTextAsync(existing, "шаблон");
        var existingUrl = new Uri(existing).AbsoluteUri;
        var missingUrl = new Uri(Path.Combine(temp.Path, "missing.st")).AbsoluteUri;
        await File.WriteAllTextAsync(Path.Combine(source, "1cv8.pfl"), "{\r\n{\"\"},\r\n{\r\n{ \"\" }\r\n}\r\n}");
        await File.WriteAllTextAsync(Path.Combine(source, "1cv8cmn.pfl"), CmnWithTemplates(existingUrl, missingUrl));
        var snapshot = temp.Combine("snapshot");

        var result = await ConfiguratorProfileStore.SaveAsync(source, snapshot);

        Assert.True(result.Success, result.Error);
        var warning = Assert.Single(result.Warnings);
        Assert.Contains("не найден", warning, StringComparison.OrdinalIgnoreCase);
        Assert.Single(ConfiguratorProfileStore.Read(snapshot).Manifest!.Templates);
    }

    [Fact]
    public async Task Save_refuses_existing_snapshot_without_overwrite_and_rejects_non_empty_directory()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("source");
        Directory.CreateDirectory(source);
        await File.WriteAllTextAsync(Path.Combine(source, "1cv8.pfl"), "first");
        var snapshot = temp.Combine("snapshot");
        var first = await ConfiguratorProfileStore.SaveAsync(source, snapshot, now: FirstTime);
        Assert.True(first.Success, first.Error);

        await File.WriteAllTextAsync(Path.Combine(source, "1cv8.pfl"), "second");
        var refused = await ConfiguratorProfileStore.SaveAsync(source, snapshot, now: SecondTime);
        Assert.False(refused.Success);
        Assert.Contains("уже есть", refused.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("first", TextFileCodec.Decode(await File.ReadAllBytesAsync(Path.Combine(snapshot, "files", "1cv8.pfl"))).Text);

        var plainDirectory = temp.Combine("plain");
        Directory.CreateDirectory(plainDirectory);
        var keep = Path.Combine(plainDirectory, "keep.txt");
        await File.WriteAllTextAsync(keep, "чужой файл");
        var rejected = await ConfiguratorProfileStore.SaveAsync(source, plainDirectory);
        Assert.False(rejected.Success);
        Assert.Contains("не пуст", rejected.Error, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(keep));
        Assert.False(ConfiguratorProfileStore.IsSnapshot(plainDirectory));
    }

    [Fact]
    public async Task Overwrite_updates_existing_snapshot_and_keeps_previous_version()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("source");
        Directory.CreateDirectory(source);
        await File.WriteAllTextAsync(Path.Combine(source, "1cv8.pfl"), "version-one");
        await File.WriteAllTextAsync(Path.Combine(source, "1cv8cmn.pfl"), "common-one");
        var snapshot = temp.Combine("snapshot");
        var first = await ConfiguratorProfileStore.SaveAsync(source, snapshot, "Мой профиль", now: FirstTime);
        Assert.True(first.Success, first.Error);
        var firstManifest = first.Manifest!;

        await File.WriteAllTextAsync(Path.Combine(source, "1cv8.pfl"), "version-two");
        await File.WriteAllTextAsync(Path.Combine(source, "1cv8cmn.pfl"), "common-two");
        var updated = await ConfiguratorProfileStore.SaveAsync(source, snapshot, overwriteExisting: true, now: SecondTime);

        Assert.True(updated.Success, updated.Error);
        Assert.True(updated.Overwritten);
        Assert.NotNull(updated.PreviousVersionPath);
        Assert.True(Directory.Exists(updated.PreviousVersionPath));
        var manifest = updated.Manifest!;
        Assert.Equal(firstManifest.Id, manifest.Id);
        Assert.Equal("Мой профиль", manifest.Name);
        Assert.Equal(FirstTime, manifest.CreatedAt);
        Assert.Equal(SecondTime, manifest.UpdatedAt);
        Assert.Equal("version-two", await File.ReadAllTextAsync(Path.Combine(snapshot, "files", "1cv8.pfl")));
        Assert.Equal("common-two", await File.ReadAllTextAsync(Path.Combine(snapshot, "files", "1cv8cmn.pfl")));
        Assert.Equal("version-one", await File.ReadAllTextAsync(Path.Combine(updated.PreviousVersionPath!, "files", "1cv8.pfl")));
        var previousRead = ConfiguratorProfileStore.Read(updated.PreviousVersionPath!);
        Assert.True(previousRead.Ok, previousRead.Error);
        Assert.Equal("version-one", await File.ReadAllTextAsync(Path.Combine(updated.PreviousVersionPath!, previousRead.Manifest!.Files.Single(f => f.Name == "1cv8.pfl").StoredPath)));
    }

    [Fact]
    public async Task Apply_replaces_common_profiles_backs_up_current_and_installs_templates()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("source");
        var target = temp.Combine("target");
        var backup = temp.Combine("backups", "apply");
        var templates = temp.Combine("templates-source");
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(target);
        Directory.CreateDirectory(templates);
        var templateFile = Path.Combine(templates, "Мой шаблон.st");
        await File.WriteAllTextAsync(templateFile, "содержимое шаблона");
        var oldUrl = new Uri(templateFile).AbsoluteUri;
        var sourcePfl = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("new-pfl")).ToArray();
        var sourceCmn = Encoding.UTF8.GetBytes(CmnWithTemplates(oldUrl, oldUrl));
        await File.WriteAllBytesAsync(Path.Combine(source, "1cv8.pfl"), sourcePfl);
        await File.WriteAllBytesAsync(Path.Combine(source, "1cv8cmn.pfl"), sourceCmn);
        var snapshot = temp.Combine("snapshot");
        var saved = await ConfiguratorProfileStore.SaveAsync(source, snapshot, "Профиль", now: FirstTime);
        Assert.True(saved.Success, saved.Error);
        Assert.Single(saved.Manifest!.Templates);

        await File.WriteAllTextAsync(Path.Combine(source, "1cv8.pfl"), "not-a-snapshot");
        File.Delete(templateFile);
        var oldPfl = Encoding.UTF8.GetBytes("old-pfl");
        var oldCmn = Encoding.UTF8.GetBytes("old-common");
        await File.WriteAllBytesAsync(Path.Combine(target, "1cv8.pfl"), oldPfl);
        await File.WriteAllBytesAsync(Path.Combine(target, "1cv8cmn.pfl"), oldCmn);
        var unrelated = Path.Combine(target, "keep.txt");
        await File.WriteAllTextAsync(unrelated, "не трогать");

        var applied = await ConfiguratorProfileStore.ApplyAsync(snapshot, target, backup);

        Assert.True(applied.Success, applied.Error);
        Assert.NotNull(applied.BackupPath);
        Assert.Equal(sourcePfl, await File.ReadAllBytesAsync(Path.Combine(target, "1cv8.pfl")));
        Assert.Equal(oldPfl, await File.ReadAllBytesAsync(Path.Combine(applied.BackupPath!, "1cv8.pfl")));
        Assert.Equal(oldCmn, await File.ReadAllBytesAsync(Path.Combine(applied.BackupPath!, "1cv8cmn.pfl")));
        Assert.Equal("не трогать", await File.ReadAllTextAsync(unrelated));

        var installedTemplate = Assert.Single(applied.AppliedTemplates);
        Assert.Equal("содержимое шаблона", await File.ReadAllTextAsync(installedTemplate));
        Assert.StartsWith(Path.Combine(target, ConfiguratorProfileStore.TemplatesInstallFolderName, saved.Manifest.Id), installedTemplate, StringComparison.Ordinal);
        var targetCmnText = TextFileCodec.Decode(await File.ReadAllBytesAsync(Path.Combine(target, "1cv8cmn.pfl"))).Text;
        Assert.DoesNotContain(oldUrl, targetCmnText, StringComparison.Ordinal);
        Assert.Contains(installedTemplate.Replace('\\', '/'), targetCmnText, StringComparison.Ordinal);
        Assert.Contains("recent.epf", targetCmnText, StringComparison.Ordinal);

        var second = await ConfiguratorProfileStore.ApplyAsync(snapshot, target, backup);
        Assert.True(second.Success, second.Error);
        Assert.NotNull(second.BackupPath);
        Assert.NotEqual(applied.BackupPath, second.BackupPath);
        Assert.Equal(sourcePfl, await File.ReadAllBytesAsync(Path.Combine(second.BackupPath!, "1cv8.pfl")));
    }

    [Fact]
    public async Task Apply_without_templates_keeps_profile_bytes_and_does_not_need_backup_for_new_environment()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("source");
        var target = temp.Combine("target");
        Directory.CreateDirectory(source);
        var pfl = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("{\r\n{\"\"},\r\n{\r\n{ \"\" }\r\n}\r\n}")).ToArray();
        await File.WriteAllBytesAsync(Path.Combine(source, "1cv8.pfl"), pfl);
        var snapshot = temp.Combine("snapshot");
        Assert.True((await ConfiguratorProfileStore.SaveAsync(source, snapshot)).Success);

        var applied = await ConfiguratorProfileStore.ApplyAsync(snapshot, target, temp.Combine("backup"));

        Assert.True(applied.Success, applied.Error);
        Assert.Null(applied.BackupPath);
        Assert.Empty(applied.AppliedTemplates);
        Assert.Equal(pfl, await File.ReadAllBytesAsync(Path.Combine(target, "1cv8.pfl")));
        Assert.False(File.Exists(Path.Combine(target, "1cv8cmn.pfl")));
    }

    [Fact]
    public async Task Apply_rejects_corrupted_snapshot_without_changing_current_profiles()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("source");
        var target = temp.Combine("target");
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(target);
        await File.WriteAllTextAsync(Path.Combine(source, "1cv8.pfl"), "snapshot");
        var snapshot = temp.Combine("snapshot");
        Assert.True((await ConfiguratorProfileStore.SaveAsync(source, snapshot)).Success);
        await File.WriteAllTextAsync(Path.Combine(snapshot, "files", "1cv8.pfl"), "tampered");
        var current = Path.Combine(target, "1cv8.pfl");
        await File.WriteAllTextAsync(current, "current");

        var result = await ConfiguratorProfileStore.ApplyAsync(snapshot, target, temp.Combine("backup"));

        Assert.False(result.Success);
        Assert.Contains("повреждён", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("current", await File.ReadAllTextAsync(current));
        Assert.False(Directory.Exists(temp.Combine("backup")));
    }

    [Fact]
    public async Task Read_rejects_path_traversal_in_manifest()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("source");
        Directory.CreateDirectory(source);
        await File.WriteAllTextAsync(Path.Combine(source, "1cv8.pfl"), "profile");
        var snapshot = temp.Combine("snapshot");
        Assert.True((await ConfiguratorProfileStore.SaveAsync(source, snapshot)).Success);
        var manifestPath = Path.Combine(snapshot, "manifest.json");
        var manifest = await File.ReadAllTextAsync(manifestPath);
        await File.WriteAllTextAsync(manifestPath, manifest.Replace("files/1cv8.pfl", "../outside.pfl", StringComparison.Ordinal));

        var read = ConfiguratorProfileStore.Read(snapshot);

        Assert.False(read.Ok);
        Assert.Contains("недопустимый", read.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Read_reports_missing_snapshot()
    {
        using var temp = new TempDirectory();
        var read = ConfiguratorProfileStore.Read(temp.Path);
        Assert.False(read.Ok);
        Assert.Contains("manifest.json", read.Error, StringComparison.Ordinal);
    }

    private static string CmnWithTemplates(string firstUrl, string secondUrl)
    {
        var text = """
            {
            {""},
            {
            {"TxtEdt",
            {"AutoSearchTemplateFiles",
            {"B",1},"AutoPlacementFilesRU1",
            {"S","{2,
            {""__URL1__"",0},
            {""__URL2__"",0}
            }"},"TemplateViewVisible",
            {"B",0},"SortNamesInProcList",
            {"B",1},""},
            {
            {""}
            }
            },
            {"App",
            {"MRUFileList",
            {"S","{1,{""file:///recent.epf"",0}}"}},""},
            {
            {""}
            }
            },
            {""}
            }
            }
            """;
        return text.Replace("__URL1__", firstUrl, StringComparison.Ordinal).Replace("__URL2__", secondUrl, StringComparison.Ordinal);
    }
}
