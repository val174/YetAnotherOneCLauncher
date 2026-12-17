using System.Text.Json.Serialization;

namespace YetAnotherOneCLauncher.Core.Settings;

/// <summary>
/// Оформление, которое входит в пресет интерфейса. Только внешний вид и раскладка: тема, панель,
/// строки списка, свойства, метки, кнопки запуска, ширины. Поведение, список баз, горячие клавиши
/// и пароли в пресет не попадают.
/// </summary>
public sealed record UiPresetData
{
    public ThemeMode Theme { get; init; } = ThemeMode.System;

    public DarkShade DarkShade { get; init; } = DarkShade.Graphite;

    public LightShade LightShade { get; init; } = LightShade.White;

    public IconStyle IconStyle { get; init; } = IconStyle.Flat;

    public CatalogViewMode ViewMode { get; init; } = CatalogViewMode.Tree;

    public ToolbarPlacement ToolbarPlacement { get; init; } = ToolbarPlacement.Top;

    /// <summary>Панель команд слева показана.</summary>
    public bool ShowSideToolbar { get; init; } = true;

    public bool TwoLineRows { get; init; }

    public bool ShowDetails { get; init; } = true;

    public bool ShowTagBar { get; init; }

    public bool ShowRowLaunchButtons { get; init; } = true;

    public RowLaunchPlacement RowLaunchPlacement { get; init; } = RowLaunchPlacement.Right;

    public bool ShowSideLaunchButtons { get; init; } = true;

    public RowStripes RowStripes { get; init; } = RowStripes.Moderate;

    public double DetailsWidth { get; init; } = UiSettings.DefaultDetailsWidth;

    /// <summary>Ширины колонок списка: «Platform», «Mode», «LastLaunch».</summary>
    public Dictionary<string, double> ColumnWidths { get; init; } = [];

    /// <summary>Колонки, ширина которых запоминается в пресете.</summary>
    private static readonly string[] WidthColumns = ["Platform", "Mode", "LastLaunch"];

    /// <summary>
    /// Допустимые значения: неизвестные перечисления и числа заменяются разумными,
    /// ширины колонок ограничиваются. Так чужой файл не ломает окно.
    /// </summary>
    public UiPresetData Sanitized()
    {
        var widths = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in ColumnWidths ?? [])
        {
            if (Array.Find(WidthColumns, c => string.Equals(c, key, StringComparison.OrdinalIgnoreCase)) is { } column
                && double.IsFinite(value))
            {
                widths[column] = Math.Clamp(value, 40, 800);
            }
        }

        return this with
        {
            Theme = Valid(Theme, ThemeMode.System),
            DarkShade = Valid(DarkShade, DarkShade.Graphite),
            LightShade = Valid(LightShade, LightShade.White),
            IconStyle = IconStyle is IconStyle.Flat or IconStyle.Plate ? IconStyle : IconStyle.Flat,
            ViewMode = Valid(ViewMode, CatalogViewMode.Tree),
            ToolbarPlacement = Valid(ToolbarPlacement, ToolbarPlacement.Top),
            RowLaunchPlacement = Valid(RowLaunchPlacement, RowLaunchPlacement.Right),
            RowStripes = Valid(RowStripes, RowStripes.Moderate),
            DetailsWidth = double.IsFinite(DetailsWidth) ? Math.Clamp(DetailsWidth, 260, 700) : UiSettings.DefaultDetailsWidth,
            ColumnWidths = widths,
        };
    }

    /// <summary>Совпадает ли оформление с другим; ширины колонок сравниваются по значениям.</summary>
    public bool SameAs(UiPresetData? other)
    {
        if (other is null
            || Theme != other.Theme
            || DarkShade != other.DarkShade
            || LightShade != other.LightShade
            || IconStyle != other.IconStyle
            || ViewMode != other.ViewMode
            || ToolbarPlacement != other.ToolbarPlacement
            || ShowSideToolbar != other.ShowSideToolbar
            || TwoLineRows != other.TwoLineRows
            || ShowDetails != other.ShowDetails
            || ShowTagBar != other.ShowTagBar
            || ShowRowLaunchButtons != other.ShowRowLaunchButtons
            || RowLaunchPlacement != other.RowLaunchPlacement
            || ShowSideLaunchButtons != other.ShowSideLaunchButtons
            || RowStripes != other.RowStripes
            || Math.Abs(DetailsWidth - other.DetailsWidth) > 0.01
            || ColumnWidths.Count != other.ColumnWidths.Count)
        {
            return false;
        }

        foreach (var (key, value) in ColumnWidths)
        {
            if (!other.ColumnWidths.TryGetValue(key, out var otherValue) || Math.Abs(value - otherValue) > 0.01)
            {
                return false;
            }
        }

        return true;
    }

    private static T Valid<T>(T value, T fallback)
        where T : struct, Enum =>
        Enum.IsDefined(value) ? value : fallback;
}

/// <summary>Пресет интерфейса: встроенный или сохранённый пользователем.</summary>
public sealed record UiPreset
{
    /// <summary><c>builtin:…</c> — встроенный, <c>custom:…</c> — свой.</summary>
    public string Id { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public DateTimeOffset CreatedAt { get; init; }

    public UiPresetData Data { get; init; } = new();
}

/// <summary>Результат сохранения или переименования пресета.</summary>
/// <param name="Preset">Пресет, если всё получилось.</param>
/// <param name="Error">Что не так — для показа пользователю.</param>
public sealed record UiPresetEditResult(UiPreset? Preset, string? Error)
{
    public bool Ok => Preset is not null;

    public static UiPresetEditResult Fail(string error) => new(null, error);

    public static UiPresetEditResult Success(UiPreset preset) => new(preset, null);
}

/// <summary>
/// Встроенные пресеты и операции с ними: снять текущий вид, применить, сохранить свой,
/// переименовать, удалить, понять, отличается ли вид от пресета.
/// </summary>
public static class UiPresetCatalog
{
    /// <summary>Пресет, изменённый вручную: не совпадает ни с одним сохранённым.</summary>
    public const string CustomPresetId = "custom";

    public const string ClassicId = "builtin:classic";
    public const string WorkspaceId = "builtin:workspace";

    /// <summary>Старый отдельный пресет «Компактный»: при обновлении становится «Рабочим местом».</summary>
    public const string LegacyCompactId = "builtin:compact";

    /// <summary>Сколько своих пресетов можно хранить.</summary>
    public const int MaxCustomPresets = 20;

    /// <summary>Максимальная длина имени пресета.</summary>
    public const int MaxNameLength = 60;

    private static readonly UiPreset[] BuiltIns =
    [
        new()
        {
            Id = ClassicId,
            Name = "Классический",
            Data = new UiPresetData
            {
                Theme = ThemeMode.System,
                ToolbarPlacement = ToolbarPlacement.Top,
                TwoLineRows = false,
                ShowDetails = true,
                ShowTagBar = true,
                RowLaunchPlacement = RowLaunchPlacement.Right,
                ShowSideLaunchButtons = true,
                RowStripes = RowStripes.Moderate,
            },
        },
        new()
        {
            Id = WorkspaceId,
            Name = "Рабочее место",
            Data = new UiPresetData
            {
                Theme = ThemeMode.Dark,
                DarkShade = DarkShade.Graphite,
                ToolbarPlacement = ToolbarPlacement.Left,
                ShowSideToolbar = true,
                TwoLineRows = true,
                ShowDetails = true,
                ShowTagBar = false,
                ShowRowLaunchButtons = false,
                RowLaunchPlacement = RowLaunchPlacement.Left,
                ShowSideLaunchButtons = true,
                RowStripes = RowStripes.Moderate,
            },
        },
    ];

    public static IReadOnlyList<UiPreset> BuiltIn => BuiltIns;

    /// <summary>Все пресеты: встроенные, затем свои в порядке сохранения.</summary>
    public static IReadOnlyList<UiPreset> All(UiSettings ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        return [.. BuiltIns, .. ui.CustomPresets ?? []];
    }

    /// <summary>Пресет по идентификатору; <c>null</c> — нет такого (тогда вид считается «Свой»).</summary>
    public static UiPreset? Find(UiSettings ui, string? id)
    {
        ArgumentNullException.ThrowIfNull(ui);
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        return BuiltIns.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase))
            ?? (ui.CustomPresets ?? []).FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Текущее оформление как данные пресета (без идентификатора и имени).</summary>
    public static UiPresetData Capture(UiSettings ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        return new UiPresetData
        {
            Theme = ui.Theme,
            DarkShade = ui.DarkShade,
            LightShade = ui.LightShade,
            IconStyle = ui.IconStyle,
            ViewMode = ui.ViewMode,
            ToolbarPlacement = ui.ToolbarPlacement,
            ShowSideToolbar = ui.ShowSideToolbar,
            TwoLineRows = ui.TwoLineRows,
            ShowDetails = ui.ShowDetails,
            ShowTagBar = ui.ShowTagBar,
            ShowRowLaunchButtons = ui.ShowRowLaunchButtons,
            RowLaunchPlacement = ui.RowLaunchPlacement,
            ShowSideLaunchButtons = ui.ShowSideLaunchButtons,
            RowStripes = ui.RowStripes,
            DetailsWidth = ui.DetailsWidth,
            ColumnWidths = new Dictionary<string, double>(ui.ColumnWidths, StringComparer.OrdinalIgnoreCase),
        };
    }

    /// <summary>Записать оформление в настройки; <c>PresetId</c> не меняется.</summary>
    public static void Apply(UiSettings ui, UiPresetData data)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(data);
        var clean = data.Sanitized();
        ui.Theme = clean.Theme;
        ui.DarkShade = clean.DarkShade;
        ui.LightShade = clean.LightShade;
        ui.IconStyle = clean.IconStyle;
        ui.ViewMode = clean.ViewMode;
        ui.ToolbarPlacement = clean.ToolbarPlacement;
        ui.ShowSideToolbar = clean.ShowSideToolbar;
        ui.TwoLineRows = clean.TwoLineRows;
        ui.ShowDetails = clean.ShowDetails;
        ui.ShowTagBar = clean.ShowTagBar;
        ui.ShowRowLaunchButtons = clean.ShowRowLaunchButtons;
        ui.RowLaunchPlacement = clean.RowLaunchPlacement;
        ui.ShowSideLaunchButtons = clean.ShowSideLaunchButtons;
        ui.RowStripes = clean.RowStripes;
        ui.DetailsWidth = clean.DetailsWidth;
        ui.ColumnWidths = new Dictionary<string, double>(clean.ColumnWidths, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Применить пресет и запомнить его идентификатор (снимает «Свой»).</summary>
    public static void ApplyPreset(UiSettings ui, UiPreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        Apply(ui, preset.Data);
        ui.PresetId = preset.Id;
    }

    /// <summary>Вид изменён вручную: пресет больше не считается активным.</summary>
    public static void MarkCustomized(UiSettings ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ui.PresetId = CustomPresetId;
    }

    /// <summary>Отличается ли текущий вид от активного пресета (или пресет неизвестен).</summary>
    public static bool IsCustomized(UiSettings ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        return Find(ui, ui.PresetId) is not { } preset || !Capture(ui).SameAs(preset.Data);
    }

    /// <summary>Настройки новой установки: пресет «Рабочее место» с развёрнутой навигацией.</summary>
    public static LauncherSettings CreateDefaultSettings()
    {
        var settings = new LauncherSettings();
        ApplyPreset(settings.Ui, BuiltIns.Single(p => p.Id == WorkspaceId));
        return settings;
    }

    /// <summary>Сохранить текущий вид как свой пресет и сделать его активным.</summary>
    public static UiPresetEditResult SaveAs(UiSettings ui, string? name, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ui.CustomPresets ??= [];
        if (ui.CustomPresets.Count >= MaxCustomPresets)
        {
            return UiPresetEditResult.Fail($"Можно сохранить не больше {MaxCustomPresets} своих пресетов.");
        }

        if (NormalizeName(name) is not { } presetName)
        {
            return UiPresetEditResult.Fail("Укажите имя пресета.");
        }

        if (NameTaken(ui, presetName))
        {
            return UiPresetEditResult.Fail("Пресет с таким именем уже есть.");
        }

        var preset = new UiPreset
        {
            Id = NewCustomId(),
            Name = presetName,
            CreatedAt = now,
            Data = Capture(ui).Sanitized(),
        };
        ui.CustomPresets.Add(preset);
        ui.PresetId = preset.Id;
        return UiPresetEditResult.Success(preset);
    }

    /// <summary>Переименовать свой пресет; встроенные не меняются.</summary>
    public static UiPresetEditResult Rename(UiSettings ui, string id, string? name)
    {
        ArgumentNullException.ThrowIfNull(ui);
        if (FindCustom(ui, id) is not { } preset)
        {
            return UiPresetEditResult.Fail("Свой пресет не найден.");
        }

        if (NormalizeName(name) is not { } presetName)
        {
            return UiPresetEditResult.Fail("Укажите имя пресета.");
        }

        if (NameTaken(ui, presetName, id))
        {
            return UiPresetEditResult.Fail("Пресет с таким именем уже есть.");
        }

        var renamed = preset with { Name = presetName };
        ui.CustomPresets![ui.CustomPresets.IndexOf(preset)] = renamed;
        return UiPresetEditResult.Success(renamed);
    }

    /// <summary>
    /// Добавить пресет из файла. Занятое имя: <paramref name="replaceByName"/> — заменить свой пресет,
    /// иначе добавить копию «Имя (2)». Встроенные пресеты не перезаписываются никогда.
    /// </summary>
    public static UiPresetEditResult AddImported(UiSettings ui, UiPreset imported, bool replaceByName)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(imported);
        ui.CustomPresets ??= [];
        if (NormalizeName(imported.Name) is not { } name)
        {
            return UiPresetEditResult.Fail("В файле нет имени пресета.");
        }

        var data = (imported.Data ?? new UiPresetData()).Sanitized();
        var existing = ui.CustomPresets.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null && replaceByName)
        {
            var replaced = existing with { Data = data, CreatedAt = imported.CreatedAt };
            ui.CustomPresets[ui.CustomPresets.IndexOf(existing)] = replaced;
            ui.PresetId = replaced.Id;
            return UiPresetEditResult.Success(replaced);
        }

        if (ui.CustomPresets.Count >= MaxCustomPresets)
        {
            return UiPresetEditResult.Fail($"Можно сохранить не больше {MaxCustomPresets} своих пресетов.");
        }

        var finalName = NameTaken(ui, name) ? UniqueName(ui, name) : name;
        var preset = new UiPreset
        {
            Id = NewCustomId(),
            Name = finalName,
            CreatedAt = imported.CreatedAt,
            Data = data,
        };
        ui.CustomPresets.Add(preset);
        ui.PresetId = preset.Id;
        return UiPresetEditResult.Success(preset);
    }

    /// <summary>Удалить свой пресет; если он был активным — вид становится «Свой» на его основе.</summary>
    public static bool Delete(UiSettings ui, string id)
    {
        ArgumentNullException.ThrowIfNull(ui);
        if (FindCustom(ui, id) is not { } preset)
        {
            return false;
        }

        ui.CustomPresets!.Remove(preset);
        if (string.Equals(ui.PresetId, id, StringComparison.OrdinalIgnoreCase))
        {
            ui.PresetId = CustomPresetId;
        }

        return true;
    }

    /// <summary>Новый идентификатор своего пресета.</summary>
    public static string NewCustomId() => "custom:" + Guid.NewGuid().ToString("N");

    /// <summary>Имя без пробелов по краям, не длиннее предела; <c>null</c> — пустое.</summary>
    public static string? NormalizeName(string? name)
    {
        var text = name?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        return text.Length <= MaxNameLength ? text : text[..MaxNameLength].TrimEnd();
    }

    /// <summary>
    /// Привести список своих пресетов в порядок: убрать пустые и повторяющиеся, ограничить количество,
    /// исправить значения. Активный идентификатор, указывающий в никуда, становится «Свой».
    /// </summary>
    public static void Normalize(UiSettings ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ui.CustomPresets ??= [];

        // «Компактный» объединён с «Рабочим местом»: старый пресет становится им же со свёрнутой навигацией.
        if (string.Equals(ui.PresetId, LegacyCompactId, StringComparison.OrdinalIgnoreCase))
        {
            ui.PresetId = WorkspaceId;
            ui.NavigationCollapsed = true;
            ui.ShowTagBar = false;
        }

        // «Рабочее место» раньше отключало чередование строк; возвращаем его для сохранённых настроек пресета.
        if (string.Equals(ui.PresetId, WorkspaceId, StringComparison.OrdinalIgnoreCase) && ui.RowStripes == RowStripes.None)
        {
            ui.RowStripes = RowStripes.Moderate;
        }

        // «Рабочее место» теперь без кнопок запуска в строке, с панелью свойств и кнопками запуска в ней.
        if (string.Equals(ui.PresetId, WorkspaceId, StringComparison.OrdinalIgnoreCase)
            && ui.ShowRowLaunchButtons
            && !ui.ShowDetails
            && !ui.ShowSideLaunchButtons)
        {
            ui.ShowRowLaunchButtons = false;
            ui.ShowDetails = true;
            ui.ShowSideLaunchButtons = true;
        }

        var names = new HashSet<string>(BuiltIns.Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { CustomPresetId };
        var cleaned = new List<UiPreset>();
        foreach (var preset in ui.CustomPresets)
        {
            if (preset is null
                || string.IsNullOrWhiteSpace(preset.Id)
                || !preset.Id.StartsWith("custom:", StringComparison.OrdinalIgnoreCase)
                || !ids.Add(preset.Id)
                || NormalizeName(preset.Name) is not { } name
                || !names.Add(name))
            {
                continue;
            }

            cleaned.Add(preset with { Name = name, Data = (preset.Data ?? new UiPresetData()).Sanitized() });
            if (cleaned.Count == MaxCustomPresets)
            {
                break;
            }
        }

        ui.CustomPresets = cleaned;
        if (string.IsNullOrWhiteSpace(ui.PresetId) || (ui.PresetId != CustomPresetId && Find(ui, ui.PresetId) is null))
        {
            ui.PresetId = CustomPresetId;
        }
    }

    private static UiPreset? FindCustom(UiSettings ui, string id) =>
        (ui.CustomPresets ?? []).FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    private static string UniqueName(UiSettings ui, string name)
    {
        for (var number = 2; ; number++)
        {
            var suffix = $" ({number})";
            var stem = name.Length + suffix.Length <= MaxNameLength
                ? name
                : name[..(MaxNameLength - suffix.Length)].TrimEnd();
            var candidate = stem + suffix;
            if (!NameTaken(ui, candidate))
            {
                return candidate;
            }
        }
    }

    private static bool NameTaken(UiSettings ui, string name, string? exceptId = null) =>
        BuiltIns.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
        || (ui.CustomPresets ?? []).Any(p =>
            !string.Equals(p.Id, exceptId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
}


