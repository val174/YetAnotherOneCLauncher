using System.Text;
using Microsoft.Extensions.Logging;
using YetAnotherOneCLauncher.Core.Debugging;
using YetAnotherOneCLauncher.Core.Text;

namespace YetAnotherOneCLauncher.Core.Tests;

/// <summary>Точечное изменение типа отладки в профиле 1Cv8.pfl.</summary>
public class DebuggerProfileEditorTests
{
    [Fact]
    public void Support_is_windows_only()
    {
        Assert.Equal(OperatingSystem.IsWindows(), DebuggerProfileEditor.IsSupported);
    }

    [Fact]
    public async Task Debugger_type_http_to_tcp_changes_only_value_and_keeps_encoding_and_newlines()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = CopyFixture(temp, "1Cv8-debug-http.pfl");
        var original = File.ReadAllBytes(profile);

        var result = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "tcp");

        Assert.True(result.Success, result.Error);
        Assert.True(result.Changed);
        Assert.False(result.DryRun);
        Assert.Equal("debuggerType", result.ParameterName);
        Assert.Equal("http", result.OldValue);
        Assert.Equal("tcp", result.NewValue);
        Assert.Null(result.Error);
        Assert.True(result.WouldChange);
        Assert.NotNull(result.BackupPath);
        Assert.Equal(Expected("1Cv8-debug-http.pfl", "debuggerType=http", "debuggerType=tcp"), File.ReadAllBytes(profile));
        Assert.Equal(original, File.ReadAllBytes(result.BackupPath!));
        var format = TextFileCodec.Decode(File.ReadAllBytes(profile)).Format;
        Assert.Equal(TextEncodingKind.Utf8, format.EncodingKind);
        Assert.True(format.HasBom);
        Assert.Equal("\r\n", format.NewLine);
    }

    [Fact]
    public async Task Debugger_type_tcp_to_http_keeps_lf_and_no_bom()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = CopyFixture(temp, "1Cv8-debug-tcp.pfl");

        var result = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "http");

        Assert.True(result.Success, result.Error);
        Assert.True(result.Changed);
        Assert.Equal("tcp", result.OldValue);
        Assert.Equal("http", result.NewValue);
        var bytes = File.ReadAllBytes(profile);
        Assert.Equal(Expected("1Cv8-debug-tcp.pfl", "debuggerType=tcp", "debuggerType=http"), bytes);
        Assert.NotEqual(0xEF, bytes[0]);
        Assert.DoesNotContain((byte)'\r', bytes);
    }

    [Fact]
    public async Task Alternative_debugservertype_works_and_keeps_utf16_bom_and_crlf()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = CopyFixture(temp, "1Cv8-debugservertype-http.pfl");
        var original = File.ReadAllBytes(profile);
        var beforeFormat = TextFileCodec.Decode(original).Format;
        Assert.Equal(TextEncodingKind.Utf16LittleEndian, beforeFormat.EncodingKind);
        Assert.True(beforeFormat.HasBom);
        Assert.Equal("\r\n", beforeFormat.NewLine);

        var result = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "tcp");

        Assert.True(result.Success, result.Error);
        Assert.True(result.Changed);
        Assert.Equal("debugservertype", result.ParameterName);
        Assert.Equal("http", result.OldValue);
        Assert.Equal("tcp", result.NewValue);
        var bytes = File.ReadAllBytes(profile);
        Assert.Equal(Expected("1Cv8-debugservertype-http.pfl", "debugservertype=http", "debugservertype=tcp"), bytes);
        Assert.Equal([0xFF, 0xFE], bytes[..2]);
    }

    [Fact]
    public async Task Missing_parameter_returns_clear_error_and_does_not_change_file()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = CopyFixture(temp, "1Cv8-debug-missing.pfl");
        var original = File.ReadAllBytes(profile);

        var result = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "tcp");

        Assert.False(result.Success);
        Assert.False(result.Changed);
        Assert.Contains("не найден", result.Error, StringComparison.Ordinal);
        Assert.Equal(original, File.ReadAllBytes(profile));
        Assert.Empty(Backups(profile));
    }

    [Fact]
    public async Task Multiple_occurrences_return_error_with_line_numbers_and_do_not_change_file()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = CopyFixture(temp, "1Cv8-debug-duplicate.pfl");
        var original = File.ReadAllBytes(profile);

        var result = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "tcp");

        Assert.False(result.Success);
        Assert.Contains("несколько", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("строка 2", result.Error, StringComparison.Ordinal);
        Assert.Contains("строка 3", result.Error, StringComparison.Ordinal);
        Assert.Contains("debuggerType", result.Error, StringComparison.Ordinal);
        Assert.Contains("debugservertype", result.Error, StringComparison.Ordinal);
        Assert.Equal(original, File.ReadAllBytes(profile));
        Assert.Empty(Backups(profile));
    }

    [Fact]
    public async Task Already_target_value_is_success_without_rewrite_or_backup()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = CopyFixture(temp, "1Cv8-debug-tcp.pfl");
        var original = File.ReadAllBytes(profile);

        var result = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "tcp");

        Assert.True(result.Success, result.Error);
        Assert.False(result.Changed);
        Assert.False(result.DryRun);
        Assert.False(result.WouldChange);
        Assert.Equal("tcp", result.OldValue);
        Assert.Equal("tcp", result.NewValue);
        Assert.Null(result.BackupPath);
        Assert.Equal(original, File.ReadAllBytes(profile));
        Assert.Empty(Backups(profile));
    }

    [Fact]
    public async Task Dry_run_shows_change_without_writing_or_backup()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = CopyFixture(temp, "1Cv8-debug-http.pfl");
        var original = File.ReadAllBytes(profile);

        var result = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "tcp", new DebuggerProfileEditOptions { DryRun = true });

        Assert.True(result.Success, result.Error);
        Assert.True(result.DryRun);
        Assert.False(result.Changed);
        Assert.True(result.WouldChange);
        Assert.Equal("debuggerType", result.ParameterName);
        Assert.Equal("http", result.OldValue);
        Assert.Equal("tcp", result.NewValue);
        Assert.Null(result.BackupPath);
        Assert.Equal(original, File.ReadAllBytes(profile));
        Assert.Empty(Backups(profile));
    }

    [Fact]
    public async Task Backups_have_unique_names_and_original_content()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = CopyFixture(temp, "1Cv8-debug-http.pfl");
        var original = File.ReadAllBytes(profile);

        var first = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "tcp");
        var second = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "http");

        Assert.True(first.Success, first.Error);
        Assert.True(second.Success, second.Error);
        Assert.NotNull(first.BackupPath);
        Assert.NotNull(second.BackupPath);
        Assert.NotEqual(first.BackupPath, second.BackupPath);
        Assert.StartsWith("1Cv8.pfl.bak.", Path.GetFileName(first.BackupPath), StringComparison.Ordinal);
        Assert.StartsWith("1Cv8.pfl.bak.", Path.GetFileName(second.BackupPath), StringComparison.Ordinal);
        Assert.Equal(original, File.ReadAllBytes(first.BackupPath!));
        Assert.Equal(Expected("1Cv8-debug-http.pfl", "debuggerType=http", "debuggerType=tcp"), File.ReadAllBytes(second.BackupPath!));
        Assert.Equal(2, Backups(profile).Length);
    }

    [Fact]
    public async Task Broken_file_returns_clear_error_without_write()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = CopyFixture(temp, "1Cv8-debug-broken.pfl");
        var original = File.ReadAllBytes(profile);

        var result = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "tcp");

        Assert.False(result.Success);
        Assert.Contains("Некорректный заголовок", result.Error, StringComparison.Ordinal);
        Assert.Equal(original, File.ReadAllBytes(profile));
        Assert.Empty(Backups(profile));
    }

    [Fact]
    public async Task Structured_profile_changes_debugger_type_and_ignores_numeric_debugServerType()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = CopyFixture(temp, "1Cv8-debug-structured-http.pfl");
        var original = File.ReadAllBytes(profile);

        var result = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "tcp");

        Assert.True(result.Success, result.Error);
        Assert.True(result.Changed);
        Assert.Equal("debuggerType", result.ParameterName);
        Assert.Equal("http", result.OldValue);
        Assert.Equal("tcp", result.NewValue);
        Assert.Equal(
            Expected("1Cv8-debug-structured-http.pfl", "{\"S\",\"http\"}", "{\"S\",\"tcp\"}"),
            File.ReadAllBytes(profile));
        Assert.Equal(original, File.ReadAllBytes(result.BackupPath!));
        var format = TextFileCodec.Decode(File.ReadAllBytes(profile)).Format;
        Assert.Equal(TextEncodingKind.Utf8, format.EncodingKind);
        Assert.True(format.HasBom);
        Assert.Equal("\r\n", format.NewLine);
        Assert.Contains("{\"N\",3}", TextFileCodec.Decode(File.ReadAllBytes(profile)).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Structured_profile_supports_string_debugServerType()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = CopyFixture(temp, "1Cv8-debug-structured-alt-http.pfl");

        var result = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "tcp");

        Assert.True(result.Success, result.Error);
        Assert.True(result.Changed);
        Assert.Equal("debugServerType", result.ParameterName);
        Assert.Equal("http", result.OldValue);
        Assert.Equal("tcp", result.NewValue);
        Assert.Equal(
            Expected("1Cv8-debug-structured-alt-http.pfl", "{\"S\",\"http\"}", "{\"S\",\"tcp\"}"),
            File.ReadAllBytes(profile));
    }

    [Fact]
    public async Task Structured_profile_with_only_numeric_debugServerType_reports_missing_parameter()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = CopyFixture(temp, "1Cv8-debug-structured-missing.pfl");
        var original = File.ReadAllBytes(profile);

        var result = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "tcp");

        Assert.False(result.Success);
        Assert.Contains("не найден", result.Error, StringComparison.Ordinal);
        Assert.Equal(original, File.ReadAllBytes(profile));
        Assert.Empty(Backups(profile));
    }

    [Fact]
    public async Task Structured_profile_with_two_string_occurrences_returns_error()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = CopyFixture(temp, "1Cv8-debug-structured-duplicate.pfl");
        var original = File.ReadAllBytes(profile);

        var result = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "tcp");

        Assert.False(result.Success);
        Assert.Contains("несколько", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("debuggerType", result.Error, StringComparison.Ordinal);
        Assert.Contains("debugServerType", result.Error, StringComparison.Ordinal);
        Assert.Equal(original, File.ReadAllBytes(profile));
        Assert.Empty(Backups(profile));
    }

    [Fact]
    public async Task Structured_broken_profile_returns_clear_error_without_write()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = CopyFixture(temp, "1Cv8-debug-structured-broken.pfl");
        var original = File.ReadAllBytes(profile);

        var result = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "tcp");

        Assert.False(result.Success);
        Assert.Contains("не закрыт", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(original, File.ReadAllBytes(profile));
        Assert.Empty(Backups(profile));
    }

    [Fact]
    public async Task Empty_structured_debug_section_is_filled_with_debug_settings()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = CopyFixture(temp, "1Cv8-debug-structured-empty.pfl");
        var original = File.ReadAllBytes(profile);

        var result = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "tcp");

        Assert.True(result.Success, result.Error);
        Assert.True(result.Changed);
        Assert.True(result.WouldChange);
        Assert.Equal("debuggerType", result.ParameterName);
        Assert.Null(result.OldValue);
        Assert.Equal("tcp", result.NewValue);
        Assert.Equal(
            Fixtures.Read("1Cv8-debug-structured-empty-filled-tcp.pfl"),
            File.ReadAllBytes(profile));
        Assert.Equal(original, File.ReadAllBytes(result.BackupPath!));
        var format = TextFileCodec.Decode(File.ReadAllBytes(profile)).Format;
        Assert.Equal(TextEncodingKind.Utf8, format.EncodingKind);
        Assert.True(format.HasBom);
        Assert.Equal("\r\n", format.NewLine);
        var text = TextFileCodec.Decode(File.ReadAllBytes(profile)).Text;
        Assert.Contains("{\"debuggerType\",", text, StringComparison.Ordinal);
        Assert.Contains("{\"S\",\"tcp\"}", text, StringComparison.Ordinal);
        Assert.Contains("\"debugServerType\",", text, StringComparison.Ordinal);
        Assert.Contains("{\"N\",3}", text, StringComparison.Ordinal);
        Assert.Contains("\"localDebugServerAddr\",", text, StringComparison.Ordinal);
        Assert.Contains("\"DbgsPassword\",", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Empty_structured_debug_section_dry_run_does_not_write()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = CopyFixture(temp, "1Cv8-debug-structured-empty.pfl");
        var original = File.ReadAllBytes(profile);

        var result = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(
            profile, "http", new DebuggerProfileEditOptions { DryRun = true });

        Assert.True(result.Success, result.Error);
        Assert.True(result.DryRun);
        Assert.False(result.Changed);
        Assert.True(result.WouldChange);
        Assert.Null(result.OldValue);
        Assert.Equal("http", result.NewValue);
        Assert.Null(result.BackupPath);
        Assert.Equal(original, File.ReadAllBytes(profile));
        Assert.Empty(Backups(profile));
    }

    [Fact]
    public async Task Filled_debug_section_is_idempotent_on_repeated_call()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = CopyFixture(temp, "1Cv8-debug-structured-empty.pfl");
        var first = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "tcp");
        Assert.True(first.Success, first.Error);
        var afterFirst = File.ReadAllBytes(profile);

        var second = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "tcp");

        Assert.True(second.Success, second.Error);
        Assert.False(second.Changed);
        Assert.False(second.WouldChange);
        Assert.Equal("tcp", second.OldValue);
        Assert.Null(second.BackupPath);
        Assert.Equal(afterFirst, File.ReadAllBytes(profile));
        Assert.Single(Backups(profile));
    }

    [Fact]
    public async Task Missing_structured_debug_section_is_added_with_all_settings()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = CopyFixture(temp, "1Cv8-debug-structured-no-debug.pfl");
        var original = File.ReadAllBytes(profile);

        var result = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "tcp");

        Assert.True(result.Success, result.Error);
        Assert.True(result.Changed);
        Assert.True(result.WouldChange);
        Assert.Equal("debuggerType", result.ParameterName);
        Assert.Null(result.OldValue);
        Assert.Equal("tcp", result.NewValue);
        Assert.Equal(
            Fixtures.Read("1Cv8-debug-structured-empty-filled-tcp.pfl"),
            File.ReadAllBytes(profile));
        Assert.Equal(original, File.ReadAllBytes(result.BackupPath!));
        var format = TextFileCodec.Decode(File.ReadAllBytes(profile)).Format;
        Assert.Equal(TextEncodingKind.Utf8, format.EncodingKind);
        Assert.True(format.HasBom);
        Assert.Equal("\r\n", format.NewLine);

        var second = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "tcp");
        Assert.True(second.Success, second.Error);
        Assert.False(second.Changed);
        Assert.False(second.WouldChange);
        Assert.Equal("tcp", second.OldValue);
        Assert.Null(second.BackupPath);
        Assert.Single(Backups(profile));
    }

    [Fact]
    public async Task Missing_structured_debug_section_dry_run_does_not_write()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = CopyFixture(temp, "1Cv8-debug-structured-no-debug.pfl");
        var original = File.ReadAllBytes(profile);

        var result = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(
            profile, "http", new DebuggerProfileEditOptions { DryRun = true });

        Assert.True(result.Success, result.Error);
        Assert.True(result.DryRun);
        Assert.False(result.Changed);
        Assert.True(result.WouldChange);
        Assert.Null(result.OldValue);
        Assert.Equal("http", result.NewValue);
        Assert.Null(result.BackupPath);
        Assert.Equal(original, File.ReadAllBytes(profile));
        Assert.Empty(Backups(profile));
    }

    [Fact]
    public async Task Missing_structured_debug_section_is_added_after_last_entry_when_no_terminator()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = temp.Combine("1Cv8.pfl");
        var originalText = "{\r\n{\"\"},\r\n{\r\n{\"Other\",\r\n{\"S\",\"keep\"}}\r\n}\r\n}";
        await File.WriteAllTextAsync(profile, originalText, new UTF8Encoding(false));

        var result = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "http");

        Assert.True(result.Success, result.Error);
        Assert.True(result.Changed);
        var text = TextFileCodec.Decode(File.ReadAllBytes(profile)).Text;
        Assert.StartsWith("{\r\n{\"\"},\r\n{\r\n{\"Other\",\r\n{\"S\",\"keep\"}},\r\n{\"debug\",\r\n", text, StringComparison.Ordinal);
        Assert.Contains("\"debuggerType\",\r\n{\"S\",\"http\"}", text, StringComparison.Ordinal);
        Assert.Contains("\"localDebugServerPortRanges\",", text, StringComparison.Ordinal);
        Assert.Contains("\"DbgsPassword\",", text, StringComparison.Ordinal);
        Assert.EndsWith("}\r\n}\r\n}", text, StringComparison.Ordinal);
        Assert.Equal(originalText, TextFileCodec.Decode(File.ReadAllBytes(result.BackupPath!)).Text);
    }

    [Fact]
    public async Task Missing_ini_debug_section_is_appended_with_full_section()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = temp.Combine("1Cv8.pfl");
        var originalText = "[General]\r\nVersion=8.3.20\r\n\r\n[Other]\r\nKeep=1\r\n";
        await File.WriteAllTextAsync(profile, originalText, new UTF8Encoding(false));

        var result = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "tcp");

        Assert.True(result.Success, result.Error);
        Assert.True(result.Changed);
        Assert.Equal("debuggerType", result.ParameterName);
        Assert.Null(result.OldValue);
        Assert.Equal("tcp", result.NewValue);
        var expectedText = originalText + "\r\n[debug]\r\ndebuggerType=tcp\r\n";
        Assert.Equal(expectedText, TextFileCodec.Decode(File.ReadAllBytes(profile)).Text);
        Assert.Equal(originalText, TextFileCodec.Decode(File.ReadAllBytes(result.BackupPath!)).Text);

        var second = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "tcp");
        Assert.True(second.Success, second.Error);
        Assert.False(second.Changed);
        Assert.Equal("tcp", second.OldValue);
        Assert.Single(Backups(profile));
    }

    [Fact]
    public async Task Broken_structured_profile_without_debug_reports_error_and_does_not_write()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = temp.Combine("1Cv8.pfl");
        var originalText = "{\r\n{\"\"},\r\n{\r\n{\"Other\",\r\n{\"S\",\"keep\"}}";
        await File.WriteAllTextAsync(profile, originalText, new UTF8Encoding(false));
        var original = File.ReadAllBytes(profile);

        var result = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "tcp");

        Assert.False(result.Success);
        Assert.Contains("повреждён", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(original, File.ReadAllBytes(profile));
        Assert.Empty(Backups(profile));
    }

    [Fact]
    public async Task Invalid_target_is_rejected_without_write()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = CopyFixture(temp, "1Cv8-debug-http.pfl");
        var original = File.ReadAllBytes(profile);

        var result = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "udp");

        Assert.False(result.Success);
        Assert.Contains("http", result.Error, StringComparison.Ordinal);
        Assert.Contains("tcp", result.Error, StringComparison.Ordinal);
        Assert.Equal(original, File.ReadAllBytes(profile));
        Assert.Empty(Backups(profile));
    }

    [Fact]
    public async Task Locked_file_returns_error_and_does_not_write()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = CopyFixture(temp, "1Cv8-debug-http.pfl");
        var original = File.ReadAllBytes(profile);
        DebuggerProfileEditResult result;
        await using (var lockStream = new FileStream(profile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            result = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(profile, "tcp");
        }

        Assert.False(result.Success);
        Assert.Contains("занят", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("конфигуратор", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(original, File.ReadAllBytes(profile));
        Assert.Empty(Backups(profile));
    }

    [Fact]
    public async Task Recent_write_warning_is_reported_and_logged()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var profile = CopyFixture(temp, "1Cv8-debug-http.pfl");
        File.SetLastWriteTimeUtc(profile, DateTime.UtcNow);
        var logger = new CollectingLogger();

        var result = await DebuggerProfileEditor.UpdateDebuggerTypeAsync(
            profile, "tcp", new DebuggerProfileEditOptions { Logger = logger });

        Assert.True(result.Success, result.Error);
        Assert.Contains("недавно изменён", result.Warning, StringComparison.OrdinalIgnoreCase);
        var log = string.Join("\n", logger.Messages);
        Assert.Contains(profile, log, StringComparison.Ordinal);
        Assert.Contains("debuggerType", log, StringComparison.Ordinal);
        Assert.Contains("http", log, StringComparison.Ordinal);
        Assert.Contains("tcp", log, StringComparison.Ordinal);
        Assert.Contains(result.BackupPath!, log, StringComparison.Ordinal);
        Assert.Contains("result=success", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Guid_and_base_name_lookup_finds_profile()
    {
        if (!DebuggerProfileEditor.IsSupported) return;
        using var temp = new TempDirectory();
        var id = Guid.Parse("12345678-1234-1234-1234-1234567890ab");
        var profile = temp.Combine("1C", "1cv8", id.ToString("D"), "1Cv8.pfl");
        Directory.CreateDirectory(Path.GetDirectoryName(profile)!);
        File.Copy(Fixtures.PathOf("1Cv8-debug-http.pfl"), profile);
        var ibases = temp.Combine("ibases.v8i");
        await File.WriteAllTextAsync(ibases,
            $"[Моя база]\r\nConnect=File=\"C:\\Base\";\r\nID={id:D}\r\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        Assert.Equal(profile, DebuggerProfileEditor.GetProfilePath(id, temp.Path));
        Assert.Equal(id, DebuggerProfileEditor.FindBaseId("Моя база", [ibases]));
        var result = await DebuggerProfileEditor.UpdateDebuggerTypeForBaseAsync("Моя база", "tcp", new DebuggerProfileEditOptions
        {
            IbasesPaths = [ibases],
            AppDataRoot = temp.Path,
        });

        Assert.True(result.Success, result.Error);
        Assert.True(result.Changed);
        Assert.Equal(profile, result.ProfilePath);
        Assert.Equal(Expected("1Cv8-debug-http.pfl", "debuggerType=http", "debuggerType=tcp"), File.ReadAllBytes(profile));
    }

    private static string CopyFixture(TempDirectory temp, string fixture)
    {
        var path = temp.Combine("1Cv8.pfl");
        File.Copy(Fixtures.PathOf(fixture), path);
        return path;
    }

    private static byte[] Expected(string fixture, string oldText, string newText)
    {
        var decoded = TextFileCodec.Decode(Fixtures.Read(fixture));
        var text = decoded.Text.Replace(oldText, newText, StringComparison.Ordinal);
        return TextFileCodec.Encode(text, decoded.Format);
    }

    private static string[] Backups(string profile) =>
        Directory.GetFiles(Path.GetDirectoryName(profile)!, Path.GetFileName(profile) + ".bak.*");

    private sealed class CollectingLogger : ILogger
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }
}
