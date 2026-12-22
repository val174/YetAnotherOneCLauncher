using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using YetAnotherOneCLauncher.App.Services;
using YetAnotherOneCLauncher.Core.Availability;
using YetAnotherOneCLauncher.Core.Catalog;
using YetAnotherOneCLauncher.Core.Editing;
using YetAnotherOneCLauncher.Core.Launching;
using YetAnotherOneCLauncher.Core.Model;
using YetAnotherOneCLauncher.Core.Parsing;
using YetAnotherOneCLauncher.Core.Platforms;
using YetAnotherOneCLauncher.Core.Search;
using YetAnotherOneCLauncher.Core.Settings;
using YetAnotherOneCLauncher.Platform;
using YetAnotherOneCLauncher.Platform.Abstractions;

namespace YetAnotherOneCLauncher.App.ViewModels;

/// <summary>Вариант выбора версии платформы для базы; <see cref="Version"/> = <c>null</c> — как в списке.</summary>
public sealed record PlatformChoice(string Label, string? Version)
{
    public override string ToString() => Label;
}

/// <summary>Колонки списка баз с изменяемой шириной (наименование занимает остальное место).</summary>
public enum ListColumn
{
    Platform,
    Mode,
    LastLaunch,
}

/// <summary>Какие базы показаны в главном окне.</summary>
public enum BaseListFilter
{
    All,
    Recent,
    Favorites,

    /// <summary>Только проекты 1C:EDT (из EDT Start).</summary>
    EdtProjects,
}

/// <summary>
/// Главное окно: дерево или список баз, быстрый поиск, избранное и недавние, подробности и запуск.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    /// <summary>Сколько баз показывать в «Недавних».</summary>
    public const int RecentCount = 10;

    private const string FolderKeyPrefix = "folder:";
    private const string FavoritesFolderKey = ":favorites";
    // Надбавки меньше разрыва между «начало имени» и «начало слова» (20): точность совпадения важнее.
    private const int FavoriteSearchBoost = 12;
    private const int MaxUsageSearchBoost = 5;

    private static readonly PlatformChoice AsInListChoice = new("Как в списке баз", null);

    private readonly InfoBaseCatalogLoader _loader;
    private readonly LaunchCoordinator _launcher;
    private readonly UserSettingsService _settings;
    private readonly IDialogService _dialogs;
    private readonly IClipboardService _clipboard;
    private readonly IWindowService _window;
    private readonly IThemeService _theme;
    private readonly IProcessLauncher _processLauncher;
    private readonly ILogger _logger;
    private readonly IPlatformPaths? _paths;
    private readonly IPlatformLocator? _locator;
    private readonly IFileDialogService _files;
    private readonly IAdminToolIconSource? _toolIcons;
    private readonly IDebuggerProfileService _debugProfiles;
    private readonly PersonalListStore? _store;
    private readonly IListChangeWatcher? _watcher;
    private readonly ICredentialStore? _credentials;
    private readonly ICacheUsageProbe? _cacheUsage;
    private readonly AvailabilityChecker? _availabilityChecker;
    private readonly IJumpList? _jumpList;
    private readonly ILaunchRequestChannel? _launchChannel;
    private readonly IClusterConsole _clusterConsole;

    /// <summary>Резервные копии: общий список для окна настроек и фоновой еженедельной копии.</summary>
    public BackupsViewModel Backups { get; }

    /// <summary>Профили общих настроек конфигуратора 1С: сохранить, обновить снимок и применить.</summary>
    public ConfiguratorProfilesViewModel ConfiguratorProfiles { get; }

    private readonly StartupCatalog? _startupCatalog;
    private readonly SynchronizationContext? _uiContext;

    private readonly List<InfoBaseViewModel> _bases = [];
    private InfoBaseCatalog? _catalog;
    private IReadOnlyList<PlatformInstallation> _installations = [];
    private IReadOnlyList<string> _platformWarnings = [];
    private bool _watching;
    private string? _starterDefaultVersion;
    private bool _suppressSettingsSync = true;

    public MainWindowViewModel(
        InfoBaseCatalogLoader loader,
        LaunchCoordinator launcher,
        UserSettingsService settings,
        IDialogService dialogs,
        IClipboardService clipboard,
        IWindowService window,
        IThemeService theme,
        IProcessLauncher processLauncher,
        IFileDialogService files,
        ILogger<MainWindowViewModel> logger,
        IPlatformPaths? paths = null,
        IPlatformLocator? locator = null,
        PersonalListStore? store = null,
        IListChangeWatcher? watcher = null,
        ICredentialStore? credentials = null,
        ICacheUsageProbe? cacheUsage = null,
        AvailabilityChecker? availabilityChecker = null,
        IJumpList? jumpList = null,
        ILaunchRequestChannel? launchChannel = null,
        StartupOptions? startup = null,
        IClusterConsole? clusterConsole = null,
        StartupCatalog? startupCatalog = null,
        IAdminToolIconSource? toolIcons = null,
        IUpdateService? updates = null,
        IEdtProjects? edt = null,
        IDebuggerProfileService? debugProfiles = null)
    {
        _toolIcons = toolIcons;
        _updates = updates;
        _edt = edt;
        _debugProfiles = debugProfiles ?? new DebuggerProfileService();
        _files = files;
        _store = store;
        _watcher = watcher;
        _credentials = credentials;
        _cacheUsage = cacheUsage;
        _availabilityChecker = availabilityChecker;
        _jumpList = jumpList;
        _launchChannel = launchChannel;
        _clusterConsole = clusterConsole ?? new NoClusterConsole();
        _startupCatalog = startupCatalog;
        _pendingLaunchKey = startup?.LaunchIdentityKey;
        _uiContext = SynchronizationContext.Current;
        _loader = loader;
        _launcher = launcher;
        _settings = settings;
        _dialogs = dialogs;
        _clipboard = clipboard;
        _window = window;
        _theme = theme;
        _processLauncher = processLauncher;
        _logger = logger;
        _paths = paths;
        _locator = locator;
        Backups = new BackupsViewModel(paths, settings, dialogs, files, processLauncher);
        ConfiguratorProfiles = new ConfiguratorProfilesViewModel(paths, cacheUsage, dialogs, files, processLauncher);

        var ui = settings.Settings.Ui;
        IsTreeMode = ui.ViewMode == CatalogViewMode.Tree;
        IsSortedByName = ui.SortMode != CatalogSortMode.Custom;
        ThemeIndex = (int)ui.Theme;
        DarkShadeIndex = (int)ui.DarkShade;
        LightShadeIndex = (int)ui.LightShade;
        AfterLaunchIndex = (int)ui.AfterLaunch;
        SingleInstance = ui.SingleInstance;
        MinimizeToTray = ui.MinimizeToTray;
        IconStyleIndex = Math.Max(0, Array.IndexOf(IconStyles, ui.IconStyle));
        ShowDetails = ui.ShowDetails;
        ShowRowLaunchButtons = ui.ShowRowLaunchButtons;
        RowLaunchPlacementIndex = ui.RowLaunchPlacement == RowLaunchPlacement.Left ? 1 : 0;
        ShowSideLaunchButtons = ui.ShowSideLaunchButtons;
        TwoLineRows = ui.TwoLineRows;
        RowStripesIndex = (int)ui.RowStripes;
        HighlightRunning = ui.HighlightRunningBases;
        ShowTagBar = ui.ShowTagBar;
        ToolbarPlacementIndex = (int)ui.ToolbarPlacement;
        ShowSideToolbar = ui.ShowSideToolbar;
        NavigationCollapsed = ui.NavigationCollapsed;
        UseThickClientForFileBases = settings.Settings.Launch.UseThickClientForFileBasesByDefault;
        CheckAvailability = settings.Settings.Network.CheckAvailability;
        // Прежняя настройка «Адрес сервиса ПУСК» — теперь инструмент в «Средствах администрирования».
        if (settings.Settings.MigratePuskUrl())
        {
            settings.RequestSave();
        }

        HotKeys = HotKeyMap.FromSettings(ui.HotKeys);
        Link = CreateLinkModel(new DetectedConnection());
        _suppressSettingsSync = false;
    }

    public ObservableCollection<TreeNodeViewModel> TreeItems { get; } = [];

    public ObservableCollection<CatalogListItemViewModel> ListItems { get; } = [];

    public IReadOnlyList<string> ThemeNames { get; } = ["Как в системе", "Светлая", "Тёмная"];

    /// <summary>Стили значков в порядке списка «Стиль значков».</summary>
    private static readonly IconStyle[] IconStyles = [IconStyle.Flat, IconStyle.Plate];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IconStyle))]
    public partial int IconStyleIndex { get; set; }

    /// <summary>Стиль значков окна: наследуется всеми значками (<see cref="Controls.ToolIcon"/>).</summary>
    public IconStyle IconStyle => IconStyleIndex >= 0 && IconStyleIndex < IconStyles.Length ? IconStyles[IconStyleIndex] : IconStyle.Flat;

    partial void OnIconStyleIndexChanged(int value)
    {
        if (_suppressSettingsSync)
        {
            return;
        }

        _settings.Settings.Ui.IconStyle = IconStyle;
        _settings.RequestSave();
    }

    /// <summary>Все загруженные базы.</summary>
    public IReadOnlyList<InfoBaseViewModel> InfoBases => _bases;

    public const double MinDetailsWidth = 260;
    public const double MaxDetailsWidth = 700;

    /// <summary>Ширина панели подробностей: задаёт разделитель, запоминается в настройках.</summary>
    public double DetailsWidth
    {
        get => Math.Clamp(
            double.IsFinite(_settings.Settings.Ui.DetailsWidth) ? _settings.Settings.Ui.DetailsWidth : UiSettings.DefaultDetailsWidth,
            MinDetailsWidth,
            MaxDetailsWidth);
        set
        {
            var width = Math.Round(Math.Clamp(value, MinDetailsWidth, MaxDetailsWidth));
            if (width != _settings.Settings.Ui.DetailsWidth)
            {
                _settings.Settings.Ui.DetailsWidth = width;
                _settings.RequestSave();
                OnPropertyChanged();
            }
        }
    }

    public const double MinColumnWidth = 50;
    public const double MaxColumnWidth = 400;

    /// <summary>Ширина колонок списка баз по умолчанию.</summary>
    public static double DefaultColumnWidth(ListColumn column) => column switch
    {
        ListColumn.Platform => 120,
        ListColumn.Mode => 100,
        _ => 130,
    };

    public double PlatformColumnWidth => ColumnWidth(ListColumn.Platform);

    public double ModeColumnWidth => ColumnWidth(ListColumn.Mode);

    public double LastLaunchColumnWidth => ColumnWidth(ListColumn.LastLaunch);

    /// <summary>Ширина колонки: заданная пользователем (в допустимых пределах) или по умолчанию.</summary>
    public double ColumnWidth(ListColumn column) =>
        _settings.Settings.Ui.ColumnWidths.TryGetValue(column.ToString(), out var width) && double.IsFinite(width)
            ? Math.Clamp(width, MinColumnWidth, MaxColumnWidth)
            : DefaultColumnWidth(column);

    /// <summary>Задать ширину колонки (перетаскивание границы в заголовке); <c>null</c> — вернуть по умолчанию.</summary>
    public void SetColumnWidth(ListColumn column, double? width)
    {
        var widths = _settings.Settings.Ui.ColumnWidths;
        var key = column.ToString();
        if (width is { } value && Math.Round(Math.Clamp(value, MinColumnWidth, MaxColumnWidth)) is var rounded
            && rounded != DefaultColumnWidth(column))
        {
            if (widths.TryGetValue(key, out var old) && old == rounded)
            {
                return;
            }

            widths[key] = rounded;
        }
        else if (!widths.Remove(key))
        {
            return;
        }

        _settings.RequestSave();
        OnPropertyChanged(column switch
        {
            ListColumn.Platform => nameof(PlatformColumnWidth),
            ListColumn.Mode => nameof(ModeColumnWidth),
            _ => nameof(LastLaunchColumnWidth),
        });
    }

    /// <summary>Положение окна: читает и пишет представление.</summary>
    public WindowPlacement? WindowPlacement
    {
        get => _settings.Settings.Ui.Window;
        set
        {
            _settings.Settings.Ui.Window = value;
            _settings.RequestSave();
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearch), nameof(ShowTree), nameof(ShowList), nameof(EmptyListText),
        nameof(CanSwitchTreeView), nameof(IsTreeViewActive), nameof(IsListViewActive))]
    public partial string SearchText { get; set; } = string.Empty;

    /// <summary>«2 из 4» рядом с полем поиска; пусто, когда поиск не задан.</summary>
    [ObservableProperty]
    public partial string SearchCounterText { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTree), nameof(ShowList), nameof(IsTreeViewActive), nameof(IsListViewActive))]
    public partial bool IsTreeMode { get; set; }

    /// <summary>
    /// Что показано (переключатель «Все базы / Недавние / Избранное»). Недавние и избранное — плоским списком
    /// (недавние — в порядке запусков, избранное — по наименованию), поиск — среди них.
    /// Добавлять, удалять и переставлять записи там нельзя; остальное — как в общем списке.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(ShowTree), nameof(ShowList), nameof(IsAllBasesMode), nameof(IsRecentMode), nameof(IsFavoritesMode), nameof(IsEdtProjectsMode), nameof(ListFilterPosition),
        nameof(CanEditList), nameof(EmptyListText), nameof(CanSwitchTreeView), nameof(IsTreeViewActive), nameof(IsListViewActive))]
    [NotifyCanExecuteChangedFor(
        nameof(AddBaseCommand), nameof(DuplicateCommand), nameof(AddFolderCommand), nameof(ImportCommand), nameof(DeleteCommand),
        nameof(MoveUpCommand), nameof(MoveDownCommand), nameof(SortFolderByNameCommand), nameof(ToggleViewModeCommand), nameof(ToggleSortCommand))]
    public partial BaseListFilter ListFilter { get; set; }

    // Положения переключателя: установка в true выбирает режим, снятие игнорируется (его снимает выбор другого).
    public bool IsAllBasesMode
    {
        get => ListFilter == BaseListFilter.All;
        set => SelectFilter(BaseListFilter.All, value);
    }

    public bool IsRecentMode
    {
        get => ListFilter == BaseListFilter.Recent;
        set => SelectFilter(BaseListFilter.Recent, value);
    }

    public bool IsFavoritesMode
    {
        get => ListFilter == BaseListFilter.Favorites;
        set => SelectFilter(BaseListFilter.Favorites, value);
    }

    public bool IsEdtProjectsMode
    {
        get => ListFilter == BaseListFilter.EdtProjects;
        set => SelectFilter(BaseListFilter.EdtProjects, value);
    }

    private void SelectFilter(BaseListFilter filter, bool selected)
    {
        if (selected)
        {
            ListFilter = filter;
        }
    }

    /// <summary>Дерево: по наименованию (по умолчанию) или свой порядок из списка баз.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SortToolTip))]
    public partial bool IsSortedByName { get; set; }

    public string SortToolTip => IsSortedByName
        ? "Упорядочено по наименованию. Нажмите — свой порядок из списка баз. "
          + "Если переставить базу вручную, этот порядок сохранится в списке баз."
        : "Свой порядок из списка баз. Нажмите — упорядочить по наименованию.";

    public bool HasSearch => !string.IsNullOrWhiteSpace(SearchText);

    /// <summary>Дерево — только для всех баз и без поиска; результаты поиска, недавние и избранное — списком.</summary>
    public bool ShowTree => IsTreeMode && !HasSearch && !ShowLinkCard && IsAllBasesMode && !HasTagFilter && SourceFilter == BaseSourceFilter.All;

    public bool ShowList => !ShowTree && !ShowLinkCard;

    [ObservableProperty]
    public partial TreeNodeViewModel? SelectedTreeItem { get; set; }

    [ObservableProperty]
    public partial CatalogListItemViewModel? SelectedListItem { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(ShowNoSelectionHint), nameof(IsBasePropertiesVisible), nameof(SelectedBaseEdtProject), nameof(HasSelectedBaseEdtProject),
        nameof(SelectedBaseEdtButtonText), nameof(SelectedBaseEdtProjectText), nameof(ShowOpenInEdtMenu),
        nameof(IsDefaultEnterprise), nameof(IsDefaultDesigner), nameof(DefaultLaunchModeCaption),
        nameof(IsFallbackPlatformAvailable), nameof(FallbackPlatformActionText),
        nameof(CanChangeSelectedBaseServer))]
    [NotifyCanExecuteChangedFor(
        nameof(LaunchEnterpriseCommand),
        nameof(LaunchDesignerCommand),
        nameof(LaunchDefaultCommand),
        nameof(LaunchOnFallbackPlatformCommand),
        nameof(LaunchWithParametersCommand),
        nameof(LaunchEnterpriseWithParametersCommand),
        nameof(LaunchDesignerWithParametersCommand),
        nameof(EditLaunchSettingsCommand),
        nameof(ClearCacheCommand),
        nameof(ClearCacheAndLaunchCommand),
        nameof(OpenLocalCacheCommand),
        nameof(OpenRoamingCacheCommand),
        nameof(ToggleFavoriteCommand),
        nameof(CopyConnectionStringCommand),
        nameof(OpenBaseFolderCommand),
        nameof(EditCommand),
        nameof(EditAsTextCommand),
        nameof(DeleteCommand),
        nameof(MoveUpCommand),
        nameof(MoveDownCommand),
        nameof(SortFolderByNameCommand),
        nameof(CopyToPersonalCommand),
        nameof(DuplicateCommand),
        nameof(OpenInEdtCommand),
        nameof(ExportCommand),
        nameof(ExportSelectionJsonCommand))]
    public partial InfoBaseViewModel? SelectedInfoBase { get; private set; }

    public bool HasSelection => SelectedInfoBase is not null;

    /// <summary>Выделенная обычная папка дерева (не «Избранное»).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EditCommand), nameof(EditAsTextCommand), nameof(DeleteCommand), nameof(MoveUpCommand), nameof(MoveDownCommand), nameof(SortFolderByNameCommand), nameof(ExportCommand), nameof(ExportSelectionJsonCommand), nameof(EditLaunchSettingsCommand))]
    public partial FolderNodeViewModel? SelectedFolder { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanLaunchLink))]
    [NotifyCanExecuteChangedFor(
        nameof(LaunchEnterpriseCommand),
        nameof(LaunchDesignerCommand),
        nameof(LaunchDefaultCommand),
        nameof(LaunchOnFallbackPlatformCommand),
        nameof(LaunchWithParametersCommand),
        nameof(LaunchEnterpriseWithParametersCommand),
        nameof(LaunchDesignerWithParametersCommand),
        nameof(ClearCacheAndLaunchCommand),
        nameof(LaunchLinkEnterpriseCommand),
        nameof(LaunchLinkDesignerCommand))]
    public partial bool IsLaunching { get; private set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial string StatusText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string WarningsText { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarnings), nameof(HasStatusWarnings), nameof(StatusWarningCount))]
    public partial int WarningCount { get; private set; }

    public bool HasWarnings => WarningCount > 0;

    /// <summary>Предупреждения и недоступные базы одним счётчиком в строке состояния.</summary>
    public int StatusWarningCount => WarningCount + UnavailableCount;

    public bool HasStatusWarnings => StatusWarningCount > 0;

    /// <summary>Поиск ничего не нашёл.</summary>
    [ObservableProperty]
    public partial bool ShowNothingFound { get; private set; }

    [ObservableProperty]
    public partial string PlatformsText { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlatformStatusText))]
    public partial int PlatformCount { get; private set; }

    public string PlatformStatusText => PlatformCount switch
    {
        1 => "1 платформа",
        >= 2 and <= 4 => $"{PlatformCount} платформы",
        _ => $"{PlatformCount} платформ",
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSystemTheme), nameof(IsLightTheme), nameof(IsDarkTheme), nameof(ThemeToolTip))]
    public partial int ThemeIndex { get; set; }

    public bool IsSystemTheme => ThemeIndex == (int)ThemeMode.System;

    public bool IsLightTheme => ThemeIndex == (int)ThemeMode.Light;

    public bool IsDarkTheme => ThemeIndex == (int)ThemeMode.Dark;

    public string ThemeToolTip => (ThemeMode)ThemeIndex switch
    {
        ThemeMode.Light => "Тема: светлая. Нажмите — тёмная",
        ThemeMode.Dark => "Тема: тёмная. Нажмите — как в системе",
        _ => "Тема: как в системе. Нажмите — светлая",
    };

    /// <summary>Оттенок светлой темы («Внешний вид»): в порядке <see cref="LightShade"/>.</summary>
    [ObservableProperty]
    public partial int LightShadeIndex { get; set; }

    /// <summary>Оттенок тёмной темы («Внешний вид»): в порядке <see cref="DarkShade"/>.</summary>
    [ObservableProperty]
    public partial int DarkShadeIndex { get; set; }

    partial void OnLightShadeIndexChanged(int value) => OnShadeChanged();

    partial void OnDarkShadeIndexChanged(int value) => OnShadeChanged();

    private void OnShadeChanged()
    {
        if (_suppressSettingsSync)
        {
            return;
        }

        var light = Enum.IsDefined((LightShade)LightShadeIndex) ? (LightShade)LightShadeIndex : LightShade.White;
        var dark = Enum.IsDefined((DarkShade)DarkShadeIndex) ? (DarkShade)DarkShadeIndex : DarkShade.Graphite;
        _settings.Settings.Ui.LightShade = light;
        _settings.Settings.Ui.DarkShade = dark;
        _theme.ApplyShades(light, dark);
        _settings.RequestSave();
    }


    /// <summary>Кнопка темы: как в системе → светлая → тёмная → как в системе.</summary>
    [RelayCommand]
    private void CycleTheme() => ThemeIndex = (ThemeIndex + 1) % ThemeNames.Count;

    [RelayCommand]
    private Task ShowAboutAsync() =>
        _dialogs.ShowAboutAsync(new AboutViewModel { CheckForUpdatesCommand = CanCheckForUpdates ? CheckForUpdatesCommand : null });

    [ObservableProperty]
    public partial int AfterLaunchIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRightPanel))]
    public partial bool ShowDetails { get; set; }

    /// <summary>Кнопки запуска в строках списка баз.</summary>
    [ObservableProperty]
    public partial bool ShowRowLaunchButtons { get; set; }

    /// <summary>Место кнопок запуска в строке: 0 — справа, 1 — слева от наименования (<see cref="RowLaunchPlacement"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRowLaunchLeft))]
    public partial int RowLaunchPlacementIndex { get; set; }

    /// <summary>В строке слева от наименования — одна кнопка ▶ (видна всегда) с меню режимов запуска.</summary>
    public bool IsRowLaunchLeft => RowLaunchPlacementIndex == (int)RowLaunchPlacement.Left;

    /// <summary>Кнопки запуска справа от списка, над свойствами базы.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRightPanel))]
    public partial bool ShowSideLaunchButtons { get; set; }

    /// <summary>Строки списка баз в две строки: платформа, режим и последний запуск — под наименованием, колонок нет.</summary>
    [ObservableProperty]
    public partial bool TwoLineRows { get; set; }

    /// <summary>Чередование цвета строк списка баз, в порядке <see cref="RowStripes"/>: не использовать, едва заметно, умеренно, заметно.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStripeSubtle), nameof(IsStripeModerate), nameof(IsStripeStrong))]
    public partial int RowStripesIndex { get; set; }

    // Классы окна stripeSubtle, stripeModerate, stripeStrong: цвет подложки чётных строк.
    public bool IsStripeSubtle => RowStripesIndex == (int)RowStripes.Subtle;

    public bool IsStripeModerate => RowStripesIndex == (int)RowStripes.Moderate;

    public bool IsStripeStrong => RowStripesIndex == (int)RowStripes.Strong;

    /// <summary>Правой панели есть что показать: кнопки запуска или свойства. Нет — колонка убирается.</summary>
    public bool ShowRightPanel => ShowDetails;

    /// <summary>Запретить повторный запуск: действует со следующего запуска лаунчера.</summary>
    [ObservableProperty]
    public partial bool SingleInstance { get; set; }

    /// <summary>Сворачивать в трей: окно прячется с панели задач, в области уведомлений — значок лаунчера.</summary>
    [ObservableProperty]
    public partial bool MinimizeToTray { get; set; }

    [ObservableProperty]
    public partial bool UseThickClientForFileBases { get; set; }

    /// <summary>Первая загрузка при открытии окна.</summary>
    public async Task InitializeAsync()
    {
        _theme.Apply((ThemeMode)ThemeIndex);
        _theme.ApplyShades((LightShade)LightShadeIndex, (DarkShade)DarkShadeIndex);
        await ReloadAsync();

        if (_watcher is not null && _paths is not null && !_watching)
        {
            _watching = true;
            _watcher.Changed += OnListFileChanged;
            _watcher.Start(_paths.PersonalInfoBaseListPath, _paths.StarterConfigPaths);
        }

        // Щелчок по базе в списке переходов Windows, когда лаунчер уже открыт.
        _launchChannel?.Start(OnLaunchRequest);
        StartRunningWatch();
        StartUpdateChecks();
        _ = Backups.EnsureWeeklyAsync();
    }

    /// <summary>Сохранить всё при закрытии окна.</summary>
    public Task ShutdownAsync()
    {
        StopRunningWatch();
        StopUpdateChecks();
        return _settings.FlushAsync();
    }

    [RelayCommand]
    private async Task ReloadAsync()
    {
        IsLoading = true;
        StatusText = "Загрузка…";
        try
        {
            if (_paths is null || _locator is null)
            {
                StatusText = PlatformServices.IsSupported ? "Пути 1С не заданы." : "Эта ОС пока не поддерживается.";
                return;
            }

            await LoadCatalogAsync(_paths, _locator);
        }
        catch (Exception ex)
        {
            LogReloadFailed(_logger, ex);
            StatusText = "Ошибка загрузки: " + ex.Message;
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>Показать загруженный каталог и платформы. Отдельно от загрузки — для тестов.</summary>
    internal void Apply(InfoBaseCatalog catalog, PlatformScanResult platforms)
    {
        LoadEdtCatalog();
        ApplyPlatforms(platforms, catalog.StarterConfig.DefaultVersion);
        ShowCatalog(catalog, CurrentSelectionKey());
        UpdateBaseEdtLinks();
        StartCacheScan();
        StartAvailabilityCheck();
        _ = OnCatalogLoadedAsync();
        MarkCatalogUpdated();
        StatusText = string.Empty;
    }

    /// <summary>Установленные платформы: с ними можно запускать базы и показывать колонку «Платформа».</summary>
    private void ApplyPlatforms(PlatformScanResult platforms, string? starterDefaultVersion)
    {
        _installations = platforms.Installations;
        _platformWarnings = platforms.Warnings;
        _starterDefaultVersion = starterDefaultVersion;

        PlatformCount = _installations.Count;
        PlatformsText = _installations.Count == 0
            ? "Установленные платформы 1С не найдены."
            : string.Join(Environment.NewLine, _installations.Select(DescribePlatform));
        if (_starterDefaultVersion is not null)
        {
            PlatformsText += $"{Environment.NewLine}Версия по умолчанию (1cestart.cfg): {_starterDefaultVersion}";
        }
    }

    /// <summary>«5 минут назад» у баз — заново (главное окно вызывает раз в минуту, пока оно развёрнуто).</summary>
    public void RefreshRelativeTimes()
    {
        var now = _settings.UserData.Time.GetUtcNow();
        foreach (var infoBase in _bases)
        {
            infoBase.RefreshRelativeTimes(now);
        }

        UpdateCatalogUpdatedText();
    }

    /// <summary>Показать каталог (после загрузки или правки) и выделить запись по ключу.</summary>
    private void ShowCatalog(InfoBaseCatalog catalog, string? selectionKey)
    {
        _catalog = catalog;
        foreach (var old in _bases)
        {
            old.PropertyChanged -= OnInfoBasePropertyChanged;
        }

        _bases.Clear();
        _bases.AddRange(catalog.InfoBases.Select(b => new InfoBaseViewModel(b, _settings.UserData)));
        AttachMultiSelectionToBases();
        UpdatePlatformColumn(_bases);

        var warnings = catalog.Warnings.Select(w => w.ToString())
            .Concat(_platformWarnings)
            .Concat(_settings.LoadWarning is { } w ? [w] : [])
            .ToList();
        WarningCount = warnings.Count;
        WarningsText = string.Join(Environment.NewLine, warnings);

        ApplyCacheReport();
        ApplyAvailability();
        ApplyRunning();
        RefreshTagFilters();
        RebuildTree();
        RebuildList();
        Reselect(selectionKey);
    }

    [RelayCommand(CanExecute = nameof(CanLaunch))]
    private Task LaunchEnterpriseAsync(InfoBaseViewModel? target) =>
        target is null && ShowLinkCard ? LaunchLinkAsync(LaunchMode.Enterprise) : LaunchAsync(target ?? SelectedInfoBase, LaunchMode.Enterprise);

    [RelayCommand(CanExecute = nameof(CanLaunch))]
    private Task LaunchDesignerAsync(InfoBaseViewModel? target) =>
        target is null && ShowLinkCard ? LaunchLinkAsync(LaunchMode.Designer) : LaunchAsync(target ?? SelectedInfoBase, LaunchMode.Designer);

    private bool CanLaunch(InfoBaseViewModel? target) =>
        !IsLaunching && ((target ?? SelectedInfoBase) is not null || (target is null && ShowLinkCard));

    [RelayCommand(CanExecute = nameof(HasTarget))]
    private void ToggleFavorite(InfoBaseViewModel? target)
    {
        target ??= SelectedInfoBase;
        if (target is null)
        {
            return;
        }

        var key = CurrentSelectionKey();
        _settings.UserData.SetFavorite(target.InfoBase, !target.IsFavorite);
        target.Refresh();
        _settings.RequestSave();
        StatusText = target.IsFavorite ? $"«{target.Name}» добавлена в избранное." : $"«{target.Name}» убрана из избранного.";

        RebuildTree();
        RebuildList();
        Reselect(key);
        NotifyMultiSelectionChanged();
    }

    [RelayCommand(CanExecute = nameof(HasTarget))]
    private async Task CopyConnectionStringAsync(InfoBaseViewModel? target)
    {
        target ??= SelectedInfoBase;
        if (target is null)
        {
            return;
        }

        await _clipboard.SetTextAsync(target.ConnectionString);
        StatusText = "Строка подключения скопирована.";
    }

    [RelayCommand(CanExecute = nameof(CanOpenBaseFolder))]
    private async Task OpenBaseFolderAsync(InfoBaseViewModel? target)
    {
        target ??= SelectedInfoBase;
        if (target?.InfoBase.Connection.FilePath is not { } path)
        {
            return;
        }

        try
        {
            _processLauncher.OpenFolder(path);
        }
        catch (LaunchFailedException ex)
        {
            await _dialogs.ShowMessageAsync("Каталог базы", ex.Message);
        }
    }

    /// <summary>Запустить стандартный стартер 1С (1cestart) — со своим списком баз и настройками.</summary>
    [RelayCommand(CanExecute = nameof(CanLaunchStarter))]
    private async Task LaunchStarterAsync()
    {
        const string title = "Стартер 1С";
        if (_paths is null)
        {
            return;
        }

        // Стандартные каталоги установки: в Windows — «Program Files\1cv8\common» и «Program Files (x86)\1cv8\common».
        var roots = _paths.DefaultPlatformInstallRoots;
        var names = _paths.PlatformExecutableNames;
        var found = StarterLocator.FindAll(roots, names);
        if (found.Count == 0)
        {
            await _dialogs.ShowMessageAsync(
                title,
                $"Стартер 1С ({names.StarterFileName}) не найден. Искали:\n" + string.Join('\n', StarterLocator.Candidates(roots, names)));
            return;
        }

        var path = found[0];
        if (found.Count > 1)
        {
            // Найдено несколько (64- и 32-разрядный) — какой запустить, решает пользователь.
            var choice = await _dialogs.ChooseAsync(
                title,
                "Найдено несколько стартеров 1С. Какой запустить?\n\n" + string.Join('\n', found),
                [.. found.Select(StarterLabel)]);
            if (choice is not { } index)
            {
                return;
            }

            path = found[index];
        }

        try
        {
            _processLauncher.StartProgram(path);
            StatusText = "Стартер 1С запущен.";
        }
        catch (LaunchFailedException ex)
        {
            await _dialogs.ShowMessageAsync(title, ex.Message);
        }
    }

    private bool CanLaunchStarter() => _paths is not null;

    /// <summary>Подпись варианта: каталог над «1cv8» («Program Files», «Program Files (x86)»).</summary>
    private static string StarterLabel(string path) =>
        Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(path)))) is { Length: > 0 } name ? name : path;

    private bool HasTarget(InfoBaseViewModel? target) => (target ?? SelectedInfoBase) is not null;

    private bool CanOpenBaseFolder(InfoBaseViewModel? target) => (target ?? SelectedInfoBase)?.IsFileBase == true;

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    [RelayCommand(CanExecute = nameof(IsAllBasesMode))]
    private void ToggleViewMode() => IsTreeMode = !IsTreeMode;

    /// <summary>Заголовок «Наименование»: по наименованию ↔ свой порядок.</summary>
    [RelayCommand(CanExecute = nameof(IsAllBasesMode))]
    private void ToggleSort() => IsSortedByName = !IsSortedByName;

    /// <summary>Показать только недавние базы.</summary>
    [RelayCommand]
    private void ShowRecent() => ListFilter = BaseListFilter.Recent;

    /// <summary>Показать только избранные базы.</summary>
    [RelayCommand]
    private void ShowFavorites() => ListFilter = BaseListFilter.Favorites;

    /// <summary>Вернуться к общему списку баз.</summary>
    [RelayCommand]
    private void ShowAllBases() => ListFilter = BaseListFilter.All;

    partial void OnListFilterChanged(BaseListFilter value)
    {
        var key = CurrentSelectionKey();
        RebuildList();
        Reselect(key);
        StatusText = value switch
        {
            BaseListFilter.Recent => "Показаны недавние базы.",
            BaseListFilter.Favorites => "Показаны избранные базы.",
            BaseListFilter.EdtProjects => "Показаны проекты 1C:EDT.",
            _ => string.Empty,
        };
    }

    partial void OnIsSortedByNameChanged(bool value)
    {
        if (_suppressSettingsSync)
        {
            return;
        }

        _settings.Settings.Ui.SortMode = value ? CatalogSortMode.Name : CatalogSortMode.Custom;
        _settings.RequestSave();
        var key = CurrentSelectionKey();
        RebuildTree();
        Reselect(key);
    }

    /// <summary>Развернуть все папки дерева, включая «Избранное». Состояние запоминается.</summary>
    [RelayCommand]
    private void ExpandAll() => SetExpanded(TreeItems, expanded: true);

    /// <summary>Свернуть все папки дерева.</summary>
    [RelayCommand]
    private void CollapseAll() => SetExpanded(TreeItems, expanded: false);

    private static void SetExpanded(IEnumerable<TreeNodeViewModel> nodes, bool expanded)
    {
        foreach (var folder in nodes.OfType<FolderNodeViewModel>())
        {
            folder.IsExpanded = expanded;
            SetExpanded(folder.Children, expanded);
        }
    }

    partial void OnSearchTextChanged(string value)
    {
        var key = CurrentSelectionKey();
        RebuildList();

        // При поиске выделяется лучший результат, чтобы Enter сразу его запускал.
        Reselect(HasSearch ? null : key);
    }

    partial void OnIsTreeModeChanged(bool value)
    {
        if (_suppressSettingsSync)
        {
            return;
        }

        _settings.Settings.Ui.ViewMode = value ? CatalogViewMode.Tree : CatalogViewMode.List;
        _settings.RequestSave();
        Reselect(CurrentSelectionKey());
    }

    partial void OnSelectedTreeItemChanged(TreeNodeViewModel? value)
    {
        if (ShowTree)
        {
            SelectedInfoBase = (value as BaseNodeViewModel)?.Base;
            SelectedFolder = value as FolderNodeViewModel is { Kind: FolderKind.Regular } folder ? folder : null;
            SelectedEdtProject = value as EdtProjectNodeViewModel;
        }
    }

    partial void OnSelectedListItemChanged(CatalogListItemViewModel? value)
    {
        if (ShowList)
        {
            SelectedInfoBase = (value as BaseListItemViewModel)?.Base;
            SelectedEdtProject = (value as EdtListItemViewModel)?.Project;
        }
    }

    /// <summary>Варианты платформы для «Запустить с параметрами»: как в списке баз и найденные версии.</summary>
    internal List<PlatformChoice> PlatformChoicesFor(InfoBaseViewModel target)
    {
        var choices = new List<PlatformChoice> { AsInListChoice };
        choices.AddRange(_installations.Select(i => i.Version).Distinct().OrderDescending()
            .Select(v => new PlatformChoice(v.ToString(), v.ToString())));
        if (target.PlatformVersionOverride is { } saved && choices.TrueForAll(c => c.Version != saved))
        {
            // Сохранённой версии больше нет среди установленных — показываем её, чтобы было видно, что выбрано.
            choices.Add(new PlatformChoice($"{saved} (не установлена)", saved));
        }

        return choices;
    }

    partial void OnThemeIndexChanged(int value)
    {
        if (_suppressSettingsSync)
        {
            return;
        }

        var theme = Enum.IsDefined((ThemeMode)value) ? (ThemeMode)value : ThemeMode.System;
        _settings.Settings.Ui.Theme = theme;
        _theme.Apply(theme);
        _settings.RequestSave();
    }

    partial void OnAfterLaunchIndexChanged(int value)
    {
        if (_suppressSettingsSync)
        {
            return;
        }

        _settings.Settings.Ui.AfterLaunch = Enum.IsDefined((AfterLaunchAction)value) ? (AfterLaunchAction)value : AfterLaunchAction.Nothing;
        _settings.RequestSave();
    }

    partial void OnSingleInstanceChanged(bool value)
    {
        if (_suppressSettingsSync)
        {
            return;
        }

        _settings.Settings.Ui.SingleInstance = value;
        _settings.RequestSave();
    }

    partial void OnMinimizeToTrayChanged(bool value)
    {
        if (_suppressSettingsSync)
        {
            return;
        }

        _settings.Settings.Ui.MinimizeToTray = value;
        _settings.RequestSave();
    }

    partial void OnShowDetailsChanged(bool value)
    {
        if (_suppressSettingsSync)
        {
            return;
        }

        _settings.Settings.Ui.ShowDetails = value;
        _settings.RequestSave();
    }

    partial void OnShowRowLaunchButtonsChanged(bool value)
    {
        if (_suppressSettingsSync)
        {
            return;
        }

        _settings.Settings.Ui.ShowRowLaunchButtons = value;
        _settings.RequestSave();
    }

    partial void OnRowLaunchPlacementIndexChanged(int value)
    {
        if (_suppressSettingsSync)
        {
            return;
        }

        _settings.Settings.Ui.RowLaunchPlacement = value == (int)RowLaunchPlacement.Left ? RowLaunchPlacement.Left : RowLaunchPlacement.Right;
        _settings.RequestSave();
    }

    partial void OnTwoLineRowsChanged(bool value)
    {
        if (_suppressSettingsSync)
        {
            return;
        }

        _settings.Settings.Ui.TwoLineRows = value;
        _settings.RequestSave();
    }

    partial void OnRowStripesIndexChanged(int value)
    {
        if (_suppressSettingsSync)
        {
            return;
        }

        _settings.Settings.Ui.RowStripes = (RowStripes)value;
        _settings.RequestSave();
    }

    partial void OnShowSideLaunchButtonsChanged(bool value)
    {
        if (_suppressSettingsSync)
        {
            return;
        }

        _settings.Settings.Ui.ShowSideLaunchButtons = value;
        _settings.RequestSave();
    }

    partial void OnUseThickClientForFileBasesChanged(bool value)
    {
        if (_suppressSettingsSync)
        {
            return;
        }

        _settings.Settings.Launch.UseThickClientForFileBasesByDefault = value;
        UpdatePlatformColumn(_bases);
        _settings.RequestSave();
    }

    private async Task LaunchAsync(InfoBaseViewModel? target, LaunchMode mode, OneOffLaunch? oneOff = null)
    {
        if (target is null || IsLaunching)
        {
            return;
        }

        IsLaunching = true;
        IsErrorToastVisible = false;
        try
        {
            var (request, credentialWarning) = BuildRequest(target, mode, oneOff);
            var outcome = await _launcher.LaunchAsync(
                request,
                _installations,
                _starterDefaultVersion,
                _settings.Settings.Launch.ToLaunchOptions(),
                question => _dialogs.ConfirmAsync("Нет нужной версии платформы", question, "Запустить"));

            if (outcome.Started)
            {
                StatusText = outcome.Message;
                if (credentialWarning is not null)
                {
                    StatusText += " " + credentialWarning;
                }

                OnLaunched(target, mode);
                _ = RefreshRunningAsync(); // точка — сразу, не дожидаясь очередного чтения процессов
            }
            else
            {
                StatusText = string.Empty;
                if (!outcome.Cancelled)
                {
                    ShowErrorToast("Не удалось запустить", outcome.Message);
                }
            }
        }
        catch (Exception ex)
        {
            LogLaunchCrashed(_logger, target.Name, ex);
            StatusText = string.Empty;
            ShowErrorToast("Не удалось запустить", ex.Message);
        }
        finally
        {
            IsLaunching = false;
        }
    }

    private void OnLaunched(InfoBaseViewModel target, LaunchMode mode)
    {
        _settings.UserData.RecordLaunch(target.InfoBase, mode);
        UpdateJumpList();
        target.Refresh();
        _settings.RequestSave();

        if (IsRecentMode)
        {
            var key = CurrentSelectionKey();
            RebuildList(); // запущенная база — наверх недавних
            Reselect(key);
        }

        switch (_settings.Settings.Ui.AfterLaunch)
        {
            case AfterLaunchAction.Minimize:
                _window.Minimize();
                break;
            case AfterLaunchAction.Close:
                _window.Close();
                break;
        }
    }

    private void RebuildTree()
    {
        TreeItems.Clear();
        NavigationFolders.Clear();
        if (_catalog is null)
        {
            return;
        }

        var collapsed = _settings.Settings.Ui.CollapsedFolders.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var byInfoBase = _bases.ToDictionary(b => b.InfoBase);

        var favorites = _bases.Where(b => b.IsFavorite).OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (favorites.Count > 0)
        {
            TreeItems.Add(SpecialFolder("Избранное", FavoritesFolderKey, FolderKind.Favorites, favorites, collapsed));
        }

        // Проекты 1C:EDT — под «Избранным», над папками списка.
        if (BuildEdtGroup(collapsed) is { } edtGroup)
        {
            TreeItems.Add(edtGroup);
        }

        // Недавние — не папкой в дереве, а отдельным режимом (IsRecentMode).
        foreach (var item in _catalog.BuildTree(IsSortedByName ? CatalogSortMode.Name : CatalogSortMode.Custom).Items)
        {
            TreeItems.Add(ToNode(item, byInfoBase, collapsed));
        }

        foreach (var folder in TreeItems.OfType<FolderNodeViewModel>().Where(f => f.Kind == FolderKind.Regular))
        {
            NavigationFolders.Add(folder);
        }

        UpdateTreeStripes();
        NotifyNavigationCounts();
    }

    private FolderNodeViewModel SpecialFolder(
        string name,
        string key,
        FolderKind kind,
        IEnumerable<InfoBaseViewModel> bases,
        HashSet<string> collapsed)
    {
        var folder = new FolderNodeViewModel(name, key, kind, !collapsed.Contains(key), OnFolderExpansionChanged);
        foreach (var infoBase in bases)
        {
            folder.Children.Add(new BaseNodeViewModel(infoBase));
        }

        return folder;
    }

    private TreeNodeViewModel ToNode(
        CatalogTreeItem item,
        Dictionary<InfoBase, InfoBaseViewModel> byInfoBase,
        HashSet<string> collapsed)
    {
        if (item is CatalogInfoBaseItem baseItem)
        {
            return new BaseNodeViewModel(byInfoBase[baseItem.InfoBase]);
        }

        var folderNode = (CatalogFolderNode)item;
        // Папку можно менять, если это запись личного списка или (без записи) в ней есть базы личного списка.
        var isEditable = folderNode.Folder is { } record
            ? !record.IsReadOnly
            : folderNode.DescendantInfoBases.Any(b => !b.IsReadOnly);
        var folder = new FolderNodeViewModel(
            folderNode.Name, folderNode.Path, FolderKind.Regular, !collapsed.Contains(folderNode.Path), OnFolderExpansionChanged)
        {
            Record = folderNode.Folder,
            IsEditable = isEditable,
        };
        foreach (var child in folderNode.Items)
        {
            folder.Children.Add(ToNode(child, byInfoBase, collapsed));
        }

        return folder;
    }

    private void OnFolderExpansionChanged(FolderNodeViewModel folder)
    {
        UpdateTreeStripes();
        var collapsed = _settings.Settings.Ui.CollapsedFolders;
        collapsed.RemoveAll(p => string.Equals(p, folder.Path, StringComparison.OrdinalIgnoreCase));
        if (!folder.IsExpanded)
        {
            collapsed.Add(folder.Path);
        }

        _settings.RequestSave();
    }

    /// <summary>
    /// Отметить чётные видимые строки дерева (для чередования цвета): по порядку показа, дети — только у развёрнутых папок.
    /// Пересчитывается после перестройки дерева и при сворачивании и разворачивании папки.
    /// </summary>
    private void UpdateTreeStripes()
    {
        var index = 0;
        void Mark(IEnumerable<TreeNodeViewModel> nodes)
        {
            foreach (var node in nodes)
            {
                node.IsStripe = index++ % 2 == 1;
                if (node is FolderNodeViewModel { IsExpanded: true } folder)
                {
                    Mark(folder.Children);
                }
            }
        }

        Mark(TreeItems);
    }

    private void RebuildList()
    {
        ListItems.Clear();
        SearchCounterText = string.Empty;
        ShowNothingFound = false;
        UpdateLinkState();
        if (ShowLinkCard)
        {
            return;
        }

        if (_catalog is null)
        {
            return;
        }

        // Ссылка на базу из списка: фильтр по ней, независимо от выбранного раздела и отбора.
        if (_linkMatches.Count > 0)
        {
            foreach (var infoBase in _linkMatches)
            {
                ListItems.Add(new BaseListItemViewModel(infoBase, [new TextSegment(infoBase.Name, false)], isStripe: ListItems.Count % 2 == 1));
            }

            SearchCounterText = $"{ListItems.Count} из {_bases.Count}";
            NotifyNavigationCounts();
            return;
        }

        // Режим «Проекты 1C:EDT» — только проекты (с поиском по ним).
        if (IsEdtProjectsMode)
        {
            AddEdtListItems();
            ShowNothingFound = ListItems.Count == 0;
            SearchCounterText = HasSearch ? $"{ListItems.Count} из {_edtCatalog.Projects.Count}" : string.Empty;
            NotifyNavigationCounts();
            return;
        }

        var byInfoBase = _bases.ToDictionary(b => b.InfoBase);
        var sourceBases = SourceFilter switch
        {
            BaseSourceFilter.Personal => _bases.Where(b => !b.InfoBase.IsReadOnly).ToList(),
            BaseSourceFilter.Common => _bases.Where(b => b.InfoBase.IsReadOnly).ToList(),
            _ => _bases,
        };
        // Недавние: последние запуски, свежие сверху; избранное — по наименованию; поиск — только среди них.
        List<InfoBase>? subset = ListFilter switch
        {
            BaseListFilter.Recent => _settings.UserData.Recent(_catalog.InfoBases, RecentCount)
                .Where(b => SourceFilter == BaseSourceFilter.All
                    || (SourceFilter == BaseSourceFilter.Personal && !b.IsReadOnly)
                    || (SourceFilter == BaseSourceFilter.Common && b.IsReadOnly))
                .ToList(),
            BaseListFilter.Favorites => sourceBases.Where(b => b.IsFavorite)
                .OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(b => b.InfoBase)
                .ToList(),
            _ => null,
        };

        // Отбор по меткам (строка меток и слова «#метка» в поиске) — внутри режима; поиск — среди отобранных.
        var (searchText, tagPrefixes) = TagNames.ParseSearch(SearchText);
        var byTags = HasTagFilter || tagPrefixes.Count > 0;
        if (byTags)
        {
            subset = (subset ?? [.. sourceBases.OrderByDescending(b => b.IsFavorite).ThenBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase).Select(b => b.InfoBase)])
                .Where(b => MatchesTags(byInfoBase[b], tagPrefixes))
                .ToList();
        }

        if (searchText.Length > 0)
        {
            var searchPool = subset ?? [.. sourceBases.Select(b => b.InfoBase)];
            foreach (var match in InfoBaseSearch.Search(searchPool, searchText, b => SearchBoost(byInfoBase[b])))
            {
                var infoBase = byInfoBase[match.InfoBase];
                ListItems.Add(new BaseListItemViewModel(infoBase, Segments(infoBase.Name, match.NameHighlights), isStripe: ListItems.Count % 2 == 1));
            }
        }
        else
        {
            var ordered = subset?.Select(b => byInfoBase[b])
                          ?? sourceBases.OrderByDescending(b => b.IsFavorite).ThenBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase);
            foreach (var infoBase in ordered)
            {
                ListItems.Add(new BaseListItemViewModel(infoBase, [new TextSegment(infoBase.Name, false)], isStripe: ListItems.Count % 2 == 1));
            }
        }

        // Поиск во «Всех базах» находит и проекты 1C:EDT — после баз.
        if (HasSearch && IsAllBasesMode && !byTags)
        {
            AddEdtListItems();
        }

        if (HasSearch)
        {
            var total = (subset?.Count ?? sourceBases.Count) + (IsAllBasesMode && !byTags ? _edtCatalog.Projects.Count : 0);
            SearchCounterText = $"{ListItems.Count} из {total}";
        }

        ShowNothingFound = ListItems.Count == 0 && (HasSearch || HasTagFilter || !IsAllBasesMode || !IsSourceAll);
        NotifyNavigationCounts();
    }

    /// <summary>Надпись на пустом списке: ничего не нашлось, ещё нет запусков или избранного.</summary>
    public string EmptyListText => HasSearch || HasTagFilter
        ? "Ничего не найдено"
        : ListFilter switch
        {
            BaseListFilter.Recent => "Недавних запусков пока нет",
            BaseListFilter.Favorites => "Избранных баз пока нет: добавьте базу в избранное из контекстного меню или звездой",
            BaseListFilter.EdtProjects => "Проектов 1C:EDT нет: их создают и добавляют в 1C:EDT Start",
            _ => "Ничего не найдено",
        };

    private static int SearchBoost(InfoBaseViewModel infoBase) =>
        (infoBase.IsFavorite ? FavoriteSearchBoost : 0) + Math.Min(infoBase.LaunchCount, MaxUsageSearchBoost);

    /// <summary>Ключ выделенной записи: <see cref="InfoBase.IdentityKey"/> базы или «folder:путь» папки.</summary>
    private string? CurrentSelectionKey() =>
        SelectedInfoBase?.InfoBase.IdentityKey
        ?? (SelectedFolder is { } folder ? FolderSelectionKey(folder.Path)
            : SelectedEdtProject is { } project ? EdtProjectKeyPrefix + project.Project.Id : null);

    private static string FolderSelectionKey(string path) => FolderKeyPrefix + path;

    /// <summary>Выделить запись по ключу в текущем представлении; без ключа (или если её нет) — первую в списке.</summary>
    private void Reselect(string? identityKey)
    {
        if (ShowTree)
        {
            SelectedListItem = null;
            SelectedTreeItem = identityKey switch
            {
                null => null,
                _ when identityKey.StartsWith(EdtProjectKeyPrefix, StringComparison.Ordinal) =>
                    FindEdtNode(TreeItems, identityKey[EdtProjectKeyPrefix.Length..]),
                _ when identityKey.StartsWith(FolderKeyPrefix, StringComparison.Ordinal) =>
                    FindFolder(TreeItems, identityKey[FolderKeyPrefix.Length..]),
                _ => FindNode(TreeItems, identityKey),
            };
            SelectedInfoBase = (SelectedTreeItem as BaseNodeViewModel)?.Base;
            // Группа «Проекты 1C:EDT» — не папка списка: в неё не добавить базу и не переименовать.
            SelectedFolder = SelectedTreeItem as FolderNodeViewModel is { Kind: not FolderKind.EdtProjects } selectedFolder ? selectedFolder : null;
            SelectedEdtProject = SelectedTreeItem as EdtProjectNodeViewModel;
            return;
        }

        SelectedTreeItem = null;
        SelectedEdtProject = null;
        SelectedFolder = null;
        SelectedListItem = (identityKey is null ? null : ListItems.FirstOrDefault(i => ListItemKey(i) == identityKey))
                           ?? ListItems.FirstOrDefault();
        SelectedInfoBase = (SelectedListItem as BaseListItemViewModel)?.Base;
        SelectedEdtProject = (SelectedListItem as EdtListItemViewModel)?.Project;
    }

    private static FolderNodeViewModel? FindFolder(IEnumerable<TreeNodeViewModel> nodes, string path)
    {
        foreach (var folder in nodes.OfType<FolderNodeViewModel>().Where(f => f.Kind == FolderKind.Regular))
        {
            if (string.Equals(folder.Path, path, StringComparison.OrdinalIgnoreCase))
            {
                return folder;
            }

            if (FindFolder(folder.Children, path) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static BaseNodeViewModel? FindNode(IEnumerable<TreeNodeViewModel> nodes, string identityKey)
    {
        // Сначала в обычных папках: «Избранное» дублирует базы.
        BaseNodeViewModel? special = null;
        foreach (var node in nodes)
        {
            switch (node)
            {
                case BaseNodeViewModel baseNode when baseNode.Base.InfoBase.IdentityKey == identityKey:
                    return baseNode;
                case FolderNodeViewModel { Kind: FolderKind.Regular } folder when FindNode(folder.Children, identityKey) is { } found:
                    return found;
                case FolderNodeViewModel folder when special is null:
                    special = FindNode(folder.Children, identityKey);
                    break;
            }
        }

        return special;
    }

    private static List<TextSegment> Segments(string text, IReadOnlyList<TextRange> highlights)
    {
        var segments = new List<TextSegment>();
        var position = 0;
        foreach (var range in highlights)
        {
            if (range.Start > position)
            {
                segments.Add(new TextSegment(text[position..range.Start], false));
            }

            segments.Add(new TextSegment(text.Substring(range.Start, range.Length), true));
            position = range.Start + range.Length;
        }

        if (position < text.Length)
        {
            segments.Add(new TextSegment(text[position..], false));
        }

        return segments;
    }

    private static string DescribePlatform(PlatformInstallation installation)
    {
        var clients = (installation.Has(PlatformExecutable.ThickClient), installation.Has(PlatformExecutable.ThinClient)) switch
        {
            (true, true) => "толстый + тонкий",
            (true, false) => "толстый",
            _ => "тонкий",
        };
        return $"{installation,-18} {clients,-16}  {installation.BinDirectory}";
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Не удалось загрузить каталог баз")]
    private static partial void LogReloadFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Сбой при запуске «{Name}»")]
    private static partial void LogLaunchCrashed(ILogger logger, string name, Exception exception);
}
