using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using YetAnotherOneCLauncher.Core.IO;
using YetAnotherOneCLauncher.Core.Text;

namespace YetAnotherOneCLauncher.Core.Profiles;

/// <summary>Файл общего профиля конфигуратора 1С в сохранённом снимке.</summary>
public sealed class ConfiguratorProfileFile
{
    /// <summary>Имя файла профиля: <c>1cv8.pfl</c> или <c>1cv8cmn.pfl</c>.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Путь внутри архива снимка, всегда с прямыми слэшами.</summary>
    public string StoredPath { get; set; } = string.Empty;

    /// <summary>SHA-256 содержимого, шестнадцатеричная строка.</summary>
    public string Sha256 { get; set; } = string.Empty;

    public long Size { get; set; }
}

/// <summary>Пользовательский файл шаблона текста, приложенный к профилю конфигуратора.</summary>
public sealed class ConfiguratorProfileTemplate
{
    /// <summary>Исходный абсолютный путь файла шаблона на машине, где снят снимок.</summary>
    public string OriginalPath { get; set; } = string.Empty;

    /// <summary>Ссылка <c>file://</c> из <c>1cv8cmn.pfl</c>, как она была записана в профиле.</summary>
    public string SourceUrl { get; set; } = string.Empty;

    /// <summary>Путь копии шаблона внутри архива снимка.</summary>
    public string StoredPath { get; set; } = string.Empty;

    /// <summary>SHA-256 содержимого, шестнадцатеричная строка.</summary>
    public string Sha256 { get; set; } = string.Empty;

    public long Size { get; set; }
}

/// <summary>Манифест сохранённого профиля пользовательских настроек конфигуратора 1С.</summary>
public sealed class ConfiguratorProfileManifest
{
    public string Format { get; set; } = string.Empty;

    public int Version { get; set; }

    /// <summary>Постоянный идентификатор профиля; по нему раскладываются копии шаблонов.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Понятное имя профиля (обычно имя каталога снимка).</summary>
    public string Name { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public string? AppVersion { get; set; }

    public List<ConfiguratorProfileFile> Files { get; set; } = [];

    public List<ConfiguratorProfileTemplate> Templates { get; set; } = [];
}

/// <summary>Результат чтения манифеста профиля конфигуратора.</summary>
public sealed record ConfiguratorProfileReadResult(ConfiguratorProfileManifest? Manifest, string? Error)
{
    public bool Ok => Manifest is not null;

    public static ConfiguratorProfileReadResult Fail(string error) => new(null, error);

    public static ConfiguratorProfileReadResult Success(ConfiguratorProfileManifest manifest) => new(manifest, null);
}

/// <summary>Результат сохранения или обновления снимка профиля конфигуратора.</summary>
public sealed record ConfiguratorProfileSaveResult(
    bool Success,
    string SnapshotPath,
    string? Error,
    ConfiguratorProfileManifest? Manifest,
    bool Overwritten,
    string? PreviousVersionPath,
    IReadOnlyList<string> Warnings)
{
    public bool HasWarnings => Warnings.Count > 0;
}

/// <summary>Результат применения сохранённого профиля конфигуратора.</summary>
public sealed record ConfiguratorProfileApplyResult(
    bool Success,
    string? Error,
    string? BackupPath,
    ConfiguratorProfileManifest? Manifest,
    IReadOnlyList<string> AppliedFiles,
    IReadOnlyList<string> AppliedTemplates);

/// <summary>
/// Снимок общих пользовательских настроек конфигуратора 1С: файлы <c>1cv8.pfl</c> и <c>1cv8cmn.pfl</c>
/// из <c>%APPDATA%\1C\1cv8</c>, а также копии подключённых пользовательских шаблонов текста <c>*.st</c>.
/// Хранится одним ZIP-архивом; старые снимки-каталоги поддерживаются только для восстановления.
/// Профили конкретных баз и отладочные настройки в снимок не входят.
/// </summary>
public static class ConfiguratorProfileStore
{
    public const string FormatName = "YetAnotherOneCLauncher.ConfiguratorProfile";

    /// <summary>Версия манифеста в архиве <c>.zip</c>.</summary>
    public const int CurrentVersion = 2;

    /// <summary>Версия манифеста старых снимков-каталогов; они поддерживаются только для восстановления.</summary>
    public const int LegacyVersion = 1;

    public const string ManifestFileName = "manifest.json";

    public const string FilesFolderName = "files";

    public const string TemplatesFolderName = "templates";

    public const string HistoryFolderName = "history";

    public const string TemplatesInstallFolderName = "yaocl-templates";

    public const string ArchiveExtension = ".zip";

    public const string DefaultArchiveFileName = "onec-user-profile.zip";

    /// <summary>Начало имени файла предыдущей версии, лежащего рядом с архивом.</summary>
    public const string HistoryFileMarker = ".history-";

    public const int MaxHistoryFiles = 3;

    public const int MaxProfileFileBytes = 32 * 1024 * 1024;

    public const int MaxTemplateFileBytes = 32 * 1024 * 1024;

    public const int MaxTemplates = 500;

    public const long MaxArchiveBytes = 512L * 1024 * 1024;

    public const long MaxArchiveUncompressedBytes = 512L * 1024 * 1024;

    private const int MaxManifestBytes = 1024 * 1024;

    private const int MaxArchiveEntries = MaxTemplates + 16;

    private static readonly string[] CommonProfileFileNames = ["1cv8.pfl", "1cv8cmn.pfl"];

    private static readonly ConfiguratorProfileJsonContext Json = new(new JsonSerializerOptions(ConfiguratorProfileJsonContext.Default.Options)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    /// <summary>
    /// Есть ли по пути сохранённый профиль: архив <c>.zip</c> или старый каталог снимка с манифестом.
    /// </summary>
    public static bool IsSnapshot(string snapshotPath)
    {
        try
        {
            var fullPath = Path.GetFullPath(snapshotPath);
            if (File.Exists(fullPath))
            {
                return ReadArchive(fullPath).Ok;
            }

            return Directory.Exists(fullPath) && File.Exists(Path.Combine(fullPath, ManifestFileName));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>
    /// Прочитать и проверить манифест сохранённого профиля: архива <c>.zip</c>
    /// или старого каталога (старый формат поддерживается только для восстановления).
    /// </summary>
    public static ConfiguratorProfileReadResult Read(string snapshotPath)
    {
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(snapshotPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return ConfiguratorProfileReadResult.Fail("Некорректный путь к профилю конфигуратора: " + ex.Message);
        }

        if (File.Exists(fullPath))
        {
            return ReadArchive(fullPath);
        }

        if (Directory.Exists(fullPath))
        {
            return ReadLegacy(fullPath);
        }

        return ConfiguratorProfileReadResult.Fail(
            $"Сохранённый профиль конфигуратора не найден: {fullPath}");
    }

    /// <summary>
    /// Сохранить текущие общие профили конфигуратора в один ZIP-архив.
    /// Если файл уже существует, требуется <paramref name="overwriteExisting"/>: прежняя версия
    /// сохраняется отдельным файлом рядом с архивом (не более <see cref="MaxHistoryFiles"/> версий).
    /// </summary>
    public static async Task<ConfiguratorProfileSaveResult> SaveAsync(
        string profilesDirectory,
        string snapshotPath,
        string? name = null,
        bool overwriteExisting = false,
        string? appVersion = null,
        DateTimeOffset? now = null,
        CancellationToken cancellationToken = default)
    {
        string fullSource;
        string fullSnapshot;
        try
        {
            fullSource = Path.GetFullPath(profilesDirectory);
            fullSnapshot = Path.GetFullPath(snapshotPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return SaveFailure(snapshotPath, "Некорректный путь: " + ex.Message);
        }

        if (Directory.Exists(fullSnapshot))
        {
            return SaveFailure(fullSnapshot, "Укажите файл архива профиля (.zip), а не каталог.");
        }

        var timestamp = now ?? DateTimeOffset.Now;
        var warnings = new List<string>();
        try
        {
            var fileExists = File.Exists(fullSnapshot);
            ConfiguratorProfileManifest? existing = null;
            if (fileExists)
            {
                if (!overwriteExisting)
                {
                    return SaveFailure(
                        fullSnapshot,
                        "В выбранном файле уже есть сохранённый профиль конфигуратора. Обновите его или выберите другой файл.");
                }

                var existingRead = ReadArchive(fullSnapshot);
                existing = existingRead.Ok ? existingRead.Manifest : null;
            }

            if (!Directory.Exists(fullSource))
            {
                return SaveFailure(fullSnapshot, $"Каталог общих профилей конфигуратора 1С не найден: {fullSource}");
            }

            var sourceFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in Directory.EnumerateFiles(fullSource))
            {
                var fileName = Path.GetFileName(path);
                if (IsCommonProfileFileName(fileName))
                {
                    sourceFiles[fileName] = path;
                }
            }

            var profilePayload = new List<(string Name, byte[] Bytes)>();
            foreach (var expected in CommonProfileFileNames)
            {
                if (!sourceFiles.TryGetValue(expected, out var sourcePath))
                {
                    continue;
                }

                var bytes = await File.ReadAllBytesAsync(sourcePath, cancellationToken).ConfigureAwait(false);
                if (bytes.Length > MaxProfileFileBytes)
                {
                    return SaveFailure(fullSnapshot, $"Файл профиля «{Path.GetFileName(sourcePath)}» слишком большой для снимка.");
                }

                profilePayload.Add((Path.GetFileName(sourcePath), bytes));
            }

            if (profilePayload.Count == 0)
            {
                return SaveFailure(
                    fullSnapshot,
                    $"Не найдены общие профили конфигуратора 1С ({string.Join(", ", CommonProfileFileNames)}) в каталоге: {fullSource}");
            }

            var templatePayload = new List<(ConfiguratorProfileTemplate Entry, byte[] Bytes)>();
            var cmnBytes = profilePayload
                .Where(p => p.Name.Equals("1cv8cmn.pfl", StringComparison.OrdinalIgnoreCase))
                .Select(p => p.Bytes)
                .FirstOrDefault();
            if (cmnBytes is not null)
            {
                var cmnText = TextFileCodec.Decode(cmnBytes).Text;
                var usedTemplateNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var url in ExtractTemplateUrls(cmnText))
                {
                    if (!seenUrls.Add(url))
                    {
                        continue;
                    }

                    var templatePath = TryPathFromFileUrl(url);
                    if (templatePath is null)
                    {
                        warnings.Add($"Некорректная ссылка на шаблон текста: {url}");
                        continue;
                    }

                    if (!File.Exists(templatePath))
                    {
                        warnings.Add($"Файл шаблона текста не найден и не включён в профиль: {templatePath}");
                        continue;
                    }

                    if (templatePayload.Count >= MaxTemplates)
                    {
                        warnings.Add($"В профиль включены не все шаблоны: максимум {MaxTemplates.ToString(CultureInfo.InvariantCulture)}.");
                        break;
                    }

                    byte[] bytes;
                    try
                    {
                        if (new FileInfo(templatePath).Length > MaxTemplateFileBytes)
                        {
                            warnings.Add($"Файл шаблона текста слишком большой и не включён в профиль: {templatePath}");
                            continue;
                        }

                        bytes = await File.ReadAllBytesAsync(templatePath, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        warnings.Add($"Не удалось прочитать файл шаблона текста {templatePath}: {ex.Message}");
                        continue;
                    }

                    var storedName = MakeUniqueTemplateName(Path.GetFileName(templatePath), usedTemplateNames);
                    templatePayload.Add((
                        new ConfiguratorProfileTemplate
                        {
                            OriginalPath = templatePath,
                            SourceUrl = url,
                            StoredPath = TemplatesFolderName + "/" + storedName,
                            Sha256 = Sha256Hex(bytes),
                            Size = bytes.Length,
                        },
                        bytes));
                }
            }

            var manifest = new ConfiguratorProfileManifest
            {
                Format = FormatName,
                Version = CurrentVersion,
                Id = existing is not null && Guid.TryParse(existing.Id, out _)
                    ? existing.Id
                    : Guid.NewGuid().ToString("D"),
                Name = !string.IsNullOrWhiteSpace(name)
                    ? name.Trim()
                    : existing is not null && !string.IsNullOrWhiteSpace(existing.Name)
                        ? existing.Name
                        : DefaultProfileName(fullSnapshot),
                CreatedAt = existing?.CreatedAt ?? timestamp,
                UpdatedAt = timestamp,
                AppVersion = appVersion ?? existing?.AppVersion,
                Files = [.. profilePayload.Select(p => new ConfiguratorProfileFile
                {
                    Name = p.Name,
                    StoredPath = FilesFolderName + "/" + p.Name,
                    Sha256 = Sha256Hex(p.Bytes),
                    Size = p.Bytes.Length,
                })],
                Templates = [.. templatePayload.Select(t => t.Entry)],
            };

            var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, Json.ConfiguratorProfileManifest);
            var totalBytes = (long)manifestBytes.Length
                + profilePayload.Sum(p => (long)p.Bytes.Length)
                + templatePayload.Sum(t => (long)t.Bytes.Length);
            if (totalBytes > MaxArchiveUncompressedBytes)
            {
                return SaveFailure(fullSnapshot, "Профиль конфигуратора слишком большой для архива.");
            }

            byte[] archiveBytes;
            using (var stream = new MemoryStream())
            {
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
                {
                    WriteArchiveEntry(archive, ManifestFileName, manifestBytes);
                    foreach (var template in templatePayload)
                    {
                        WriteArchiveEntry(archive, template.Entry.StoredPath, template.Bytes);
                    }

                    foreach (var file in profilePayload)
                    {
                        WriteArchiveEntry(archive, FilesFolderName + "/" + file.Name, file.Bytes);
                    }
                }

                archiveBytes = stream.ToArray();
            }

            if (archiveBytes.Length > MaxArchiveBytes)
            {
                return SaveFailure(fullSnapshot, "Архив профиля конфигуратора слишком большой.");
            }

            string? previousVersionPath = null;
            if (existing is not null)
            {
                previousVersionPath = MakeHistoryPath(fullSnapshot, timestamp);
            }

            await AtomicFileWriter
                .WriteAllBytesAsync(fullSnapshot, archiveBytes, previousVersionPath, cancellationToken)
                .ConfigureAwait(false);

            if (previousVersionPath is not null)
            {
                PruneHistory(fullSnapshot, warnings);
            }

            return new ConfiguratorProfileSaveResult(
                true, fullSnapshot, null, manifest, fileExists, previousVersionPath, warnings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return SaveFailure(fullSnapshot, "Не удалось сохранить профиль конфигуратора: " + ex.Message);
        }
    }

    /// <summary>
    /// Применить сохранённый профиль к текущему окружению: заменить общие файлы профилей,
    /// скопировать шаблоны в каталог лаунчера и переписать ссылки на них. Текущие файлы перед заменой
    /// сохраняются в <paramref name="backupDirectory"/>.
    /// </summary>
    public static async Task<ConfiguratorProfileApplyResult> ApplyAsync(
        string snapshotPath,
        string profilesDirectory,
        string backupDirectory,
        CancellationToken cancellationToken = default)
    {
        string fullSnapshot;
        string fullTarget;
        string fullBackup;
        try
        {
            fullSnapshot = Path.GetFullPath(snapshotPath);
            fullTarget = Path.GetFullPath(profilesDirectory);
            fullBackup = Path.GetFullPath(backupDirectory);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return ApplyFailure("Некорректный путь: " + ex.Message);
        }

        ApplyDataResult loaded;
        if (File.Exists(fullSnapshot))
        {
            loaded = LoadArchiveForApply(fullSnapshot);
        }
        else if (Directory.Exists(fullSnapshot))
        {
            loaded = await LoadLegacyForApplyAsync(fullSnapshot, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            return ApplyFailure($"Сохранённый профиль конфигуратора не найден: {fullSnapshot}");
        }

        if (loaded.Data is null)
        {
            return ApplyFailure(loaded.Error!);
        }

        var manifest = loaded.Data.Manifest;
        var filePayload = loaded.Data.Files;
        var templatePayload = loaded.Data.Templates;
        try
        {
            var appliedTemplates = new List<string>();
            if (templatePayload.Count > 0)
            {
                var templatesDirectory = Path.Combine(fullTarget, TemplatesInstallFolderName, manifest.Id);
                var replacements = new List<(string OldUrl, string NewUrl)>();
                foreach (var (template, bytes) in templatePayload)
                {
                    var fileName = Path.GetFileName(template.StoredPath.Replace('\\', '/'));
                    var targetPath = Path.Combine(templatesDirectory, fileName);
                    await AtomicFileWriter.WriteAllBytesAsync(targetPath, bytes, null, cancellationToken).ConfigureAwait(false);
                    appliedTemplates.Add(targetPath);
                    replacements.Add((template.SourceUrl, BuildFileUrl(template.SourceUrl, targetPath)));
                }

                var cmnIndex = filePayload.FindIndex(f => f.Name.Equals("1cv8cmn.pfl", StringComparison.OrdinalIgnoreCase));
                if (cmnIndex >= 0)
                {
                    var decoded = TextFileCodec.Decode(filePayload[cmnIndex].Bytes);
                    var text = decoded.Text;
                    var changed = false;
                    foreach (var (oldUrl, newUrl) in replacements.OrderByDescending(r => r.OldUrl.Length))
                    {
                        if (!text.Contains(oldUrl, StringComparison.Ordinal))
                        {
                            continue;
                        }

                        text = text.Replace(oldUrl, newUrl, StringComparison.Ordinal);
                        changed = true;
                    }

                    if (changed)
                    {
                        filePayload[cmnIndex] = (filePayload[cmnIndex].Name, TextFileCodec.Encode(text, decoded.Format));
                    }
                }
            }

            string? backupPath = null;
            var existingTargets = filePayload
                .Select(f => (f.Name, Path: Path.Combine(fullTarget, f.Name)))
                .Where(f => File.Exists(f.Path))
                .ToList();
            if (existingTargets.Count > 0)
            {
                backupPath = UniqueDirectory(fullBackup);
                Directory.CreateDirectory(backupPath);
                foreach (var (name, path) in existingTargets)
                {
                    File.Copy(path, Path.Combine(backupPath, name), overwrite: false);
                }
            }

            Directory.CreateDirectory(fullTarget);
            var written = new List<(string TargetPath, string? BackupFile)>();
            try
            {
                foreach (var (name, bytes) in filePayload)
                {
                    var targetPath = Path.Combine(fullTarget, name);
                    string? backupFile = null;
                    if (backupPath is not null && existingTargets.Any(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    {
                        backupFile = Path.Combine(backupPath, name);
                    }

                    await AtomicFileWriter.WriteAllBytesAsync(targetPath, bytes, null, cancellationToken).ConfigureAwait(false);
                    written.Add((targetPath, backupFile));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                foreach (var (targetPath, backupFile) in written)
                {
                    try
                    {
                        if (backupFile is not null && File.Exists(backupFile))
                        {
                            File.Copy(backupFile, targetPath, overwrite: true);
                        }
                        else if (File.Exists(targetPath))
                        {
                            File.Delete(targetPath);
                        }
                    }
                    catch (Exception restoreError) when (restoreError is IOException or UnauthorizedAccessException)
                    {
                        // Откат — по возможности; исходная ошибка важнее.
                    }
                }

                throw;
            }

            return new ConfiguratorProfileApplyResult(
                true,
                null,
                backupPath,
                manifest,
                [.. filePayload.Select(f => Path.Combine(fullTarget, f.Name))],
                appliedTemplates);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return ApplyFailure("Не удалось применить профиль конфигуратора: " + ex.Message);
        }
    }

    private static ConfiguratorProfileSaveResult SaveFailure(string snapshotPath, string error) =>
        new(false, snapshotPath, error, null, false, null, []);

    private static ConfiguratorProfileApplyResult ApplyFailure(string error) =>
        new(false, error, null, null, [], []);

    private sealed record ApplyData(
        ConfiguratorProfileManifest Manifest,
        List<(string Name, byte[] Bytes)> Files,
        List<(ConfiguratorProfileTemplate Entry, byte[] Bytes)> Templates);

    private sealed record ApplyDataResult(ApplyData? Data, string? Error)
    {
        public static ApplyDataResult Fail(string error) => new(null, error);

        public static ApplyDataResult Success(ApplyData data) => new(data, null);
    }

    private static ConfiguratorProfileReadResult ReadArchive(string fullPath)
    {
        try
        {
            var info = new FileInfo(fullPath);
            if (!info.Exists)
            {
                return ConfiguratorProfileReadResult.Fail($"Сохранённый профиль конфигуратора не найден: {fullPath}");
            }

            if (info.Length > MaxArchiveBytes)
            {
                return ConfiguratorProfileReadResult.Fail("Архив профиля конфигуратора слишком большой.");
            }

            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            var error = ValidateArchive(archive, out _, out var manifest);
            return error is null
                ? ConfiguratorProfileReadResult.Success(manifest!)
                : ConfiguratorProfileReadResult.Fail(error);
        }
        catch (InvalidDataException ex)
        {
            return ConfiguratorProfileReadResult.Fail(
                "Файл не похож на архив профиля конфигуратора: " + ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ConfiguratorProfileReadResult.Fail("Не удалось прочитать архив профиля: " + ex.Message);
        }
    }

    private static ConfiguratorProfileReadResult ReadLegacy(string fullSnapshot)
    {
        var manifestPath = Path.Combine(fullSnapshot, ManifestFileName);
        if (!File.Exists(manifestPath))
        {
            return ConfiguratorProfileReadResult.Fail(
                "В выбранном каталоге нет сохранённого профиля конфигуратора 1С (не найден manifest.json).");
        }

        byte[] bytes;
        try
        {
            if (new FileInfo(manifestPath).Length > MaxManifestBytes)
            {
                return ConfiguratorProfileReadResult.Fail("Манифест профиля конфигуратора слишком большой.");
            }

            bytes = File.ReadAllBytes(manifestPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ConfiguratorProfileReadResult.Fail("Не удалось прочитать манифест профиля: " + ex.Message);
        }

        ConfiguratorProfileManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize(bytes, Json.ConfiguratorProfileManifest);
        }
        catch (JsonException ex)
        {
            return ConfiguratorProfileReadResult.Fail("Манифест профиля повреждён: " + ex.Message);
        }

        var error = ValidateManifest(manifest, LegacyVersion);
        return error is null
            ? ConfiguratorProfileReadResult.Success(manifest!)
            : ConfiguratorProfileReadResult.Fail(error);
    }

    private static string? ValidateArchive(
        ZipArchive archive,
        out Dictionary<string, ZipArchiveEntry> entries,
        out ConfiguratorProfileManifest? manifest)
    {
        manifest = null;
        var collectError = CollectArchiveEntries(archive, out entries);
        if (collectError is not null)
        {
            return collectError;
        }

        if (!entries.TryGetValue(ManifestFileName, out var manifestEntry))
        {
            return "В архиве профиля нет manifest.json.";
        }

        var manifestBytes = ReadEntryLimited(manifestEntry, MaxManifestBytes);
        if (manifestBytes is null)
        {
            return "Манифест профиля конфигуратора слишком большой.";
        }

        try
        {
            manifest = JsonSerializer.Deserialize(manifestBytes, Json.ConfiguratorProfileManifest);
        }
        catch (JsonException ex)
        {
            return "Манифест профиля повреждён: " + ex.Message;
        }

        var validationError = ValidateManifest(manifest, CurrentVersion);
        if (validationError is not null)
        {
            return validationError;
        }

        var declared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in manifest!.Files)
        {
            if (!entries.TryGetValue(file.StoredPath, out var entry))
            {
                return $"В архиве профиля отсутствует файл «{file.Name}» ({file.StoredPath}).";
            }

            if (entry.Length != file.Size)
            {
                return $"Размер файла «{file.Name}» в архиве не совпадает с манифестом.";
            }

            declared.Add(file.StoredPath);
        }

        foreach (var template in manifest.Templates)
        {
            if (!entries.TryGetValue(template.StoredPath, out var entry))
            {
                return $"В архиве профиля отсутствует файл шаблона «{Path.GetFileName(template.StoredPath)}».";
            }

            if (entry.Length != template.Size)
            {
                return $"Размер файла шаблона «{Path.GetFileName(template.StoredPath)}» в архиве не совпадает с манифестом.";
            }

            if (!declared.Add(template.StoredPath))
            {
                return "Манифест профиля содержит повторяющийся путь шаблона.";
            }
        }

        if (entries.Keys.Any(path => path != ManifestFileName && !declared.Contains(path)))
        {
            return "В архиве профиля есть файлы, которых нет в манифесте.";
        }

        return null;
    }

    private static string? CollectArchiveEntries(ZipArchive archive, out Dictionary<string, ZipArchiveEntry> entries)
    {
        entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        if (archive.Entries.Count > MaxArchiveEntries)
        {
            return "В архиве профиля слишком много файлов.";
        }

        long total = 0;
        foreach (var entry in archive.Entries)
        {
            if (!IsSafeArchiveEntryPath(entry.FullName))
            {
                return "В архиве профиля недопустимый путь файла.";
            }

            if (!entries.TryAdd(entry.FullName, entry))
            {
                return "В архиве профиля повторяющийся путь файла.";
            }

            total += entry.Length;
            if (total > MaxArchiveUncompressedBytes)
            {
                return "Содержимое архива профиля слишком большое.";
            }
        }

        return null;
    }

    private static string? ValidateManifest(ConfiguratorProfileManifest? manifest, int expectedVersion)
    {
        if (manifest is null)
        {
            return "Манифест профиля пуст или повреждён.";
        }

        if (!string.Equals(manifest.Format, FormatName, StringComparison.Ordinal))
        {
            return "Файл не является манифестом профиля конфигуратора 1С.";
        }

        if (manifest.Version != expectedVersion)
        {
            return $"Неподдерживаемая версия профиля конфигуратора: {manifest.Version.ToString(CultureInfo.InvariantCulture)}. Ожидается {expectedVersion.ToString(CultureInfo.InvariantCulture)}.";
        }

        if (!Guid.TryParse(manifest.Id, out _))
        {
            return "Манифест профиля повреждён: некорректный идентификатор профиля.";
        }

        if (manifest.Files is null || manifest.Files.Count == 0)
        {
            return "В профиле нет файлов общих настроек конфигуратора.";
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in manifest.Files)
        {
            if (file is null || !IsCommonProfileFileName(file.Name) || !names.Add(file.Name))
            {
                return "Манифест профиля содержит недопустимое или повторяющееся имя файла настроек.";
            }

            if (!IsSafeStoredPath(file.StoredPath, FilesFolderName))
            {
                return $"Манифест профиля содержит недопустимый путь файла «{file.Name}».";
            }

            if (!HasValidSizeAndHash(file.Size, file.Sha256))
            {
                return $"Манифест профиля содержит некорректные размер или SHA-256 файла «{file.Name}».";
            }

            if (file.Size > MaxProfileFileBytes)
            {
                return $"Файл «{file.Name}» слишком большой для профиля.";
            }
        }

        if (manifest.Templates is null)
        {
            return "Манифест профиля повреждён: не указан список шаблонов.";
        }

        if (manifest.Templates.Count > MaxTemplates)
        {
            return $"В профиле слишком много шаблонов: максимум {MaxTemplates.ToString(CultureInfo.InvariantCulture)}.";
        }

        var storedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var template in manifest.Templates)
        {
            if (template is null
                || string.IsNullOrWhiteSpace(template.OriginalPath)
                || string.IsNullOrWhiteSpace(template.SourceUrl)
                || !IsSafeStoredPath(template.StoredPath, TemplatesFolderName)
                || !HasValidSizeAndHash(template.Size, template.Sha256))
            {
                return "Манифест профиля содержит некорректное описание шаблона текста.";
            }

            if (template.Size > MaxTemplateFileBytes)
            {
                return "Файл шаблона текста слишком большой для профиля.";
            }

            if (!storedPaths.Add(template.StoredPath))
            {
                return "Манифест профиля содержит повторяющийся путь шаблона.";
            }
        }

        return null;
    }

    private static ApplyDataResult LoadArchiveForApply(string fullPath)
    {
        try
        {
            var info = new FileInfo(fullPath);
            if (!info.Exists)
            {
                return ApplyDataResult.Fail($"Сохранённый профиль конфигуратора не найден: {fullPath}");
            }

            if (info.Length > MaxArchiveBytes)
            {
                return ApplyDataResult.Fail("Архив профиля конфигуратора слишком большой.");
            }

            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            var error = ValidateArchive(archive, out var entries, out var manifest);
            if (error is not null)
            {
                return ApplyDataResult.Fail(error);
            }

            var filePayload = new List<(string Name, byte[] Bytes)>();
            foreach (var file in manifest!.Files)
            {
                var bytes = ReadEntryLimited(entries[file.StoredPath], MaxProfileFileBytes);
                if (bytes is null)
                {
                    return ApplyDataResult.Fail($"Файл «{file.Name}» в сохранённом профиле слишком большой.");
                }

                if (!MatchesSizeAndHash(bytes, file.Size, file.Sha256))
                {
                    return ApplyDataResult.Fail(
                        $"Файл «{file.Name}» в сохранённом профиле повреждён: размер или контрольная сумма не совпадают.");
                }

                filePayload.Add((file.Name, bytes));
            }

            var templatePayload = new List<(ConfiguratorProfileTemplate Entry, byte[] Bytes)>();
            foreach (var template in manifest.Templates)
            {
                var bytes = ReadEntryLimited(entries[template.StoredPath], MaxTemplateFileBytes);
                if (bytes is null)
                {
                    return ApplyDataResult.Fail(
                        $"Файл шаблона «{Path.GetFileName(template.StoredPath)}» в сохранённом профиле слишком большой.");
                }

                if (!MatchesSizeAndHash(bytes, template.Size, template.Sha256))
                {
                    return ApplyDataResult.Fail(
                        $"Файл шаблона «{Path.GetFileName(template.StoredPath)}» в сохранённом профиле повреждён: размер или контрольная сумма не совпадают.");
                }

                templatePayload.Add((template, bytes));
            }

            return ApplyDataResult.Success(new ApplyData(manifest, filePayload, templatePayload));
        }
        catch (InvalidDataException ex)
        {
            return ApplyDataResult.Fail("Файл не похож на архив профиля конфигуратора: " + ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ApplyDataResult.Fail("Не удалось прочитать сохранённый профиль: " + ex.Message);
        }
    }

    private static async Task<ApplyDataResult> LoadLegacyForApplyAsync(
        string fullSnapshot,
        CancellationToken cancellationToken)
    {
        var read = ReadLegacy(fullSnapshot);
        if (!read.Ok)
        {
            return ApplyDataResult.Fail(read.Error!);
        }

        var manifest = read.Manifest!;
        try
        {
            var filePayload = new List<(string Name, byte[] Bytes)>();
            foreach (var file in manifest.Files)
            {
                var path = ResolveSnapshotPath(fullSnapshot, file.StoredPath);
                if (path is null)
                {
                    return ApplyDataResult.Fail($"Манифест профиля содержит недопустимый путь файла «{file.Name}».");
                }

                if (!File.Exists(path))
                {
                    return ApplyDataResult.Fail(
                        $"В сохранённом профиле отсутствует файл «{file.Name}» ({file.StoredPath}).");
                }

                if (new FileInfo(path).Length > MaxProfileFileBytes)
                {
                    return ApplyDataResult.Fail($"Файл «{file.Name}» в сохранённом профиле слишком большой.");
                }

                var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
                if (!MatchesSizeAndHash(bytes, file.Size, file.Sha256))
                {
                    return ApplyDataResult.Fail(
                        $"Файл «{file.Name}» в сохранённом профиле повреждён: размер или контрольная сумма не совпадают.");
                }

                filePayload.Add((file.Name, bytes));
            }

            var templatePayload = new List<(ConfiguratorProfileTemplate Entry, byte[] Bytes)>();
            foreach (var template in manifest.Templates)
            {
                var path = ResolveSnapshotPath(fullSnapshot, template.StoredPath);
                if (path is null)
                {
                    return ApplyDataResult.Fail("Манифест профиля содержит недопустимый путь шаблона текста.");
                }

                if (!File.Exists(path))
                {
                    return ApplyDataResult.Fail(
                        $"В сохранённом профиле отсутствует файл шаблона «{Path.GetFileName(template.StoredPath)}».");
                }

                if (new FileInfo(path).Length > MaxTemplateFileBytes)
                {
                    return ApplyDataResult.Fail(
                        $"Файл шаблона «{Path.GetFileName(template.StoredPath)}» в сохранённом профиле слишком большой.");
                }

                var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
                if (!MatchesSizeAndHash(bytes, template.Size, template.Sha256))
                {
                    return ApplyDataResult.Fail(
                        $"Файл шаблона «{Path.GetFileName(template.StoredPath)}» в сохранённом профиле повреждён: размер или контрольная сумма не совпадают.");
                }

                templatePayload.Add((template, bytes));
            }

            return ApplyDataResult.Success(new ApplyData(manifest, filePayload, templatePayload));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ApplyDataResult.Fail("Не удалось прочитать сохранённый профиль: " + ex.Message);
        }
    }

    private static void WriteArchiveEntry(ZipArchive archive, string path, byte[] bytes)
    {
        var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        using var stream = entry.Open();
        stream.Write(bytes);
    }

    private static byte[]? ReadEntryLimited(ZipArchiveEntry entry, int maxBytes)
    {
        if (entry.Length > maxBytes)
        {
            return null;
        }

        using var stream = entry.Open();
        using var memory = new MemoryStream((int)Math.Min(entry.Length, maxBytes));
        var buffer = new byte[81920];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (memory.Length + read > maxBytes)
            {
                return null;
            }

            memory.Write(buffer, 0, read);
        }

        return memory.ToArray();
    }

    private static bool IsSafeArchiveEntryPath(string? path)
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

    private static string MakeHistoryPath(string archivePath, DateTimeOffset timestamp)
    {
        var directory = Path.GetDirectoryName(archivePath) ?? string.Empty;
        var stem = Path.GetFileNameWithoutExtension(archivePath);
        var extension = Path.GetExtension(archivePath);
        if (string.IsNullOrEmpty(extension))
        {
            extension = ArchiveExtension;
        }

        var stamp = timestamp.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        var path = Path.Combine(directory, stem + HistoryFileMarker + stamp + extension);
        var index = 2;
        while (File.Exists(path))
        {
            path = Path.Combine(directory, $"{stem}{HistoryFileMarker}{stamp}-{index++}{extension}");
        }

        return path;
    }

    private static void PruneHistory(string archivePath, List<string> warnings)
    {
        try
        {
            var directory = Path.GetDirectoryName(archivePath);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                return;
            }

            var stem = Path.GetFileNameWithoutExtension(archivePath);
            var extension = Path.GetExtension(archivePath);
            if (string.IsNullOrEmpty(extension))
            {
                extension = ArchiveExtension;
            }

            var prefix = stem + HistoryFileMarker;
            var history = Directory.EnumerateFiles(directory)
                .Where(path => string.Equals(Path.GetExtension(path), extension, StringComparison.OrdinalIgnoreCase))
                .Where(path => Path.GetFileName(path).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(path => File.GetLastWriteTimeUtc(path))
                .ThenByDescending(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (var old in history.Skip(MaxHistoryFiles))
            {
                try
                {
                    File.Delete(old);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    warnings.Add($"Не удалось удалить старую версию профиля {old}: {ex.Message}");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warnings.Add("Не удалось удалить старые версии профиля: " + ex.Message);
        }
    }

    private static string UniqueDirectory(string path)
    {
        var candidate = path;
        var index = 2;
        while (File.Exists(candidate) || (Directory.Exists(candidate) && Directory.EnumerateFileSystemEntries(candidate).Any()))
        {
            candidate = $"{path}-{index++}";
        }

        return candidate;
    }

    private static bool IsCommonProfileFileName(string name) =>
        CommonProfileFileNames.Contains(name, StringComparer.OrdinalIgnoreCase)
        && string.Equals(name, Path.GetFileName(name), StringComparison.Ordinal);

    private static bool IsSafeStoredPath(string path, string folder)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var normalized = path.Replace('\\', '/');
        if (!normalized.StartsWith(folder + "/", StringComparison.Ordinal) || normalized.Contains(':', StringComparison.Ordinal))
        {
            return false;
        }

        return normalized.Split('/').All(part => part.Length > 0 && part is not ("." or ".."));
    }

    private static bool HasValidSizeAndHash(long size, string? hash) =>
        size >= 0 && hash is { Length: 64 } && hash.All(char.IsAsciiHexDigit);

    private static bool MatchesSizeAndHash(byte[] bytes, long size, string hash) =>
        bytes.Length == size && string.Equals(Sha256Hex(bytes), hash, StringComparison.OrdinalIgnoreCase);

    private static string Sha256Hex(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static string? ResolveSnapshotPath(string snapshotRoot, string storedPath)
    {
        if (!IsSafeStoredPath(storedPath, storedPath.StartsWith(FilesFolderName + "/", StringComparison.Ordinal) ? FilesFolderName : TemplatesFolderName))
        {
            return null;
        }

        var combined = Path.GetFullPath(Path.Combine(snapshotRoot, storedPath.Replace('/', Path.DirectorySeparatorChar)));
        var rootWithSeparator = snapshotRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return combined.StartsWith(rootWithSeparator, comparison) ? combined : null;
    }

    private static string DefaultProfileName(string fullSnapshot)
    {
        var name = Path.GetFileNameWithoutExtension(fullSnapshot);
        return string.IsNullOrWhiteSpace(name) ? "Профиль конфигуратора" : name;
    }

    private static string MakeUniqueTemplateName(string originalName, HashSet<string> usedNames)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string([.. originalName.Select(c => invalid.Contains(c) ? '_' : c)]).Trim();
        if (safe.Length == 0)
        {
            safe = "template.st";
        }

        if (safe.Length > 100)
        {
            var extension = Path.GetExtension(safe);
            safe = safe[..(100 - extension.Length)] + extension;
        }

        var candidate = safe;
        var index = 2;
        while (!usedNames.Add(candidate))
        {
            var extension = Path.GetExtension(safe);
            var stem = Path.GetFileNameWithoutExtension(safe);
            candidate = $"{stem}-{index++}{extension}";
        }

        return candidate;
    }

    private static string BuildFileUrl(string originalUrl, string newPath)
    {
        var normalized = newPath.Replace('\\', '/');
        if (normalized.StartsWith("//", StringComparison.Ordinal))
        {
            return "file://" + normalized.TrimStart('/');
        }

        if (normalized.StartsWith('/'))
        {
            return "file:///" + normalized.TrimStart('/');
        }

        var prefix = originalUrl.StartsWith("file:///", StringComparison.OrdinalIgnoreCase) ? "file:///" : "file://";
        return prefix + normalized.TrimStart('/');
    }

    private static string? TryPathFromFileUrl(string url)
    {
        if (!url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var rest = url["file://".Length..];
        string path;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                rest = rest.TrimStart('/');
                rest = Uri.UnescapeDataString(rest);
                if (rest.Length >= 2 && char.IsAsciiLetter(rest[0]) && rest[1] == ':')
                {
                    path = rest.Replace('/', '\\');
                }
                else
                {
                    path = "\\\\" + rest.Replace('/', '\\').TrimStart('\\');
                }
            }
            else
            {
                path = Uri.UnescapeDataString(rest.StartsWith('/') ? rest : "/" + rest);
            }
        }
        catch (UriFormatException)
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>Ссылки <c>file://</c> на шаблоны текста из раздела <c>TxtEdt</c> файла 1cv8cmn.pfl.</summary>
    private static List<string> ExtractTemplateUrls(string text)
    {
        var urls = new List<string>();
        var search = 0;
        const string key = "\"TxtEdt\"";
        while (search < text.Length)
        {
            var index = text.IndexOf(key, search, StringComparison.Ordinal);
            if (index < 0)
            {
                break;
            }

            var pos = index + key.Length;
            var comma = ReadToken(text, ref pos);
            var open = comma.Kind == ProfileTokenKind.Comma ? ReadToken(text, ref pos) : comma;
            if (comma.Kind != ProfileTokenKind.Comma || open.Kind != ProfileTokenKind.OpenBrace)
            {
                search = index + 1;
                continue;
            }

            ParseTxtEdtProperties(text, ref pos, urls);
            search = Math.Max(pos, index + 1);
        }

        return urls;
    }

    private static void ParseTxtEdtProperties(string text, ref int pos, List<string> urls)
    {
        while (pos < text.Length)
        {
            var token = ReadToken(text, ref pos);
            if (token.Kind is ProfileTokenKind.End or ProfileTokenKind.CloseBrace)
            {
                return;
            }

            if (token.Kind == ProfileTokenKind.Comma)
            {
                continue;
            }

            if (token.Kind == ProfileTokenKind.OpenBrace)
            {
                SkipObject(text, ref pos);
                continue;
            }

            if (token.Kind != ProfileTokenKind.String)
            {
                return;
            }

            var separator = ReadToken(text, ref pos);
            if (separator.Kind == ProfileTokenKind.CloseBrace)
            {
                return;
            }

            if (separator.Kind != ProfileTokenKind.Comma)
            {
                continue;
            }

            var value = ReadToken(text, ref pos);
            if (value.Kind == ProfileTokenKind.OpenBrace)
            {
                var direct = new List<ProfileToken>(4);
                var depth = 1;
                while (pos < text.Length && depth > 0)
                {
                    var current = ReadToken(text, ref pos);
                    if (current.Kind == ProfileTokenKind.End)
                    {
                        return;
                    }

                    if (current.Kind == ProfileTokenKind.OpenBrace)
                    {
                        depth++;
                        continue;
                    }

                    if (current.Kind == ProfileTokenKind.CloseBrace)
                    {
                        depth--;
                        continue;
                    }

                    if (depth == 1 && direct.Count < 4)
                    {
                        direct.Add(current);
                    }
                }

                if (direct.Count >= 3
                    && direct[0].Kind == ProfileTokenKind.String
                    && string.Equals(direct[0].Text, "S", StringComparison.Ordinal)
                    && direct[1].Kind == ProfileTokenKind.Comma
                    && direct[2].Kind == ProfileTokenKind.String
                    && direct[2].Text is { } valueText
                    && valueText.Contains("file://", StringComparison.OrdinalIgnoreCase))
                {
                    AddFileUrls(valueText, urls);
                }
            }
            else if (value.Kind == ProfileTokenKind.End)
            {
                return;
            }
        }
    }

    private static void AddFileUrls(string text, List<string> urls)
    {
        var index = 0;
        while (index < text.Length)
        {
            var start = text.IndexOf("file://", index, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
            {
                break;
            }

            var end = start + "file://".Length;
            while (end < text.Length && text[end] is not ('"' or '\r' or '\n'))
            {
                end++;
            }

            var url = text[start..end].TrimEnd();
            if (url.Length > "file://".Length && url != "file://")
            {
                urls.Add(url);
            }

            index = end;
        }
    }

    private static void SkipObject(string text, ref int pos)
    {
        var depth = 1;
        while (pos < text.Length && depth > 0)
        {
            var token = ReadToken(text, ref pos);
            if (token.Kind == ProfileTokenKind.OpenBrace)
            {
                depth++;
            }
            else if (token.Kind == ProfileTokenKind.CloseBrace)
            {
                depth--;
            }
            else if (token.Kind == ProfileTokenKind.End)
            {
                return;
            }
        }
    }

    private static ProfileToken ReadToken(string text, ref int pos)
    {
        while (pos < text.Length && (char.IsWhiteSpace(text[pos]) || text[pos] == '\uFEFF'))
        {
            pos++;
        }

        if (pos >= text.Length)
        {
            return new ProfileToken(ProfileTokenKind.End, pos, pos, null);
        }

        var start = pos;
        switch (text[pos])
        {
            case '{':
                pos++;
                return new ProfileToken(ProfileTokenKind.OpenBrace, start, pos, null);
            case '}':
                pos++;
                return new ProfileToken(ProfileTokenKind.CloseBrace, start, pos, null);
            case ',':
                pos++;
                return new ProfileToken(ProfileTokenKind.Comma, start, pos, null);
            case '"':
                pos++;
                var contentStart = pos;
                var hasEscape = false;
                while (pos < text.Length)
                {
                    if (text[pos] == '"')
                    {
                        if (pos + 1 < text.Length && text[pos + 1] == '"')
                        {
                            hasEscape = true;
                            pos += 2;
                            continue;
                        }

                        break;
                    }

                    pos++;
                }

                var content = text[contentStart..pos];
                if (hasEscape)
                {
                    content = content.Replace("\"\"", "\"", StringComparison.Ordinal);
                }

                if (pos < text.Length)
                {
                    pos++;
                }

                return new ProfileToken(ProfileTokenKind.String, start, pos, content);
            default:
                while (pos < text.Length)
                {
                    var c = text[pos];
                    if (char.IsWhiteSpace(c) || c is '{' or '}' or ',' or '"')
                    {
                        break;
                    }

                    pos++;
                }

                return new ProfileToken(ProfileTokenKind.Bare, start, pos, text[start..pos]);
        }
    }

    private enum ProfileTokenKind
    {
        End,
        OpenBrace,
        CloseBrace,
        Comma,
        String,
        Bare,
    }

    private readonly record struct ProfileToken(ProfileTokenKind Kind, int Start, int End, string? Text);
}

// Генератор кода System.Text.Json: без отражения, совместимо с AOT и обрезкой.
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(ConfiguratorProfileManifest))]
internal sealed partial class ConfiguratorProfileJsonContext : JsonSerializerContext;
