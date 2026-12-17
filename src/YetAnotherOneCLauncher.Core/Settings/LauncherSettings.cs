using YetAnotherOneCLauncher.Core.Catalog;
using YetAnotherOneCLauncher.Core.Launching;
using YetAnotherOneCLauncher.Core.Model;
using YetAnotherOneCLauncher.Core.Platforms;

namespace YetAnotherOneCLauncher.Core.Settings;

/// <summary>
/// Ссылка на базу из настроек лаунчера. Хранит и <c>ID</c>, и строку подключения:
/// если <c>ID</c> у базы пропал (файл правили вручную), запись находится по подключению.
/// </summary>
public sealed record InfoBaseRef
{
    /// <summary>GUID из ключа <c>ID</c>, если был.</summary>
    public string? Id { get; init; }

    /// <summary><see cref="InfoBase.ConnectionKey"/>.</summary>
    public string ConnectionKey { get; init; } = string.Empty;

    /// <summary>Имя на момент сохранения — для показа, если базы уже нет в списках.</summary>
    public string Name { get; init; } = string.Empty;

    public static InfoBaseRef From(InfoBase infoBase)
    {
        ArgumentNullException.ThrowIfNull(infoBase);
        return new InfoBaseRef { Id = infoBase.Id?.Trim(), ConnectionKey = infoBase.ConnectionKey, Name = infoBase.Name };
    }

    /// <summary>Если <c>ID</c> есть у обеих — сравнивается он, иначе строка подключения.</summary>
    public bool Matches(InfoBase infoBase)
    {
        ArgumentNullException.ThrowIfNull(infoBase);
        return Id is not null && infoBase.Id is { } id
            ? string.Equals(Id, id.Trim(), StringComparison.OrdinalIgnoreCase)
            : string.Equals(ConnectionKey, infoBase.ConnectionKey, StringComparison.Ordinal);
    }
}

/// <summary>Запись истории запусков.</summary>
public sealed record LaunchHistoryEntry
{
    public InfoBaseRef InfoBase { get; init; } = new();

    public LaunchMode Mode { get; init; }

    public DateTimeOffset LaunchedAt { get; init; }
}

/// <summary>Версия платформы, выбранная пользователем для базы вместо указанной в списке.</summary>
public sealed record PlatformVersionOverride
{
    public InfoBaseRef InfoBase { get; init; } = new();

    /// <summary>Маска или полная версия, например "8.3.27" или "8.3.27.2130".</summary>
    public string Version { get; init; } = string.Empty;
}

/// <summary>Параметры запуска и пользователь базы — хранятся в лаунчере, список баз не меняется.</summary>
public sealed record InfoBaseLaunchProfile
{
    public InfoBaseRef InfoBase { get; init; } = new();

    /// <summary>Параметры командной строки: дописываются после параметров папок.</summary>
    public string? Parameters { get; init; }

    /// <summary>Пользователь 1С (<c>/N</c>).</summary>
    public string? UserName { get; init; }

    /// <summary>
    /// Ключ пароля в хранилище ОС (Credential Manager, libsecret); <c>null</c> — пароль не сохранён.
    /// Сам пароль в настройках не хранится.
    /// </summary>
    public string? PasswordKey { get; init; }

    /// <summary>Проект 1C:EDT базы: идентификатор проекта в EDT Start; <c>null</c> — не привязан.</summary>
    public string? EdtProjectId { get; init; }

    /// <summary>Режим главной кнопки запуска для этой базы: предприятие или конфигуратор.</summary>
    public LaunchMode? DefaultLaunchMode { get; init; }

    /// <summary>Рабочая область проекта — чтобы найти его, если в EDT Start проект пересоздали с другим идентификатором.</summary>
    public string? EdtWorkspace { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEmpty =>
        string.IsNullOrWhiteSpace(Parameters) && string.IsNullOrWhiteSpace(UserName) && PasswordKey is null
        && DefaultLaunchMode is null && EdtProjectId is null && EdtWorkspace is null;
}

/// <summary>Параметры запуска папки: действуют на все базы в ней и во вложенных папках.</summary>
public sealed record FolderLaunchProfile
{
    /// <summary>Путь папки: "/Бухгалтерия/Архив".</summary>
    public string FolderPath { get; init; } = string.Empty;

    public string? Parameters { get; init; }
}

/// <summary>Оттенок светлой темы: фон окон и панелей (поля остаются белыми). «Белый» — стандартная светлая тема Fluent.</summary>
public enum LightShade
{
    White,
    Warm,
    Gray,
    Cool,
}

/// <summary>Оттенок тёмной темы: фон окон и полей. «Чёрный» — стандартная тёмная тема Fluent (как в прежних версиях).</summary>
public enum DarkShade
{
    Black,
    Graphite,
    Neutral,
    Slate,
}

public enum ThemeMode
{
    System,
    Light,
    Dark,
}

/// <summary>Стиль цветных значков (docs/ICON-VARIANTS.md).</summary>
public enum IconStyle
{
    /// <summary>
    /// Прежний «Стиль 1» (цветной контур на кнопках с рамкой) — убран; значение осталось, чтобы старые настройки читались
    /// (заменяется на <see cref="Flat"/>). Контуром значки рисуются и в <see cref="Flat"/>.
    /// </summary>
    Outline = 0,

    /// <summary>Двухтоновые значки — убраны; значение осталось, чтобы старые настройки читались (заменяется на <see cref="Flat"/>).</summary>
    Duotone = 1,

    /// <summary>«Стиль 2»: знак на цветной плашке.</summary>
    Plate = 2,

    /// <summary>
    /// «Стиль 1» (по умолчанию): значки цветным контуром; панель главного окна плоская — кнопки без фона (фон при
    /// наведении), значки крупнее, группы разделены чертой, «Все базы / Недавние / Избранное» — тумблер; остальные кнопки —
    /// со скруглением и лёгкой заливкой вместо рамки.
    /// </summary>
    Flat = 3,
}

/// <summary>Что делать с окном лаунчера после запуска базы.</summary>
public enum AfterLaunchAction
{
    Nothing,
    Minimize,
    Close,
}

/// <summary>Чередование цвета строк списка баз: каждая вторая видимая строка — на лёгкой подложке.</summary>
public enum RowStripes
{
    /// <summary>Не использовать.</summary>
    None,

    /// <summary>Едва заметно.</summary>
    Subtle,

    /// <summary>Умеренно.</summary>
    Moderate,

    /// <summary>Заметно.</summary>
    Strong,
}

/// <summary>Где в строке списка баз стоят кнопки запуска.</summary>
public enum RowLaunchPlacement
{
    /// <summary>У правого края колонки наименования; видны у строки под указателем и у выделенной.</summary>
    Right,

    /// <summary>
    /// Слева от наименования — одна кнопка ▶, видна во всех строках; щелчок открывает меню режимов запуска
    /// (сам по себе базу не запускает).
    /// </summary>
    Left,
}

/// <summary>Где панель команд главного окна (задача #31).</summary>
public enum ToolbarPlacement
{
    /// <summary>Сверху, в одной строке с поиском и кнопками окна (как раньше).</summary>
    Top,

    /// <summary>Слева, вертикально; кнопка в левом верхнем углу скрывает и показывает её.</summary>
    Left,
}

public enum CatalogViewMode
{
    Tree,
    List,
}

/// <summary>Положение и размер окна.</summary>
public sealed record WindowPlacement
{
    public int X { get; init; }

    public int Y { get; init; }

    public double Width { get; init; }

    public double Height { get; init; }

    public bool IsMaximized { get; init; }
}

public sealed class UiSettings
{
    public ThemeMode Theme { get; set; } = ThemeMode.System;

    /// <summary>Оттенок тёмной темы; по умолчанию — «Графит» (тёмно-серый вместо чёрного).</summary>
    public DarkShade DarkShade { get; set; } = DarkShade.Graphite;

    /// <summary>Оттенок светлой темы; по умолчанию — «Белый» (как в прежних версиях).</summary>
    public LightShade LightShade { get; set; } = LightShade.White;

    public IconStyle IconStyle { get; set; } = IconStyle.Flat;

    public CatalogViewMode ViewMode { get; set; } = CatalogViewMode.Tree;

    /// <summary>Порядок в дереве: по наименованию или свой (перестановки записываются в список баз).</summary>
    public CatalogSortMode SortMode { get; set; } = CatalogSortMode.Name;

    public AfterLaunchAction AfterLaunch { get; set; } = AfterLaunchAction.Nothing;

    /// <summary>Запретить повторный запуск: второй экземпляр не открывается, а показывает уже работающий лаунчер.</summary>
    public bool SingleInstance { get; set; }

    /// <summary>Свёрнутое окно убирается с панели задач в область уведомлений (трей).</summary>
    public bool MinimizeToTray { get; set; }

    public WindowPlacement? Window { get; set; }

    /// <summary>Свёрнутые папки дерева (по полному пути). Новые папки раскрыты.</summary>
    public List<string> CollapsedFolders { get; set; } = [];

    public bool ShowDetails { get; set; } = true;

    /// <summary>Кнопки «1С: Предприятие» и «Конфигуратор» в строках списка баз (у строки под мышью и выделенной).</summary>
    public bool ShowRowLaunchButtons { get; set; } = true;

    /// <summary>Где в строке стоят кнопки запуска: справа (у края колонки наименования) или слева от наименования.</summary>
    public RowLaunchPlacement RowLaunchPlacement { get; set; } = RowLaunchPlacement.Right;

    /// <summary>Кнопки запуска 1С справа от списка баз, над свойствами базы.</summary>
    public bool ShowSideLaunchButtons { get; set; } = true;

    /// <summary>
    /// Строка базы в две строки: наименование и кнопки запуска, под ними — платформа, режим запуска и последний запуск
    /// (вместо колонок справа).
    /// </summary>
    public bool TwoLineRows { get; set; }

    /// <summary>Зелёная точка справа от наименования у баз, открытых в 1С текущим пользователем.</summary>
    public bool HighlightRunningBases { get; set; } = true;

    /// <summary>Где панель команд: сверху или слева.</summary>
    public ToolbarPlacement ToolbarPlacement { get; set; } = ToolbarPlacement.Top;

    /// <summary>Панель команд слева показана (кнопка в левом верхнем углу; сверху панель видна всегда).</summary>
    public bool ShowSideToolbar { get; set; } = true;

    /// <summary>Панель навигации слева свёрнута в полосу значков (глобальное состояние, не входит в пресет).</summary>
    public bool NavigationCollapsed { get; set; }

    /// <summary>Свёрнутые разделы панели навигации: ключ раздела → свёрнут. Пусто — все развёрнуты.</summary>
    public Dictionary<string, bool> NavigationCollapsedSections { get; set; } = [];

    /// <summary>Строка меток под панелью инструментов (видна, если у баз есть метки).</summary>
    public bool ShowTagBar { get; set; }

    /// <summary>Чередование цвета строк списка баз и его заметность.</summary>
    public RowStripes RowStripes { get; set; } = RowStripes.Moderate;

    /// <summary>
    /// Переопределённые горячие клавиши: имя команды → сочетание в формате Avalonia («Ctrl+Shift+N», «F3»);
    /// пустая строка — сочетание снято. Команды, которых здесь нет, работают по умолчанию.
    /// </summary>
    public Dictionary<string, string> HotKeys { get; set; } = [];

    /// <summary>Ширина панели подробностей: меняется разделителем.</summary>
    public double DetailsWidth { get; set; } = UiSettings.DefaultDetailsWidth;

    /// <summary>
    /// Ширина колонок списка баз, заданная пользователем: имя колонки («Platform», «Mode», «LastLaunch») → ширина.
    /// Колонки, которых здесь нет, — ширины по умолчанию.
    /// </summary>
    public Dictionary<string, double> ColumnWidths { get; set; } = [];

    /// <summary>
    /// Активный пресет интерфейса: <c>builtin:…</c>, <c>custom:…</c> или <c>custom</c> — вид изменён вручную.
    /// </summary>
    public string PresetId { get; set; } = UiPresetCatalog.CustomPresetId;

    /// <summary>Свои пресеты интерфейса: имя, время, оформление. Встроенные живут в коде.</summary>
    public List<UiPreset> CustomPresets { get; set; } = [];

    public const double DefaultDetailsWidth = 340;
}

public sealed class LaunchSettings
{
    public PlatformArchitecture PreferredArchitecture { get; set; } = PlatformArchitecture.X64;

    public bool UseThickClientForFileBasesByDefault { get; set; }

    public LaunchOptions ToLaunchOptions() => new()
    {
        PreferredArchitecture = PreferredArchitecture,
        UseThickClientForFileBasesByDefault = UseThickClientForFileBasesByDefault,
    };
}

/// <summary>Сетевые источники и проверки.</summary>
public sealed class NetworkSettings
{
    /// <summary>Проверять в фоне, доступны ли базы: каталог файловой базы, порт сервера, веб-сервер.</summary>
    public bool CheckAvailability { get; set; } = true;

    /// <summary>
    /// Адрес сервиса «ПУСК» из прежних версий (отдельная настройка). Читается только для переноса в
    /// <see cref="LauncherSettings.AdminTools"/> (<see cref="LauncherSettings.MigratePuskUrl"/>), после него — пусто.
    /// </summary>
    public string? PuskUrl { get; set; }

    /// <summary>Адрес http или https; иначе <c>null</c>.</summary>
    public static Uri? ParseWebUrl(string? text) =>
        Uri.TryCreate(text?.Trim(), UriKind.Absolute, out var url) && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps)
            ? url
            : null;
}

/// <summary>Очистка кэша баз.</summary>
public sealed class CacheSettings
{
    /// <summary>Удалять и каталог Roaming — локальные настройки пользователя для базы (только Windows).</summary>
    public bool IncludeRoaming { get; set; }
}

/// <summary>Настройки автоматических резервных копий.</summary>
public sealed class BackupSettings
{
    /// <summary>Перед восстановлением автоматически сохранять текущие настройки, список и значки.</summary>
    public bool BeforeRestore { get; set; } = true;

    /// <summary>Раз в неделю создавать копию настроек, списка и значков.</summary>
    public bool Weekly { get; set; }

    /// <summary>Сколько последних копий хранить в папке «settings-backups».</summary>
    public int Keep { get; set; } = 10;
}

public sealed class ListExchangeSettings
{
    /// <summary>Параметры запуска баз и групп.</summary>
    public bool IncludeLaunchParameters { get; set; } = true;

    /// <summary>Избранное, версии платформы, проекты 1C:EDT.</summary>
    public bool IncludeBaseSettings { get; set; } = true;

    /// <summary>Имена пользователей (пароли не сохраняются никогда).</summary>
    public bool IncludeUserNames { get; set; }
}

/// <summary>Все настройки лаунчера: хранятся в JSON в каталоге приложения.</summary>
public sealed class LauncherSettings
{
    public const int CurrentFormatVersion = 1;

    /// <summary>Версия формата файла — для будущих миграций.</summary>
    public int FormatVersion { get; set; } = CurrentFormatVersion;

    public List<InfoBaseRef> Favorites { get; set; } = [];

    /// <summary>История, новые записи — в конце.</summary>
    public List<LaunchHistoryEntry> History { get; set; } = [];

    public List<PlatformVersionOverride> PlatformOverrides { get; set; } = [];

    public List<InfoBaseLaunchProfile> InfoBaseProfiles { get; set; } = [];

    public List<FolderLaunchProfile> FolderProfiles { get; set; } = [];

    /// <summary>Метки баз: каталог (имя, цвет) — в порядке создания.</summary>
    public List<TagDefinition> Tags { get; set; } = [];

    public bool HasCustomTagOrder { get; set; }

    /// <summary>Какие метки у каких баз.</summary>
    public List<InfoBaseTagSet> InfoBaseTags { get; set; } = [];

    /// <summary>Свои шаблоны параметров — в дополнение к встроенным.</summary>
    public List<ParameterTemplate> ParameterTemplates { get; set; } = [];

    /// <summary>Средства администрирования: веб-сервисы и программы (вкладка настроек «Средства администрирования»).</summary>
    public List<AdminTool> AdminTools { get; set; } = [];

    public UiSettings Ui { get; set; } = new();

    public LaunchSettings Launch { get; set; } = new();

    public CacheSettings Cache { get; set; } = new();

    public NetworkSettings Network { get; set; } = new();

    /// <summary>Обновление лаунчера из релизов GitHub.</summary>
    public UpdateSettings Updates { get; set; } = new();

    /// <summary>Проекты 1C:EDT в списке баз.</summary>
    public EdtSettings Edt { get; set; } = new();

    /// <summary>Сохранение списка баз в файл JSON.</summary>
    public ListExchangeSettings ListExchange { get; set; } = new();

    /// <summary>Автоматические резервные копии настроек.</summary>
    public BackupSettings Backups { get; set; } = new();

    /// <summary>Название инструмента, в который переносится прежний адрес «ПУСК».</summary>
    public const string PuskToolName = "Панель управления сервисами и компонентами";

    /// <summary>
    /// Перенести прежнюю настройку «Адрес сервиса ПУСК» в инструменты: первым, со значком «ПУСК», если такого адреса
    /// среди инструментов ещё нет. Неверный адрес отбрасывается — он и раньше не показывался.
    /// </summary>
    /// <returns><c>true</c> — настройки изменились, их нужно сохранить.</returns>
    public bool MigratePuskUrl()
    {
        if (Network.PuskUrl is null)
        {
            return false;
        }

        if (NetworkSettings.ParseWebUrl(Network.PuskUrl) is { } url
            && !AdminTools.Any(t => AdminToolTarget.WebUrl(t.Target) == url))
        {
            var name = AdminTools.Any(t => string.Equals(t.Name, PuskToolName, StringComparison.OrdinalIgnoreCase)) ? "ПУСК" : PuskToolName;
            AdminTools.Insert(0, new AdminTool { Name = name, Target = Network.PuskUrl.Trim(), Icon = AdminToolIcon.BuiltIn("pusk") });
        }

        Network.PuskUrl = null;
        return true;
    }
}



