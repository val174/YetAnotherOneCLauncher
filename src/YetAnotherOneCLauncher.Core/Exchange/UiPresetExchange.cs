using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using YetAnotherOneCLauncher.Core.Settings;

namespace YetAnotherOneCLauncher.Core.Exchange;

/// <summary>Файл пресета интерфейса: <c>.yaocl-preset.json</c>.</summary>
public sealed class UiPresetFile
{
    public string? Format { get; set; }

    public int Version { get; set; }

    public string? Name { get; set; }

    public DateTimeOffset? CreatedAt { get; set; }

    public string? AppVersion { get; set; }

    public UiPresetData? Settings { get; set; }
}

/// <summary>Что получилось при чтении файла пресета.</summary>
/// <param name="Preset">Пресет с новым идентификатором; в настройки ещё не добавлен.</param>
/// <param name="Error">Понятная причина отказа.</param>
public sealed record UiPresetImportResult(UiPreset? Preset, string? Error)
{
    public bool Ok => Preset is not null;

    public static UiPresetImportResult Fail(string error) => new(null, error);

    public static UiPresetImportResult Success(UiPreset preset) => new(preset, null);
}

/// <summary>
/// Обмен пресетами интерфейса через файл. Внутри только поля оформления: ни путей, ни команд,
/// ни паролей — чужой файл не может ничего исполнить.
/// </summary>
public static class UiPresetExchange
{
    public const string FormatName = "YetAnotherOneCLauncher.Preset";

    public const int CurrentVersion = 1;

    /// <summary>Больше этого файл пресета быть не может: он описывает только оформление.</summary>
    public const int MaxFileBytes = 64 * 1024;

    private static readonly UiPresetJsonContext Json = new(new JsonSerializerOptions(UiPresetJsonContext.Default.Options)
    {
        // Русские названия — читаемыми буквами, а не \uXXXX.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    /// <summary>Сохранить пресет в байты JSON.</summary>
    public static byte[] Serialize(UiPreset preset, string? appVersion = null)
    {
        ArgumentNullException.ThrowIfNull(preset);
        var file = new UiPresetFile
        {
            Format = FormatName,
            Version = CurrentVersion,
            Name = preset.Name,
            CreatedAt = preset.CreatedAt,
            AppVersion = appVersion,
            Settings = (preset.Data ?? new UiPresetData()).Sanitized(),
        };
        return JsonSerializer.SerializeToUtf8Bytes(file, Json.UiPresetFile);
    }

    /// <summary>Прочитать пресет из файла. Неверный формат, версия или значения — отказ с объяснением.</summary>
    public static UiPresetImportResult Deserialize(ReadOnlySpan<byte> json, DateTimeOffset now)
    {
        if (json.IsEmpty)
        {
            return UiPresetImportResult.Fail("Файл пуст.");
        }

        if (json.Length > MaxFileBytes)
        {
            return UiPresetImportResult.Fail("Файл слишком большой для пресета интерфейса.");
        }

        UiPresetFile? file;
        try
        {
            file = JsonSerializer.Deserialize(json, Json.UiPresetFile);
        }
        catch (JsonException ex)
        {
            return UiPresetImportResult.Fail("Файл не похож на пресет интерфейса: " + ex.Message);
        }

        if (file is null)
        {
            return UiPresetImportResult.Fail("Файл пуст.");
        }

        if (!string.Equals(file.Format, FormatName, StringComparison.Ordinal))
        {
            return UiPresetImportResult.Fail("Это не файл пресета YetAnotherOneCLauncher.");
        }

        if (file.Version != CurrentVersion)
        {
            return UiPresetImportResult.Fail($"Версия пресета {file.Version} не поддерживается (нужна {CurrentVersion}).");
        }

        if (file.Settings is null)
        {
            return UiPresetImportResult.Fail("В файле нет оформления пресета.");
        }

        if (UiPresetCatalog.NormalizeName(file.Name) is not { } name)
        {
            return UiPresetImportResult.Fail("В файле нет имени пресета.");
        }

        return UiPresetImportResult.Success(new UiPreset
        {
            Id = UiPresetCatalog.NewCustomId(),
            Name = name,
            CreatedAt = file.CreatedAt ?? now,
            Data = file.Settings.Sanitized(),
        });
    }

    /// <summary>Прочитать пресет из строки UTF-8.</summary>
    public static UiPresetImportResult Deserialize(string json, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(json);
        return Deserialize(System.Text.Encoding.UTF8.GetBytes(json), now);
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
[JsonSerializable(typeof(UiPresetFile))]
internal sealed partial class UiPresetJsonContext : JsonSerializerContext;
