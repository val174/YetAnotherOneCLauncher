using System.Globalization;
using Microsoft.Extensions.Logging;
using YetAnotherOneCLauncher.Core.IO;
using YetAnotherOneCLauncher.Core.Parsing;
using YetAnotherOneCLauncher.Core.Text;

namespace YetAnotherOneCLauncher.Core.Debugging;

/// <summary>Параметры изменения профиля отладки.</summary>
public sealed record DebuggerProfileEditOptions
{
    /// <summary>Только показать изменение, не записывать файл и не создавать резервную копию.</summary>
    public bool DryRun { get; init; }

    /// <summary>Корень AppData: по умолчанию <c>%APPDATA%</c> (нужен для тестов).</summary>
    public string? AppDataRoot { get; init; }

    /// <summary>Пути к ibases.v8i/ibases.ini для поиска ID по имени базы; по умолчанию берутся файлы в AppData\1C\1cv8.</summary>
    public IReadOnlyList<string>? IbasesPaths { get; init; }

    /// <summary>Журнал: путь, старое и новое значение, резервная копия, результат.</summary>
    public ILogger? Logger { get; init; }
}

/// <summary>Результат изменения типа отладки в 1Cv8.pfl.</summary>
public sealed record DebuggerProfileEditResult(
    bool Success,
    string ProfilePath,
    string? Error,
    string? ParameterName,
    string? OldValue,
    string? NewValue,
    bool Changed,
    bool DryRun,
    string? BackupPath,
    string? Warning)
{
    /// <summary>Будет ли файл изменён (для dry-run — был бы изменён).</summary>
    public bool WouldChange => Success && NewValue is not null
        && (OldValue is null || !string.Equals(OldValue, NewValue, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Точечное редактирование параметра типа отладки в <c>%APPDATA%\1C\1cv8\&lt;GUID&gt;\1Cv8.pfl</c>
/// (Windows, конфигуратор 8.3.22+). Поддерживаются структурированный формат профиля 1С
/// (объект <c>debug</c> с вложенным <c>{"S","http"}</c>) и старый построчный формат <c>[debug]</c>.
/// Пустой или отсутствующий блок <c>debug</c> заполняется целиком настройками отладки.
/// Меняется только строковое значение параметра; остальные байты сохраняются, кодировка, BOM и переводы строк не меняются.
/// На Linux функциональность скрыта: <see cref="IsSupported"/> = <c>false</c>, методы бросают
/// <see cref="PlatformNotSupportedException"/>.
/// </summary>
public static partial class DebuggerProfileEditor
{
    public const string ProfileFileName = "1Cv8.pfl";
    public const string DebugSectionName = "debug";

    private static readonly string[] ParameterNames = ["debuggerType", "debugservertype"];
    private static readonly TimeSpan RecentWriteWindow = TimeSpan.FromSeconds(2);

    /// <summary>Поддерживается ли работа с профилем отладки на текущей ОС (только Windows).</summary>
    public static bool IsSupported => OperatingSystem.IsWindows();

    /// <summary>
    /// Путь к профилю базы по её GUID: <c>%APPDATA%\1C\1cv8\&lt;GUID&gt;\1Cv8.pfl</c>.
    /// </summary>
    /// <param name="infoBaseId">GUID базы из строки <c>ID=</c> списка ibases.</param>
    /// <param name="appDataRoot">Корень AppData; <c>null</c> — обычный <c>%APPDATA%</c>.</param>
    public static string GetProfilePath(Guid infoBaseId, string? appDataRoot = null)
    {
        EnsureWindows();
        var root = ResolveAppDataRoot(appDataRoot);
        return Path.Combine(root, "1C", "1cv8", infoBaseId.ToString("D"), ProfileFileName);
    }

    /// <summary>
    /// Найти GUID базы по имени в ibases.v8i/ibases.ini. По умолчанию ищет в
    /// <c>%APPDATA%\1C\1cv8\ibases.v8i</c> и <c>ibases.ini</c>.
    /// </summary>
    /// <exception cref="InvalidOperationException">База не найдена, файл недоступен или найдено несколько разных ID.</exception>
    public static Guid FindBaseId(string infoBaseName, IEnumerable<string>? ibasesPaths = null, string? appDataRoot = null)
    {
        EnsureWindows();
        ArgumentException.ThrowIfNullOrWhiteSpace(infoBaseName);
        var requested = ibasesPaths?.ToList();
        var useDefaults = requested is null or { Count: 0 };
        if (useDefaults)
        {
            var root = ResolveAppDataRoot(appDataRoot);
            var directory = Path.Combine(root, "1C", "1cv8");
            requested = [Path.Combine(directory, "ibases.v8i"), Path.Combine(directory, "ibases.ini")];
        }

        var matches = new List<(string Path, Guid Id)>();
        foreach (var path in requested!)
        {
            if (!File.Exists(path))
            {
                if (useDefaults)
                {
                    continue;
                }

                throw new InvalidOperationException($"Файл списка баз не найден: {path}");
            }

            V8iDocument document;
            try
            {
                document = V8iDocument.Parse(File.ReadAllBytes(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
            {
                throw new InvalidOperationException($"Не удалось прочитать файл списка баз {path}: {ex.Message}", ex);
            }

            foreach (var section in document.Sections)
            {
                if (!string.Equals(section.Name.Trim(), infoBaseName.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var idText = section.Get("ID");
                if (string.IsNullOrWhiteSpace(idText) || !Guid.TryParse(idText.Trim(), out var id))
                {
                    throw new InvalidOperationException($"У базы «{infoBaseName}» в файле {path} не найден корректный ID.");
                }

                matches.Add((path, id));
            }
        }

        if (matches.Count == 0)
        {
            throw new InvalidOperationException($"База «{infoBaseName}» не найдена в ibases.v8i/ibases.ini.");
        }

        if (matches.Select(m => m.Id).Distinct().Count() > 1)
        {
            var places = string.Join(", ", matches.Select(m => $"{m.Id:D} ({m.Path})"));
            throw new InvalidOperationException($"Найдено несколько баз «{infoBaseName}» с разными ID: {places}.");
        }

        return matches[0].Id;
    }

    /// <summary>
    /// Сменить тип отладки в явно указанном файле 1Cv8.pfl.
    /// </summary>
    /// <param name="profilePath">Путь к 1Cv8.pfl.</param>
    /// <param name="target">Целевое значение: <c>http</c> или <c>tcp</c>.</param>
    /// <param name="options">Dry-run, корень AppData, журнал.</param>
    /// <param name="cancellationToken">Отмена.</param>
    public static async Task<DebuggerProfileEditResult> UpdateDebuggerTypeAsync(
        string profilePath,
        string target,
        DebuggerProfileEditOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        EnsureWindows();
        options ??= new DebuggerProfileEditOptions();
        if (string.IsNullOrWhiteSpace(profilePath))
        {
            return Complete(Failure(string.Empty, null, null, "Не указан путь к файлу 1Cv8.pfl.", options), options.Logger);
        }

        if (!TryNormalizeTarget(target, out var newValue, out var targetError))
        {
            return Complete(Failure(profilePath, null, null, targetError!, options), options.Logger);
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(profilePath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Complete(Failure(profilePath, null, null, $"Некорректный путь к профилю: {ex.Message}", options), options.Logger);
        }

        if (!File.Exists(fullPath))
        {
            return Complete(Failure(fullPath, null, null, $"Файл профиля 1С не найден: {fullPath}", options), options.Logger);
        }

        byte[] originalBytes;
        try
        {
            originalBytes = await File.ReadAllBytesAsync(fullPath, cancellationToken).ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            return Complete(Failure(fullPath, null, null, $"Файл профиля 1С не найден: {fullPath}", options), options.Logger);
        }
        catch (DirectoryNotFoundException)
        {
            return Complete(Failure(fullPath, null, null, $"Каталог профиля 1С не найден: {fullPath}", options), options.Logger);
        }
        catch (UnauthorizedAccessException)
        {
            return Complete(Failure(fullPath, null, null, $"Нет доступа к файлу профиля 1С: {fullPath}", options), options.Logger);
        }
        catch (IOException ex)
        {
            return Complete(Failure(fullPath, null, null, $"Файл профиля 1С недоступен или занят: {fullPath}. Закройте конфигуратор 1С и повторите. ({ex.Message})", options), options.Logger);
        }

        var decoded = TextFileCodec.Decode(originalBytes);
        var text = decoded.Text;
        if (text.Contains('\0'))
        {
            return Complete(Failure(fullPath, null, null, "Файл профиля 1С повреждён или не является текстовым файлом. Файл не изменён.", options), options.Logger);
        }

        var scan = Scan(text);
        if (scan.Error is not null)
        {
            return Complete(Failure(fullPath, null, null, scan.Error + " Файл не изменён.", options), options.Logger);
        }

        if (scan.Matches.Count == 0 && scan.EmptyDebugStart >= 0)
        {
            var emptyWarning = RecentWriteWarning(fullPath);
            if (options.DryRun)
            {
                return Complete(new DebuggerProfileEditResult(
                    true, fullPath, null, "debuggerType", null, newValue, false, true, null, emptyWarning), options.Logger);
            }

            var template = BuildDebugSettingsTemplate(newValue, decoded.Format.NewLine);
            var filledText = string.Concat(
                text.AsSpan(0, scan.EmptyDebugStart), template, text.AsSpan(scan.EmptyDebugEnd));
            return await WriteProfileAsync(
                fullPath, filledText, decoded.Format, "debuggerType", null, newValue, emptyWarning, options, cancellationToken)
                .ConfigureAwait(false);
        }

        if (scan.Matches.Count == 0 && !scan.HasDebugSection)
        {
            var missingWarning = RecentWriteWarning(fullPath);
            if (!TryAddDebugSection(text, newValue, decoded.Format.NewLine, out var filledText, out var addError))
            {
                return Complete(Failure(fullPath, null, null, addError + " Файл не изменён.", options), options.Logger);
            }

            if (options.DryRun)
            {
                return Complete(new DebuggerProfileEditResult(
                    true, fullPath, null, "debuggerType", null, newValue, false, true, null, missingWarning), options.Logger);
            }

            return await WriteProfileAsync(
                fullPath, filledText, decoded.Format, "debuggerType", null, newValue, missingWarning, options, cancellationToken)
                .ConfigureAwait(false);
        }

        if (scan.Matches.Count == 0)
        {
            var message = scan.HasDebugSection
                ? "Параметр debuggerType/debugservertype не найден в разделе debug. Файл не изменён."
                : "Раздел debug не найден. Файл не изменён.";
            return Complete(Failure(fullPath, null, null, message, options), options.Logger);
        }

        if (scan.Matches.Count > 1)
        {
            var places = string.Join(", ", scan.Matches.Select(m => $"строка {m.LineNumber} ({m.Name})"));
            return Complete(Failure(fullPath, null, null, $"Найдено несколько параметров типа отладки: {places}. Файл не изменён.", options), options.Logger);
        }

        var match = scan.Matches[0];
        if (!string.Equals(match.Value, "http", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(match.Value, "tcp", StringComparison.OrdinalIgnoreCase))
        {
            return Complete(Failure(
                fullPath,
                match.Name,
                match.Value,
                $"Текущее значение параметра {match.Name} — «{match.Value}». Поддерживаются только http и tcp. Файл не изменён.",
                options), options.Logger);
        }

        var warning = RecentWriteWarning(fullPath);
        if (string.Equals(match.Value, newValue, StringComparison.OrdinalIgnoreCase))
        {
            return Complete(new DebuggerProfileEditResult(
                true, fullPath, null, match.Name, match.Value, newValue, false, options.DryRun, null, warning), options.Logger);
        }

        if (options.DryRun)
        {
            return Complete(new DebuggerProfileEditResult(
                true, fullPath, null, match.Name, match.Value, newValue, false, true, null, warning), options.Logger);
        }

        var newText = string.Concat(text.AsSpan(0, match.ValueStart), newValue, text.AsSpan(match.ValueEnd));
        return await WriteProfileAsync(
            fullPath, newText, decoded.Format, match.Name, match.Value, newValue, warning, options, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Сменить тип отладки по GUID базы: профиль ищется в AppData.</summary>
    public static Task<DebuggerProfileEditResult> UpdateDebuggerTypeAsync(
        Guid infoBaseId,
        string target,
        DebuggerProfileEditOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        EnsureWindows();
        options ??= new DebuggerProfileEditOptions();
        string path;
        try
        {
            path = GetProfilePath(infoBaseId, options.AppDataRoot);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException)
        {
            return Task.FromResult(Complete(Failure(string.Empty, null, null, ex.Message, options), options.Logger));
        }

        return UpdateDebuggerTypeAsync(path, target, options, cancellationToken);
    }

    /// <summary>
    /// Сменить тип отладки по имени базы: GUID берётся из ibases.v8i/ibases.ini, профиль — из AppData.
    /// </summary>
    public static async Task<DebuggerProfileEditResult> UpdateDebuggerTypeForBaseAsync(
        string infoBaseName,
        string target,
        DebuggerProfileEditOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        EnsureWindows();
        options ??= new DebuggerProfileEditOptions();
        try
        {
            var id = FindBaseId(infoBaseName, options.IbasesPaths, options.AppDataRoot);
            var profilePath = GetProfilePath(id, options.AppDataRoot);
            return await UpdateDebuggerTypeAsync(profilePath, target, options, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            return Complete(Failure(string.Empty, null, null, ex.Message, options), options.Logger);
        }
    }

    private static void EnsureWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Работа с профилем отладки 1С (1Cv8.pfl) поддерживается только в Windows.");
        }
    }

    private static string ResolveAppDataRoot(string? appDataRoot)
    {
        var root = string.IsNullOrWhiteSpace(appDataRoot)
            ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
            : Path.GetFullPath(appDataRoot);
        if (string.IsNullOrWhiteSpace(root))
        {
            throw new InvalidOperationException("Не удалось определить каталог AppData.");
        }

        return root;
    }

    private static bool TryNormalizeTarget(string? target, out string normalized, out string? error)
    {
        normalized = target?.Trim().ToLowerInvariant() ?? string.Empty;
        if (normalized is "http" or "tcp")
        {
            error = null;
            return true;
        }

        error = $"Недопустимое значение типа отладки «{target}». Допустимо: http или tcp.";
        return false;
    }

    private static bool IsParameterName(ReadOnlySpan<char> key) =>
        key.Equals(ParameterNames[0], StringComparison.OrdinalIgnoreCase)
        || key.Equals(ParameterNames[1], StringComparison.OrdinalIgnoreCase);

    private static ScanResult Scan(string text)
    {
        return IsStructuredProfile(text) ? ScanStructured(text) : ScanIni(text);
    }

    private static bool IsStructuredProfile(string text)
    {
        var start = 0;
        while (start < text.Length && (char.IsWhiteSpace(text[start]) || text[start] == '\uFEFF'))
        {
            start++;
        }

        return start < text.Length && text[start] == '{';
    }

    private static ScanResult ScanIni(string text)
    {
        var matches = new List<ParameterMatch>();
        var inDebug = false;
        var hasDebug = false;
        var lineStart = 0;
        var lineNumber = 1;
        while (lineStart <= text.Length)
        {
            var lineEnd = lineStart;
            while (lineEnd < text.Length && text[lineEnd] != '\r' && text[lineEnd] != '\n')
            {
                lineEnd++;
            }

            var line = text.AsSpan(lineStart, lineEnd - lineStart);
            var trimmed = line.Trim();
            if (!trimmed.IsEmpty)
            {
                if (trimmed.StartsWith(";") || trimmed.StartsWith("#") || trimmed.StartsWith("//"))
                {
                    // Комментарий.
                }
                else if (trimmed[0] == '[')
                {
                    if (trimmed.Length < 2 || trimmed[^1] != ']')
                    {
                        return new ScanResult([], false, $"Некорректный заголовок раздела в строке {lineNumber}.");
                    }

                    var section = trimmed[1..^1].Trim();
                    inDebug = section.Equals(DebugSectionName, StringComparison.OrdinalIgnoreCase);
                    hasDebug |= inDebug;
                }
                else if (inDebug)
                {
                    var equals = line.IndexOf('=');
                    if (equals > 0)
                    {
                        var key = line[..equals].Trim();
                        if (IsParameterName(key))
                        {
                            var valueStart = equals + 1;
                            while (valueStart < line.Length && (line[valueStart] == ' ' || line[valueStart] == '\t'))
                            {
                                valueStart++;
                            }

                            var valueEnd = valueStart;
                            while (valueEnd < line.Length && !char.IsWhiteSpace(line[valueEnd]))
                            {
                                valueEnd++;
                            }

                            if (valueEnd == valueStart)
                            {
                                return new ScanResult([], hasDebug, $"Пустое значение параметра «{key.ToString()}» в строке {lineNumber}.");
                            }

                            matches.Add(new ParameterMatch(
                                key.ToString(), line[valueStart..valueEnd].ToString(),
                                lineStart + valueStart, lineStart + valueEnd, lineNumber));
                        }
                    }
                }
            }

            if (lineEnd >= text.Length)
            {
                break;
            }

            lineStart = text[lineEnd] == '\r' && lineEnd + 1 < text.Length && text[lineEnd + 1] == '\n'
                ? lineEnd + 2
                : lineEnd + 1;
            lineNumber++;
        }

        return new ScanResult(matches, hasDebug, null);
    }

    private static ScanResult ScanStructured(string text)
    {
        var matches = new List<ParameterMatch>();
        var hasDebug = false;
        var hasNonEmptyDebug = false;
        var emptyDebugSections = new List<(int Start, int End)>();
        var pos = 0;
        while (pos < text.Length)
        {
            var token = ReadProfileToken(text, ref pos);
            if (token.Kind == ProfileTokenKind.End)
            {
                break;
            }

            if (token.Kind != ProfileTokenKind.String
                || !string.Equals(token.Text, DebugSectionName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var afterName = pos;
            var separator = ReadProfileToken(text, ref pos);
            if (separator.Kind != ProfileTokenKind.Comma)
            {
                pos = afterName;
                continue;
            }

            var valueToken = ReadProfileToken(text, ref pos);
            if (valueToken.Kind != ProfileTokenKind.OpenBrace)
            {
                pos = afterName;
                continue;
            }

            hasDebug = true;
            var valueObjectStart = valueToken.Start;
            var error = ParseDebugSection(text, valueObjectStart, matches, out var endPos, out var hasProperties);
            if (error is not null)
            {
                return new ScanResult([], hasDebug, error);
            }

            if (hasProperties)
            {
                hasNonEmptyDebug = true;
            }
            else
            {
                emptyDebugSections.Add((valueObjectStart, endPos));
            }

            pos = endPos;
        }

        if (matches.Count == 0 && emptyDebugSections.Count > 0)
        {
            if (!hasNonEmptyDebug && emptyDebugSections.Count == 1)
            {
                return new ScanResult(
                    matches, hasDebug, null, emptyDebugSections[0].Start, emptyDebugSections[0].End);
            }

            if (!hasNonEmptyDebug)
            {
                return new ScanResult([], hasDebug, "Найдено несколько пустых разделов debug. Файл не изменён.");
            }
        }

        return new ScanResult(matches, hasDebug, null);
    }

    private static string? ParseDebugSection(
        string text,
        int objectStart,
        List<ParameterMatch> matches,
        out int endPos,
        out bool hasProperties)
    {
        hasProperties = false;
        var pos = objectStart;
        var open = ReadProfileToken(text, ref pos);
        if (open.Kind != ProfileTokenKind.OpenBrace)
        {
            endPos = pos;
            return "Некорректный формат раздела debug.";
        }

        while (pos < text.Length)
        {
            var token = ReadProfileToken(text, ref pos);
            if (token.Kind == ProfileTokenKind.End)
            {
                endPos = pos;
                return "Файл профиля 1С повреждён: раздел debug не закрыт.";
            }

            if (token.Kind == ProfileTokenKind.CloseBrace)
            {
                endPos = pos;
                return null;
            }

            if (token.Kind == ProfileTokenKind.OpenBrace)
            {
                SkipObjectAfterOpen(text, ref pos);
                continue;
            }

            if (token.Kind != ProfileTokenKind.String)
            {
                continue;
            }

            var afterKey = pos;
            var separator = ReadProfileToken(text, ref pos);
            if (separator.Kind == ProfileTokenKind.CloseBrace)
            {
                endPos = pos;
                return null;
            }

            if (separator.Kind != ProfileTokenKind.Comma)
            {
                pos = afterKey;
                continue;
            }

            var value = ReadTaggedValue(text, ref pos);
            if (!string.IsNullOrEmpty(token.Text))
            {
                hasProperties = true;
            }

            if (!IsParameterName(token.Text.AsSpan()))
            {
                continue;
            }

            var lineNumber = LineNumberAt(text, token.Start);
            if (value.IsString)
            {
                matches.Add(new ParameterMatch(
                    token.Text!, value.StringValue ?? string.Empty,
                    value.ContentStart, value.ContentEnd, lineNumber));
                continue;
            }

            if (string.Equals(token.Text, ParameterNames[0], StringComparison.OrdinalIgnoreCase))
            {
                endPos = pos;
                return $"Параметр {token.Text} в разделе debug имеет не строковое значение (строка {lineNumber}).";
            }
        }

        endPos = pos;
        return "Файл профиля 1С повреждён: раздел debug не закрыт.";
    }

    private static TaggedValue ReadTaggedValue(string text, ref int pos)
    {
        var token = ReadProfileToken(text, ref pos);
        if (token.Kind != ProfileTokenKind.OpenBrace)
        {
            return new TaggedValue(false, null, -1, -1);
        }

        var direct = new List<ProfileToken>(3);
        var depth = 1;
        while (pos < text.Length && depth > 0)
        {
            var current = ReadProfileToken(text, ref pos);
            if (current.Kind == ProfileTokenKind.End)
            {
                break;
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

            if (depth == 1 && direct.Count < 3)
            {
                direct.Add(current);
            }
        }

        if (direct.Count == 3
            && direct[0].Kind == ProfileTokenKind.String
            && string.Equals(direct[0].Text, "S", StringComparison.Ordinal)
            && direct[1].Kind == ProfileTokenKind.Comma
            && direct[2].Kind == ProfileTokenKind.String)
        {
            return new TaggedValue(true, direct[2].Text, direct[2].ContentStart, direct[2].ContentEnd);
        }

        return new TaggedValue(false, null, -1, -1);
    }

    private static void SkipObjectAfterOpen(string text, ref int pos)
    {
        var depth = 1;
        while (pos < text.Length && depth > 0)
        {
            var token = ReadProfileToken(text, ref pos);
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

    private static ProfileToken ReadProfileToken(string text, ref int pos)
    {
        while (pos < text.Length && (char.IsWhiteSpace(text[pos]) || text[pos] == '\uFEFF'))
        {
            pos++;
        }

        if (pos >= text.Length)
        {
            return new ProfileToken(ProfileTokenKind.End, pos, pos, -1, -1, null);
        }

        var start = pos;
        switch (text[pos])
        {
            case '{':
                pos++;
                return new ProfileToken(ProfileTokenKind.OpenBrace, start, pos, -1, -1, null);
            case '}':
                pos++;
                return new ProfileToken(ProfileTokenKind.CloseBrace, start, pos, -1, -1, null);
            case ',':
                pos++;
                return new ProfileToken(ProfileTokenKind.Comma, start, pos, -1, -1, null);
            case '"':
                return ReadStringToken(text, ref pos);
        }

        while (pos < text.Length)
        {
            var c = text[pos];
            if (char.IsWhiteSpace(c) || c is '{' or '}' or ',' or '"')
            {
                break;
            }

            pos++;
        }

        return new ProfileToken(ProfileTokenKind.Bare, start, pos, -1, -1, text[start..pos]);
    }

    private static ProfileToken ReadStringToken(string text, ref int pos)
    {
        var start = pos;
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

        var contentEnd = pos;
        var content = text[contentStart..contentEnd];
        if (hasEscape)
        {
            content = content.Replace("\"\"", "\"", StringComparison.Ordinal);
        }

        if (pos < text.Length)
        {
            pos++;
        }

        return new ProfileToken(ProfileTokenKind.String, start, pos, contentStart, contentEnd, content);
    }

    private static int LineNumberAt(string text, int position)
    {
        var line = 1;
        var limit = Math.Min(position, text.Length);
        for (var i = 0; i < limit; i++)
        {
            if (text[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }

    private static string BuildDebugSettingsTemplate(string target, string newLine) =>
        "{\"debuggerType\"," + newLine
        + "{\"S\",\"" + target + "\"},\"debugServerType\"," + newLine
        + "{\"N\",3},\"localDebugServerAddr\"," + newLine
        + "{\"S\",\"\"},\"localDebugServerPortRanges\"," + newLine
        + "{\"S\",\"\"},\"remoteDebugServer\"," + newLine
        + "{\"S\",\"\"},\"remoteDebugServerHistory\"," + newLine
        + "{\"S\",\"\"},\"remoteDebugUseSpecifiedInfobaseAlias\"," + newLine
        + "{\"B\",0},\"remoteDebugInfobaseAlias\"," + newLine
        + "{\"S\",\"\"},\"DbgsUserName\"," + newLine
        + "{\"S\",\"\"},\"DbgsPassword\"," + newLine
        + "{\"S\",\"\"},\"\"}";

    private static string BuildStructuredDebugBlock(string target, string newLine) =>
        "{\"debug\"," + newLine
        + BuildDebugSettingsTemplate(target, newLine) + "," + newLine
        + "{" + newLine
        + "{\"\"}" + newLine
        + "}" + newLine
        + "}";

    private static bool TryAddDebugSection(
        string text,
        string target,
        string newLine,
        out string filledText,
        out string error)
    {
        filledText = text;
        error = string.Empty;
        if (IsStructuredProfile(text))
        {
            if (!TryFindStructuredDebugInsertionPoint(text, out var insertAt, out var leadingComma, out var trailingComma, out var findError))
            {
                error = findError!;
                return false;
            }

            var block = BuildStructuredDebugBlock(target, newLine);
            var insertion = (leadingComma ? "," + newLine : string.Empty)
                + block
                + (trailingComma ? "," + newLine : string.Empty);
            filledText = string.Concat(text.AsSpan(0, insertAt), insertion, text.AsSpan(insertAt));
            return true;
        }

        var iniBlock = "[debug]" + newLine
            + "debuggerType=" + target + newLine;
        if (text.Length == 0)
        {
            filledText = iniBlock;
            return true;
        }

        var separator = text.EndsWith('\n') || text.EndsWith('\r')
            ? newLine
            : newLine + newLine;
        filledText = text + separator + iniBlock;
        return true;
    }

    /// <summary>
    /// Находит место для вставки полного блока debug в структурированный профиль:
    /// перед завершающим элементом <c>{""}</c> или после последнего элемента списка настроек.
    /// </summary>
    private static bool TryFindStructuredDebugInsertionPoint(
        string text,
        out int insertAt,
        out bool leadingComma,
        out bool trailingComma,
        out string? error)
    {
        insertAt = -1;
        leadingComma = false;
        trailingComma = false;
        error = null;

        var pos = 0;
        var root = ReadProfileToken(text, ref pos);
        if (root.Kind != ProfileTokenKind.OpenBrace)
        {
            error = "Файл профиля 1С повреждён: не найден корневой объект.";
            return false;
        }

        var header = ReadProfileToken(text, ref pos);
        if (header.Kind != ProfileTokenKind.OpenBrace)
        {
            error = "Файл профиля 1С повреждён: не найден заголовок корневого объекта.";
            return false;
        }

        SkipObjectAfterOpen(text, ref pos);
        var headerSeparator = ReadProfileToken(text, ref pos);
        if (headerSeparator.Kind != ProfileTokenKind.Comma)
        {
            error = "Файл профиля 1С повреждён: неожиданный формат корневого объекта.";
            return false;
        }

        var body = ReadProfileToken(text, ref pos);
        if (body.Kind != ProfileTokenKind.OpenBrace)
        {
            error = "Файл профиля 1С повреждён: не найден список настроек.";
            return false;
        }

        var entries = new List<(int Start, int End, bool IsEmpty)>();
        var bodyClosed = false;
        while (true)
        {
            var item = ReadProfileToken(text, ref pos);
            if (item.Kind == ProfileTokenKind.CloseBrace)
            {
                bodyClosed = true;
                break;
            }

            if (item.Kind != ProfileTokenKind.OpenBrace)
            {
                error = "Файл профиля 1С повреждён: неожиданный элемент списка настроек.";
                return false;
            }

            var entryStart = item.Start;
            var probe = pos;
            var key = ReadProfileToken(text, ref probe);
            var isEmptyKey = false;
            if (key.Kind == ProfileTokenKind.String)
            {
                var afterKey = ReadProfileToken(text, ref probe);
                isEmptyKey = key.Text?.Length == 0 && afterKey.Kind == ProfileTokenKind.CloseBrace;
            }

            SkipObjectAfterOpen(text, ref pos);
            entries.Add((entryStart, pos, isEmptyKey));

            var separator = ReadProfileToken(text, ref pos);
            if (separator.Kind == ProfileTokenKind.Comma)
            {
                continue;
            }

            if (separator.Kind == ProfileTokenKind.CloseBrace)
            {
                bodyClosed = true;
                break;
            }

            error = "Файл профиля 1С повреждён: неожиданный разделитель в списке настроек.";
            return false;
        }

        if (!bodyClosed)
        {
            error = "Файл профиля 1С повреждён: список настроек не закрыт.";
            return false;
        }

        var rootClose = ReadProfileToken(text, ref pos);
        if (rootClose.Kind != ProfileTokenKind.CloseBrace)
        {
            error = "Файл профиля 1С повреждён: корневой объект не закрыт.";
            return false;
        }

        if (ReadProfileToken(text, ref pos).Kind != ProfileTokenKind.End)
        {
            error = "Файл профиля 1С повреждён: лишние данные после корневого объекта.";
            return false;
        }

        if (entries.Count == 0)
        {
            insertAt = body.End;
            return true;
        }

        var last = entries[^1];
        if (last.IsEmpty)
        {
            insertAt = last.Start;
            trailingComma = true;
        }
        else
        {
            insertAt = last.End;
            leadingComma = true;
        }

        return true;
    }

    private static async Task<DebuggerProfileEditResult> WriteProfileAsync(
        string fullPath,
        string newText,
        TextFormat format,
        string parameterName,
        string? oldValue,
        string newValue,
        string? warning,
        DebuggerProfileEditOptions options,
        CancellationToken cancellationToken)
    {
        var newBytes = TextFileCodec.Encode(newText, format);
        var backupPath = NextBackupPath(fullPath);
        try
        {
            await AtomicFileWriter.WriteAllBytesAsync(fullPath, newBytes, backupPath, cancellationToken).ConfigureAwait(false);
        }
        catch (UnauthorizedAccessException)
        {
            return Complete(Failure(fullPath, parameterName, oldValue, $"Нет доступа для записи файла профиля 1С: {fullPath}", options), options.Logger);
        }
        catch (IOException ex)
        {
            return Complete(Failure(fullPath, parameterName, oldValue, $"Не удалось записать файл профиля 1С: {fullPath}. Закройте конфигуратор 1С и повторите. ({ex.Message})", options), options.Logger);
        }

        return Complete(new DebuggerProfileEditResult(
            true, fullPath, null, parameterName, oldValue, newValue, true, false, backupPath, warning), options.Logger);
    }

    private static string? RecentWriteWarning(string path)
    {
        try
        {
            var age = DateTimeOffset.UtcNow - File.GetLastWriteTimeUtc(path);
            return age >= TimeSpan.Zero && age < RecentWriteWindow
                ? "Файл профиля недавно изменён. Убедитесь, что конфигуратор 1С закрыт."
                : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string NextBackupPath(string profilePath)
    {
        var baseName = profilePath + ".bak." + DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        var candidate = baseName;
        for (var i = 1; File.Exists(candidate); i++)
        {
            candidate = baseName + "-" + i.ToString(CultureInfo.InvariantCulture);
        }

        return candidate;
    }

    private static DebuggerProfileEditResult Failure(
        string profilePath,
        string? parameterName,
        string? oldValue,
        string message,
        DebuggerProfileEditOptions options) =>
        new(false, profilePath, message, parameterName, oldValue, null, false, options.DryRun, null, null);

    private static DebuggerProfileEditResult Complete(DebuggerProfileEditResult result, ILogger? logger)
    {
        if (result.Success)
        {
            if (logger is not null)
            {
                LogSuccess(
                    logger, result.ProfilePath, result.ParameterName, result.OldValue, result.NewValue,
                    result.BackupPath, result.Changed, result.DryRun);
            }
        }
        else if (logger is not null)
        {
            LogFailure(logger, result.ProfilePath, result.Error);
        }

        if (result.Warning is not null && logger is not null)
        {
            LogWarning(logger, result.ProfilePath, result.Warning);
        }

        return result;
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "1Cv8.pfl: file={Path}, parameter={Parameter}, old={OldValue}, new={NewValue}, backup={BackupPath}, changed={Changed}, dryRun={DryRun}, result=success")]
    private static partial void LogSuccess(
        ILogger logger,
        string path,
        string? parameter,
        string? oldValue,
        string? newValue,
        string? backupPath,
        bool changed,
        bool dryRun);

    [LoggerMessage(Level = LogLevel.Warning, Message = "1Cv8.pfl: file={Path}, result=error, error={Error}")]
    private static partial void LogFailure(ILogger logger, string? path, string? error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "1Cv8.pfl: file={Path}, warning={Warning}")]
    private static partial void LogWarning(ILogger logger, string? path, string? warning);

    private sealed record ParameterMatch(string Name, string Value, int ValueStart, int ValueEnd, int LineNumber);

    private sealed record ScanResult(
        IReadOnlyList<ParameterMatch> Matches,
        bool HasDebugSection,
        string? Error,
        int EmptyDebugStart = -1,
        int EmptyDebugEnd = -1);

    private enum ProfileTokenKind
    {
        End,
        OpenBrace,
        CloseBrace,
        Comma,
        String,
        Bare,
    }

    private readonly record struct ProfileToken(
        ProfileTokenKind Kind,
        int Start,
        int End,
        int ContentStart,
        int ContentEnd,
        string? Text);

    private readonly record struct TaggedValue(
        bool IsString,
        string? StringValue,
        int ContentStart,
        int ContentEnd);
}
