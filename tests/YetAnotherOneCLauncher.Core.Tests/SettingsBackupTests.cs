using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using YetAnotherOneCLauncher.Core.Backup;

namespace YetAnotherOneCLauncher.Core.Tests;

public class SettingsBackupTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 11, 0, 0, TimeSpan.FromHours(3));

    private static readonly byte[] Settings = Encoding.UTF8.GetBytes("""{ "formatVersion": 1 }""");

    private static readonly byte[] List = Encoding.UTF8.GetBytes("[База]\r\nConnect=File=\"C:\\Base\";\r\n");

    [Fact]
    public void Roundtrip_keeps_settings_list_and_icons()
    {
        var icons = new Dictionary<string, byte[]> { ["pusk.png"] = [1, 2, 3, 4] };

        var archive = SettingsBackup.Create(Settings, List, icons, "0.5.0", Now);
        var result = SettingsBackup.Read(archive);

        Assert.True(result.Ok);
        var payload = result.Payload!;
        Assert.Equal(Settings, payload.SettingsJson);
        Assert.Equal(List, payload.PersonalList);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, payload.AdminToolIcons["pusk.png"]);
        Assert.Equal("0.5.0", payload.Manifest.AppVersion);
        Assert.Equal(Now, payload.Manifest.CreatedAt);
        Assert.True(payload.Manifest.Includes.Settings);
        Assert.True(payload.Manifest.Includes.PersonalList);
        Assert.Equal(1, payload.Manifest.Includes.AdminToolIcons);
        Assert.All(payload.Manifest.Files, f => Assert.Equal(64, f.Sha256.Length));
    }

    [Fact]
    public void Backup_without_list_and_icons_is_valid()
    {
        var result = SettingsBackup.Read(SettingsBackup.Create(Settings, createdAt: Now));

        Assert.True(result.Ok);
        var payload = result.Payload!;
        Assert.Null(payload.PersonalList);
        Assert.Empty(payload.AdminToolIcons);
        Assert.False(payload.Manifest.Includes.PersonalList);
    }

    [Fact]
    public void Corrupted_settings_are_rejected_by_checksum()
    {
        var archive = ReplaceEntry(SettingsBackup.Create(Settings, createdAt: Now), "settings.json", Encoding.UTF8.GetBytes("""{ "formatVersion": 2 }"""));

        var result = SettingsBackup.Read(archive);

        Assert.False(result.Ok);
        Assert.Contains("контрольная сумма", result.Error!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Undeclared_file_is_rejected()
    {
        var archive = AddEntry(SettingsBackup.Create(Settings, createdAt: Now), "extra.txt", [1]);

        var result = SettingsBackup.Read(archive);

        Assert.False(result.Ok);
        Assert.Contains("которых нет в манифесте", result.Error!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Duplicate_entry_is_rejected()
    {
        var archive = AddEntry(SettingsBackup.Create(Settings, createdAt: Now), "settings.json", Settings);

        var result = SettingsBackup.Read(archive);

        Assert.False(result.Ok);
        Assert.Contains("повторяющийся", result.Error!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Path_traversal_is_rejected()
    {
        var settings = Encoding.UTF8.GetBytes("{}");
        var manifest = ManifestJson([("../evil.txt", settings)]);
        var archive = Zip(("manifest.json", Encoding.UTF8.GetBytes(manifest)), ("../evil.txt", settings));

        var result = SettingsBackup.Read(archive);

        Assert.False(result.Ok);
        Assert.Contains("недопустимый", result.Error!, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Other", 1, true)]
    [InlineData("YetAnotherOneCLauncher.Backup", 2, true)]
    [InlineData("YetAnotherOneCLauncher.Backup", 1, false)]
    public void Wrong_format_version_or_missing_settings_is_rejected(string format, int version, bool includeSettings)
    {
        var settings = Encoding.UTF8.GetBytes("{}");
        var manifest = ManifestJson([("settings.json", settings)], format, version, includeSettings);
        var archive = Zip(("manifest.json", Encoding.UTF8.GetBytes(manifest)), ("settings.json", settings));

        var result = SettingsBackup.Read(archive);

        Assert.False(result.Ok);
    }

    [Fact]
    public void Settings_must_be_json_object()
    {
        Assert.Throws<ArgumentException>(() => SettingsBackup.Create(Encoding.UTF8.GetBytes("[]")));
        Assert.Throws<ArgumentException>(() => SettingsBackup.Create(Array.Empty<byte>()));
        Assert.Throws<ArgumentException>(() => SettingsBackup.Create(Encoding.UTF8.GetBytes("{ oops")));
    }

    [Fact]
    public void Unsafe_icon_names_are_rejected()
    {
        var icons = new Dictionary<string, byte[]> { ["../icon.png"] = [1] };

        Assert.Throws<ArgumentException>(() => SettingsBackup.Create(Settings, adminToolIcons: icons));
    }

    [Fact]
    public void Empty_and_foreign_archives_are_rejected()
    {
        Assert.False(SettingsBackup.Read(Array.Empty<byte>()).Ok);
        Assert.False(SettingsBackup.Read(Encoding.UTF8.GetBytes("not a zip")).Ok);
        Assert.False(SettingsBackup.Read(Zip(("readme.txt", new byte[] { 1 }))).Ok);
    }

    [Fact]
    public void Too_many_icons_are_rejected()
    {
        var icons = Enumerable.Range(0, SettingsBackup.MaxIcons + 1)
            .ToDictionary(i => $"icon-{i}.png", _ => new byte[] { 1 });

        Assert.Throws<ArgumentException>(() => SettingsBackup.Create(Settings, adminToolIcons: icons));
    }

    private static string ManifestJson(
        (string Path, byte[] Bytes)[] files,
        string format = SettingsBackup.FormatName,
        int version = SettingsBackup.CurrentVersion,
        bool includeSettings = true)
    {
        var manifest = new
        {
            format,
            version,
            appVersion = "0.5.0",
            createdAt = Now,
            includes = new { settings = includeSettings, personalList = false, adminToolIcons = 0 },
            files = files.Select(f => new
            {
                path = f.Path,
                sha256 = Convert.ToHexStringLower(SHA256.HashData(f.Bytes)),
                size = f.Bytes.Length,
            }),
        };
        return JsonSerializer.Serialize(manifest);
    }

    private static byte[] Zip(params (string Name, byte[] Bytes)[] entries)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, bytes) in entries)
            {
                var entry = archive.CreateEntry(name);
                using var entryStream = entry.Open();
                entryStream.Write(bytes);
            }
        }

        return stream.ToArray();
    }

    private static byte[] AddEntry(byte[] archiveBytes, string name, byte[] bytes)
    {
        using var stream = new MemoryStream();
        stream.Write(archiveBytes);
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = archive.CreateEntry(name);
            using var entryStream = entry.Open();
            entryStream.Write(bytes);
        }

        return stream.ToArray();
    }

    private static byte[] ReplaceEntry(byte[] archiveBytes, string name, byte[] bytes)
    {
        using var stream = new MemoryStream();
        stream.Write(archiveBytes);
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            archive.GetEntry(name)?.Delete();
            var entry = archive.CreateEntry(name);
            using var entryStream = entry.Open();
            entryStream.Write(bytes);
        }

        return stream.ToArray();
    }
}



