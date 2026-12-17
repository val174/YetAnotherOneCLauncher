using System.Text.Json;
using System.Text.Json.Serialization;
using YetAnotherOneCLauncher.Core.Catalog;
using YetAnotherOneCLauncher.Core.IO;

namespace YetAnotherOneCLauncher.Core.Settings;

/// <summary>Результат чтения настроек.</summary>
/// <param name="Settings">Прочитанные настройки или значения по умолчанию.</param>
/// <param name="Warning">Что пошло не так, если файл не удалось прочитать.</param>
public sealed record SettingsLoadResult(LauncherSettings Settings, string? Warning);

/// <summary>
/// Чтение и запись <c>settings.json</c>. Файл пишется атомарно. Повреждённый файл не мешает запуску:
/// он переименовывается в <c>settings.json.bad</c>, а лаунчер стартует с настройками по умолчанию.
/// </summary>
public sealed class SettingsStore
{
    public const string FileName = "settings.json";

    public SettingsStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        FilePath = Path.Combine(directory, FileName);
    }

    public string FilePath { get; }

    public async Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(FilePath))
        {
            return new SettingsLoadResult(UiPresetCatalog.CreateDefaultSettings(), null);
        }

        try
        {
            await using var stream = File.OpenRead(FilePath);
            var settings = await JsonSerializer
                .DeserializeAsync(stream, SettingsJsonContext.Default.LauncherSettings, cancellationToken)
                .ConfigureAwait(false);
            return new SettingsLoadResult(Normalize(settings ?? new LauncherSettings()), null);
        }
        catch (JsonException ex)
        {
            var badPath = FilePath + ".bad";
            TryMove(FilePath, badPath);
            return new SettingsLoadResult(
                UiPresetCatalog.CreateDefaultSettings(),
                $"Файл настроек повреждён и сохранён как {badPath}; используются настройки по умолчанию. {ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SettingsLoadResult(UiPresetCatalog.CreateDefaultSettings(), $"Не удалось прочитать настройки: {ex.Message}");
        }
    }

    public Task SaveAsync(LauncherSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return AtomicFileWriter.WriteAllBytesAsync(FilePath, Serialize(settings), backupPath: null, cancellationToken);
    }

    /// <summary>Сериализовать настройки так же, как они пишутся в файл (для резервной копии).</summary>
    public static byte[] Serialize(LauncherSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return JsonSerializer.SerializeToUtf8Bytes(settings, SettingsJsonContext.Default.LauncherSettings);
    }

    /// <summary>JSON может содержать <c>null</c> вместо списков — заменяем на пустые.</summary>
    private static LauncherSettings Normalize(LauncherSettings settings)
    {
        settings.Favorites ??= [];
        settings.History ??= [];
        settings.PlatformOverrides ??= [];
        settings.InfoBaseProfiles ??= [];
        settings.FolderProfiles ??= [];
        settings.Tags ??= [];
        settings.InfoBaseTags ??= [];
        settings.Tags.RemoveAll(t => t is null || TagNames.Normalize(t.Name) is null);
        settings.InfoBaseTags.RemoveAll(t => t?.InfoBase is null || t.Tags is null);
        settings.ParameterTemplates ??= [];
        settings.Ui ??= new UiSettings();
        settings.Ui.CollapsedFolders ??= [];
        settings.Ui.NavigationCollapsedSections ??= [];
        settings.Ui.HotKeys ??= [];
        UiPresetCatalog.Normalize(settings.Ui);
        if (settings.Ui.IconStyle is not (IconStyle.Flat or IconStyle.Plate))
        {
            // Контурный и двухтоновый стили убраны — они, как и неизвестное значение, читаются как «Стиль 1».
            settings.Ui.IconStyle = IconStyle.Flat;
        }

        if (!Enum.IsDefined(settings.Ui.SortMode))
        {
            settings.Ui.SortMode = CatalogSortMode.Name;
        }

        if (!Enum.IsDefined(settings.Ui.LightShade))
        {
            settings.Ui.LightShade = LightShade.White;
        }

        if (!Enum.IsDefined(settings.Ui.DarkShade))
        {
            settings.Ui.DarkShade = DarkShade.Graphite;
        }

        if (!Enum.IsDefined(settings.Ui.ToolbarPlacement))
        {
            settings.Ui.ToolbarPlacement = ToolbarPlacement.Top;
        }

        if (!Enum.IsDefined(settings.Ui.RowStripes))
        {
            settings.Ui.RowStripes = RowStripes.Moderate;
        }

        settings.Backups ??= new BackupSettings();
        settings.Backups.Keep = Math.Clamp(settings.Backups.Keep, 1, 50);

        settings.Launch ??= new LaunchSettings();
        settings.Cache ??= new CacheSettings();
        settings.Network ??= new NetworkSettings();
        settings.Updates ??= new UpdateSettings();
        settings.Edt ??= new EdtSettings();
        settings.Edt.ProjectInstallations ??= [];
        settings.ListExchange ??= new ListExchangeSettings();
        if (!Enum.IsDefined(settings.Updates.Mode))
        {
            settings.Updates.Mode = UpdateMode.CheckOnly;
        }

        return settings;
    }

    private static void TryMove(string from, string to)
    {
        try
        {
            File.Move(from, to, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Не удалось отложить повреждённый файл — он будет перезаписан при следующем сохранении.
        }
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
[JsonSerializable(typeof(LauncherSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;





