using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using YetAnotherOneCLauncher.App.Services;
using YetAnotherOneCLauncher.Core.Exchange;
using YetAnotherOneCLauncher.Core.Settings;

namespace YetAnotherOneCLauncher.App.ViewModels;

/// <summary>Карточка пресета на вкладке «Внешний вид».</summary>
public sealed record PresetCardViewModel(UiPreset Preset, bool IsActive, bool IsBuiltIn)
{
    public string Name => Preset.Name;

    public string Hint => IsBuiltIn
        ? Preset.Id switch
        {
            UiPresetCatalog.WorkspaceId => "Навигация слева: развёрнута или свёрнута до значков",
            _ => "Панель сверху, свойства справа, одна строка",
        }
        : $"Свой · {Preset.CreatedAt:dd.MM.yyyy}";

    public string ApplyText => IsActive ? "Применён" : "Применить";

    public bool CanEdit => !IsBuiltIn;

    public bool IsLeftToolbar => Preset.Data.ToolbarPlacement == ToolbarPlacement.Left;

    public bool IsTopToolbar => !IsLeftToolbar;

    public bool ShowDetails => Preset.Data.ShowDetails;

    public bool TwoLineRows => Preset.Data.TwoLineRows;
}

/// <summary>Пресеты и резервные копии в окне «Настройки».</summary>
public sealed partial class SettingsViewModel
{
    private readonly IDialogService? _dialogs;
    private readonly IFileDialogService? _files;
    private string _presetId = UiPresetCatalog.CustomPresetId;
    private List<UiPreset> _customPresets = [];
    private UiPresetData _base = new();
    private bool _applyingPreset;

    /// <summary>Порядок списка «Стиль значков»: в настройках это индекс 0/1, в пресете — значение перечисления.</summary>
    private static readonly IconStyle[] IconStyles = [IconStyle.Flat, IconStyle.Plate];

    /// <summary>Карточки встроенных и своих пресетов.</summary>
    public ObservableCollection<PresetCardViewModel> PresetCards { get; } = [];

    /// <summary>Пункт «Данные»: резервные копии.</summary>
    public string DataHeader => IsDirty ? "Резервные копии*" : "Резервные копии";

    /// <summary>Вкладка «Данные»: копии, список и восстановление.</summary>
    public BackupsViewModel? Backups { get; }

    /// <summary>Вкладка «Профили 1С»: общие настройки конфигуратора и шаблоны текста.</summary>
    public ConfiguratorProfilesViewModel? ConfiguratorProfiles { get; }

    /// <summary>Заголовок вкладки «Профили 1С».</summary>
    public string ConfiguratorProfilesHeader => IsDirty ? "Профили 1С*" : "Профили 1С";

    /// <summary>Применить пресет к черновику настроек; сохранит его кнопка «Сохранить».</summary>
    [RelayCommand]
    private void ApplyPreset(UiPreset? preset)
    {
        if (preset is null)
        {
            return;
        }

        var data = (preset.Data ?? new UiPresetData()).Sanitized();
        _applyingPreset = true;
        try
        {
            ThemeIndex = (int)data.Theme;
            DarkShadeIndex = (int)data.DarkShade;
            LightShadeIndex = (int)data.LightShade;
            IconStyleIndex = IconStyleIndexOf(data.IconStyle);
            ShowDetails = data.ShowDetails;
            ShowRowLaunchButtons = data.ShowRowLaunchButtons;
            RowLaunchPlacementIndex = (int)data.RowLaunchPlacement;
            ToolbarPlacementIndex = (int)data.ToolbarPlacement;
            ShowSideLaunchButtons = data.ShowSideLaunchButtons;
            TwoLineRows = data.TwoLineRows;
            RowStripesIndex = (int)data.RowStripes;
        }
        finally
        {
            _applyingPreset = false;
        }

        _base = data;
        _presetId = preset.Id;
        RefreshPresetCards();
        RaiseDirty();
    }

    /// <summary>Сохранить текущий черновик как свой пресет.</summary>
    [RelayCommand]
    private async Task SavePresetAsAsync()
    {
        if (_dialogs is null)
        {
            return;
        }

        var name = await _dialogs.PromptAsync("Пресет интерфейса", "Название пресета", "Мой вид").ConfigureAwait(true);
        if (name is null)
        {
            return;
        }

        var temp = DraftSettings();
        var result = UiPresetCatalog.SaveAs(temp, name, DateTimeOffset.Now);
        if (!result.Ok)
        {
            await _dialogs.ShowMessageAsync("Пресет", result.Error!).ConfigureAwait(true);
            return;
        }

        _customPresets = [.. temp.CustomPresets];
        _presetId = result.Preset!.Id;
        RefreshPresetCards();
        RaiseDirty();
    }

    /// <summary>Переименовать свой пресет.</summary>
    [RelayCommand]
    private async Task RenamePresetAsync(UiPreset? preset)
    {
        if (preset is null || preset.Id.StartsWith("builtin:", StringComparison.Ordinal) || _dialogs is null)
        {
            return;
        }

        var name = await _dialogs.PromptAsync("Пресет интерфейса", "Новое название", preset.Name).ConfigureAwait(true);
        if (name is null)
        {
            return;
        }

        var temp = DraftSettings();
        var result = UiPresetCatalog.Rename(temp, preset.Id, name);
        if (!result.Ok)
        {
            await _dialogs.ShowMessageAsync("Пресет", result.Error!).ConfigureAwait(true);
            return;
        }

        _customPresets = [.. temp.CustomPresets];
        RefreshPresetCards();
        RaiseDirty();
    }

    /// <summary>Удалить свой пресет.</summary>
    [RelayCommand]
    private async Task DeletePresetAsync(UiPreset? preset)
    {
        if (preset is null || preset.Id.StartsWith("builtin:", StringComparison.Ordinal) || _dialogs is null)
        {
            return;
        }

        if (!await _dialogs.ConfirmAsync("Пресет", $"Удалить пресет «{preset.Name}»?", "Удалить").ConfigureAwait(true))
        {
            return;
        }

        var temp = DraftSettings();
        if (!UiPresetCatalog.Delete(temp, preset.Id))
        {
            return;
        }

        _customPresets = [.. temp.CustomPresets];
        if (string.Equals(_presetId, preset.Id, StringComparison.OrdinalIgnoreCase))
        {
            _presetId = UiPresetCatalog.CustomPresetId;
        }

        RefreshPresetCards();
        RaiseDirty();
    }

    /// <summary>Выгрузить пресет в файл.</summary>
    [RelayCommand]
    private async Task ExportPresetAsync(UiPreset? preset)
    {
        if (_files is null || _dialogs is null)
        {
            return;
        }

        var target = preset ?? UiPresetCatalog.Find(DraftSettings(), _presetId) ?? new UiPreset
        {
            Id = UiPresetCatalog.CustomPresetId,
            Name = "Свой вид",
            CreatedAt = DateTimeOffset.Now,
            Data = BuildData(),
        };

        var path = await _files
            .SaveFileAsync("Сохранить пресет", $"{SafeName(target.Name)}.yaocl-preset.json", "Пресет интерфейса", "json")
            .ConfigureAwait(true);
        if (path is null)
        {
            return;
        }

        try
        {
            await File.WriteAllBytesAsync(path, UiPresetExchange.Serialize(target)).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowMessageAsync("Пресет", "Не удалось сохранить файл: " + ex.Message).ConfigureAwait(true);
        }
    }

    /// <summary>Загрузить пресет из файла в черновик.</summary>
    [RelayCommand]
    private async Task ImportPresetAsync()
    {
        if (_files is null || _dialogs is null)
        {
            return;
        }

        var path = await _files
            .OpenFileAsync("Загрузить пресет из файла", "Пресет интерфейса", ["*.yaocl-preset.json", "*.json"])
            .ConfigureAwait(true);
        if (path is null)
        {
            return;
        }

        byte[] bytes;
        try
        {
            if (new FileInfo(path).Length > UiPresetExchange.MaxFileBytes)
            {
                await _dialogs.ShowMessageAsync("Пресет", "Файл слишком большой для пресета интерфейса.").ConfigureAwait(true);
                return;
            }

            bytes = await File.ReadAllBytesAsync(path).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowMessageAsync("Пресет", "Не удалось прочитать файл: " + ex.Message).ConfigureAwait(true);
            return;
        }

        var parsed = UiPresetExchange.Deserialize(bytes, DateTimeOffset.Now);
        if (!parsed.Ok)
        {
            await _dialogs.ShowMessageAsync("Пресет", parsed.Error!).ConfigureAwait(true);
            return;
        }

        var temp = DraftSettings();
        var replace = false;
        if (temp.CustomPresets.Exists(p => string.Equals(p.Name, parsed.Preset!.Name, StringComparison.OrdinalIgnoreCase)))
        {
            var choice = await _dialogs.ChooseAsync(
                "Пресет",
                $"Пресет «{parsed.Preset!.Name}» уже есть. Что сделать?",
                ["Заменить", "Добавить копию", "Отмена"]).ConfigureAwait(true);
            if (choice is null or 2)
            {
                return;
            }

            replace = choice == 0;
        }

        var added = UiPresetCatalog.AddImported(temp, parsed.Preset!, replace);
        if (!added.Ok)
        {
            await _dialogs.ShowMessageAsync("Пресет", added.Error!).ConfigureAwait(true);
            return;
        }

        _customPresets = [.. temp.CustomPresets];
        _presetId = added.Preset!.Id;
        _base = added.Preset.Data;
        ApplyPreset(added.Preset);
        RefreshPresetCards();
        RaiseDirty();
    }

    private void RefreshPresetCards()
    {
        PresetCards.Clear();
        foreach (var preset in UiPresetCatalog.All(DraftSettings()))
        {
            var builtIn = preset.Id.StartsWith("builtin:", StringComparison.Ordinal);
            PresetCards.Add(new PresetCardViewModel(preset, string.Equals(preset.Id, _presetId, StringComparison.OrdinalIgnoreCase), builtIn));
        }
    }

    private UiSettings DraftSettings()
    {
        var settings = new UiSettings { CustomPresets = [.. _customPresets] };
        UiPresetCatalog.Apply(settings, BuildData());
        settings.PresetId = _presetId;
        return settings;
    }

    private UiPresetData BuildData() => new()
    {
        Theme = (ThemeMode)ThemeIndex,
        DarkShade = (DarkShade)DarkShadeIndex,
        LightShade = (LightShade)LightShadeIndex,
        IconStyle = IconStyles[Math.Clamp(IconStyleIndex, 0, IconStyles.Length - 1)],
        ViewMode = _base.ViewMode,
        ToolbarPlacement = (ToolbarPlacement)ToolbarPlacementIndex,
        ShowSideToolbar = _base.ShowSideToolbar,
        TwoLineRows = TwoLineRows,
        ShowDetails = ShowDetails,
        ShowTagBar = _base.ShowTagBar,
        ShowRowLaunchButtons = ShowRowLaunchButtons,
        RowLaunchPlacement = (RowLaunchPlacement)RowLaunchPlacementIndex,
        ShowSideLaunchButtons = ShowSideLaunchButtons,
        RowStripes = (RowStripes)RowStripesIndex,
        DetailsWidth = _base.DetailsWidth,
        ColumnWidths = new Dictionary<string, double>(_base.ColumnWidths, StringComparer.OrdinalIgnoreCase),
    };

    private static UiPresetData BaseFrom(SettingsValues values) => new()
    {
        Theme = (ThemeMode)values.ThemeIndex,
        DarkShade = (DarkShade)values.DarkShadeIndex,
        LightShade = (LightShade)values.LightShadeIndex,
        IconStyle = IconStyles[Math.Clamp(values.IconStyleIndex, 0, IconStyles.Length - 1)],
        ViewMode = values.ViewMode,
        ToolbarPlacement = (ToolbarPlacement)values.ToolbarPlacementIndex,
        ShowSideToolbar = values.ShowSideToolbar,
        TwoLineRows = values.TwoLineRows,
        ShowDetails = values.ShowDetails,
        ShowTagBar = values.ShowTagBar,
        ShowRowLaunchButtons = values.ShowRowLaunchButtons,
        RowLaunchPlacement = (RowLaunchPlacement)values.RowLaunchPlacementIndex,
        ShowSideLaunchButtons = values.ShowSideLaunchButtons,
        RowStripes = (RowStripes)values.RowStripesIndex,
        DetailsWidth = values.DetailsWidth,
        ColumnWidths = new Dictionary<string, double>(values.ColumnWidths, StringComparer.OrdinalIgnoreCase),
    };

    private static int IconStyleIndexOf(IconStyle style)
    {
        var index = Array.IndexOf(IconStyles, style);
        return index < 0 ? 0 : index;
    }

    private static bool SamePresets(List<UiPreset> a, IReadOnlyList<UiPreset> b) =>
        a.Count == b.Count && a.Select(p => (p.Id, p.Name)).SequenceEqual(b.Select(p => (p.Id, p.Name)));

    private static bool IsAppearanceProperty(string? name) => name is
        nameof(ThemeIndex) or nameof(DarkShadeIndex) or nameof(LightShadeIndex) or nameof(IconStyleIndex)
        or nameof(ShowDetails) or nameof(ShowRowLaunchButtons) or nameof(RowLaunchPlacementIndex)
        or nameof(ToolbarPlacementIndex) or nameof(ShowSideLaunchButtons) or nameof(TwoLineRows) or nameof(RowStripesIndex);

    private static string SafeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string([.. name.Select(c => invalid.Contains(c) ? '_' : c)]).Trim();
        return safe.Length == 0 ? "preset" : safe;
    }
}



