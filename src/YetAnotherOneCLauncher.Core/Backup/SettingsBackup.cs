using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace YetAnotherOneCLauncher.Core.Backup;

/// <summary>Состав копии: что именно лежит в архиве.</summary>
public sealed class BackupIncludes
{
    /// <summary>Настройки лаунчера (вместе с пресетами, метками, инструментами).</summary>
    public bool Settings { get; set; }

    /// <summary>Личный список баз <c>ibases.v8i</c>.</summary>
    public bool PersonalList { get; set; }

    /// <summary>Сколько значков средств администрирования приложено.</summary>
    public int AdminToolIcons { get; set; }
}

/// <summary>Файл в копии и его контрольная сумма.</summary>
public sealed class BackupFile
{
    /// <summary>Путь внутри архива, всегда с прямыми слэшами.</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>SHA-256 содержимого, шестнадцатеричная строка.</summary>
    public string Sha256 { get; set; } = string.Empty;

    public long Size { get; set; }
}

/// <summary>Манифест копии: формат, версия, состав и контрольные суммы.</summary>
public sealed class BackupManifest
{
    public string Format { get; set; } = string.Empty;

    public int Version { get; set; }

    public string? AppVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Короткая пометка: вручную, перед восстановлением, еженедельно.</summary>
    public string? Note { get; set; }

    public BackupIncludes Includes { get; set; } = new();

    public List<BackupFile> Files { get; set; } = [];
}

/// <summary>Проверенное содержимое копии.</summary>
/// <param name="SettingsJson">Байты <c>settings.json</c>.</param>
/// <param name="PersonalList">Байты <c>ibases.v8i</c>; <c>null</c> — списка в копии нет.</param>
/// <param name="AdminToolIcons">Значки инструментов: имя файла → содержимое.</param>
/// <param name="Manifest">Манифест копии.</param>
public sealed record BackupPayload(
    byte[] SettingsJson,
    byte[]? PersonalList,
    IReadOnlyDictionary<string, byte[]> AdminToolIcons,
    BackupManifest Manifest);

/// <summary>Результат чтения копии: содержимое или понятная причина отказа.</summary>
public sealed record BackupReadResult(BackupPayload? Payload, string? Error)
{
    public bool Ok => Payload is not null;

    public static BackupReadResult Fail(string error) => new(null, error);

    public static BackupReadResult Success(BackupPayload payload) => new(payload, null);
}

/// <summary>
/// Резервная копия настроек: один zip с манифестом и SHA-256. Внутри только настройки,
/// личный список и используемые значки инструментов; пароли, кэши и журналы не попадают.
/// </summary>
public static class SettingsBackup
{
    public const string FormatName = "YetAnotherOneCLauncher.Backup";

    public const int CurrentVersion = 1;

    public const int MaxArchiveBytes = 50 * 1024 * 1024;

    public const int MaxSettingsBytes = 10 * 1024 * 1024;

    public const int MaxListBytes = 20 * 1024 * 1024;

    public const int MaxIconBytes = 2 * 1024 * 1024;

    public const int MaxIcons = 100;

    public const int MaxEntries = 256;

    private const string ManifestPath = "manifest.json";
    private const string SettingsPath = "settings.json";
    private const string ListPath = "ibases.v8i";
    private const string IconFolder = "tool-icons/";

    private static readonly BackupJsonContext Json = new(new JsonSerializerOptions(BackupJsonContext.Default.Options)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    /// <summary>Собрать архив копии.</summary>
    /// <param name="settingsJson">Содержимое <c>settings.json</c>.</param>
    /// <param name="personalList">Содержимое личного <c>ibases.v8i</c>; <c>null</c> — без списка.</param>
    /// <param name="adminToolIcons">Значки инструментов: имя файла → содержимое.</param>
    /// <param name="appVersion">Версия лаунчера для манифеста.</param>
    /// <param name="createdAt">Время копии; для тестов можно задать.</param>
    public static byte[] Create(
        byte[] settingsJson,
        byte[]? personalList = null,
        IReadOnlyDictionary<string, byte[]>? adminToolIcons = null,
        string? appVersion = null,
        DateTimeOffset? createdAt = null,
        string? note = null)
    {
        ArgumentNullException.ThrowIfNull(settingsJson);
        if (settingsJson.Length is 0 or > MaxSettingsBytes)
        {
            throw new ArgumentException("Файл настроек пуст или слишком велик для копии.", nameof(settingsJson));
        }

        EnsureJsonObject(settingsJson, "настроек");

        if (personalList is { Length: > MaxListBytes })
        {
            throw new ArgumentException("Личный список баз слишком велик для копии.", nameof(personalList));
        }

        var icons = adminToolIcons ?? new Dictionary<string, byte[]>();
        if (icons.Count > MaxIcons)
        {
            throw new ArgumentException($"В копию можно включить не больше {MaxIcons} значков.", nameof(adminToolIcons));
        }

        var payload = new List<(string Path, byte[] Bytes)>
        {
            (SettingsPath, settingsJson),
        };
        if (personalList is not null)
        {
            payload.Add((ListPath, personalList));
        }

        foreach (var (name, bytes) in icons)
        {
            if (!IsSafeIconName(name))
            {
                throw new ArgumentException($"Недопустимое имя значка: {name}", nameof(adminToolIcons));
            }

            if (bytes is null || bytes.Length is 0 or > MaxIconBytes)
            {
                throw new ArgumentException($"Значок «{name}» пуст или слишком велик.", nameof(adminToolIcons));
            }

            payload.Add((IconFolder + name, bytes));
        }

        var manifest = new BackupManifest
        {
            Format = FormatName,
            Version = CurrentVersion,
            AppVersion = appVersion,
            CreatedAt = createdAt ?? DateTimeOffset.Now,
            Note = note,
            Includes = new BackupIncludes
            {
                Settings = true,
                PersonalList = personalList is not null,
                AdminToolIcons = icons.Count,
            },
            Files = [.. payload.Select(p => new BackupFile
            {
                Path = p.Path,
                Sha256 = Convert.ToHexStringLower(SHA256.HashData(p.Bytes)),
                Size = p.Bytes.Length,
            })],
        };

        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, ManifestPath, JsonSerializer.SerializeToUtf8Bytes(manifest, Json.BackupManifest));
            foreach (var (path, bytes) in payload)
            {
                WriteEntry(archive, path, bytes);
            }
        }

        return stream.ToArray();
    }

    /// <summary>Прочитать и проверить копию. Ничего не распаковывает на диск.</summary>
    public static BackupReadResult Read(ReadOnlySpan<byte> archiveBytes)
    {
        if (archiveBytes.IsEmpty)
        {
            return BackupReadResult.Fail("Файл копии пуст.");
        }

        if (archiveBytes.Length > MaxArchiveBytes)
        {
            return BackupReadResult.Fail("Файл копии слишком большой.");
        }

        try
        {
            using var stream = new MemoryStream(archiveBytes.ToArray(), writable: false);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            return ReadArchive(archive);
        }
        catch (InvalidDataException ex)
        {
            return BackupReadResult.Fail("Файл не похож на архив копии: " + ex.Message);
        }
        catch (JsonException ex)
        {
            return BackupReadResult.Fail("Манифест копии повреждён: " + ex.Message);
        }
    }

    /// <summary>Проверить, что имя файла значка безопасно (без каталогов).</summary>
    public static bool IsSafeIconName(string? name) =>
        name is { Length: > 0 and <= 100 }
        && name is not ("." or "..")
        && name.IndexOfAny(['/', '\\', ':']) < 0
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private static BackupReadResult ReadArchive(ZipArchive archive)
    {
        if (archive.Entries.Count > MaxEntries)
        {
            return BackupReadResult.Fail("В копии слишком много файлов.");
        }

        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        long total = 0;
        foreach (var entry in archive.Entries)
        {
            if (!IsSafeEntryPath(entry.FullName) || !entries.TryAdd(entry.FullName, entry))
            {
                return BackupReadResult.Fail("В копии недопустимый или повторяющийся путь файла.");
            }

            total += entry.Length;
            if (total > MaxArchiveBytes)
            {
                return BackupReadResult.Fail("Содержимое копии слишком большое.");
            }
        }

        if (!entries.TryGetValue(ManifestPath, out var manifestEntry))
        {
            return BackupReadResult.Fail("В копии нет manifest.json.");
        }

        var manifestBytes = ReadEntry(manifestEntry, 1024 * 1024);
        if (manifestBytes is null)
        {
            return BackupReadResult.Fail("Манифест копии слишком большой.");
        }

        var manifest = JsonSerializer.Deserialize(manifestBytes, Json.BackupManifest);
        if (manifest is null
            || !string.Equals(manifest.Format, FormatName, StringComparison.Ordinal)
            || manifest.Version != CurrentVersion)
        {
            return BackupReadResult.Fail("Это не копия YetAnotherOneCLauncher или её версия не поддерживается.");
        }

        if (!manifest.Includes.Settings || manifest.Files is null)
        {
            return BackupReadResult.Fail("В копии нет настроек.");
        }

        var declared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in manifest.Files)
        {
            if (file is null || !IsSafeEntryPath(file.Path) || !declared.Add(file.Path))
            {
                return BackupReadResult.Fail("Манифест копии содержит недопустимые пути.");
            }

            if (!entries.TryGetValue(file.Path, out var entry))
            {
                return BackupReadResult.Fail($"В копии нет файла «{file.Path}».");
            }

            if (entry.Length != file.Size)
            {
                return BackupReadResult.Fail($"Размер файла «{file.Path}» не совпадает с манифестом.");
            }

            var bytes = ReadEntry(entry, MaxListBytes);
            if (bytes is null)
            {
                return BackupReadResult.Fail($"Файл «{file.Path}» слишком большой.");
            }

            if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(bytes)), file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                return BackupReadResult.Fail($"Файл «{file.Path}» повреждён: контрольная сумма не совпадает.");
            }
        }

        if (entries.Keys.Any(path => path != ManifestPath && !declared.Contains(path)))
        {
            return BackupReadResult.Fail("В копии есть файлы, которых нет в манифесте.");
        }

        if (!declared.Contains(SettingsPath))
        {
            return BackupReadResult.Fail("В копии нет корректного файла настроек.");
        }

        var settingsEntry = entries[SettingsPath];
        if (settingsEntry.Length > MaxSettingsBytes)
        {
            return BackupReadResult.Fail("Файл настроек в копии слишком большой.");
        }

        var settingsJson = ReadEntry(settingsEntry, MaxSettingsBytes);
        if (settingsJson is null)
        {
            return BackupReadResult.Fail("Файл настроек в копии слишком большой.");
        }

        try
        {
            EnsureJsonObject(settingsJson, "настроек");
        }
        catch (ArgumentException ex)
        {
            return BackupReadResult.Fail(ex.Message);
        }

        byte[]? list = null;
        if (declared.Contains(ListPath))
        {
            var listEntry = entries[ListPath];
            if (listEntry.Length > MaxListBytes)
            {
                return BackupReadResult.Fail("Личный список в копии слишком большой.");
            }

            list = ReadEntry(listEntry, MaxListBytes);
            if (list is null)
            {
                return BackupReadResult.Fail("Личный список в копии слишком большой.");
            }
        }

        var icons = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in declared.Where(p => p.StartsWith(IconFolder, StringComparison.Ordinal)))
        {
            var name = path[IconFolder.Length..];
            var iconEntry = entries[path];
            if (!IsSafeIconName(name) || iconEntry.Length > MaxIconBytes)
            {
                return BackupReadResult.Fail($"Значок «{name}» в копии недопустим.");
            }

            var iconBytes = ReadEntry(iconEntry, MaxIconBytes);
            if (iconBytes is null)
            {
                return BackupReadResult.Fail($"Значок «{name}» в копии недопустим.");
            }

            icons[name] = iconBytes;
        }

        if (icons.Count != manifest.Includes.AdminToolIcons)
        {
            return BackupReadResult.Fail("Число значков в копии не совпадает с манифестом.");
        }

        return BackupReadResult.Success(new BackupPayload(settingsJson, list, icons, manifest));
    }

    private static void WriteEntry(ZipArchive archive, string path, byte[] bytes)
    {
        var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        using var entryStream = entry.Open();
        entryStream.Write(bytes);
    }

    private static byte[]? ReadEntry(ZipArchiveEntry entry, int maxBytes)
    {
        if (entry.Length > maxBytes)
        {
            return null;
        }

        using var stream = entry.Open();
        using var memory = new MemoryStream((int)entry.Length);
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private static void EnsureJsonObject(byte[] json, string what)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new ArgumentException($"Файл {what} должен быть JSON-объектом.");
            }
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"Файл {what} — не JSON: {ex.Message}", ex);
        }
    }

    private static bool IsSafeEntryPath(string? path)
    {
        if (path is not { Length: > 0 and <= 260 }
            || path.IndexOfAny(['\\', ':']) >= 0
            || path.StartsWith('/')
            || path.EndsWith('/'))
        {
            return false;
        }

        return path.Split('/').All(part => part is { Length: > 0 } && part is not ("." or ".."));
    }
}

// Генератор кода System.Text.Json: без отражения, совместимо с AOT и обрезкой.
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(BackupManifest))]
internal sealed partial class BackupJsonContext : JsonSerializerContext;

