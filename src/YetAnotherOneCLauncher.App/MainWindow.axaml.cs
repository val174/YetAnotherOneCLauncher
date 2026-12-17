using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using YetAnotherOneCLauncher.App.Services;
using YetAnotherOneCLauncher.App.Controls;
using YetAnotherOneCLauncher.App.ViewModels;
using YetAnotherOneCLauncher.Core.Settings;
using YetAnotherOneCLauncher.Platform.Windows;

namespace YetAnotherOneCLauncher.App;

/// <summary>
/// Главное окно. Логика — в <see cref="MainWindowViewModel"/>; здесь только то, что относится к представлению:
/// положение окна, фокус и сочетания клавиш.
/// </summary>
/// <remarks>
/// Клавиши по умолчанию (переопределяются в «Настройки» → «Горячие клавиши», см. <see cref="HotKeyMap"/>): Ctrl+F — поиск; Esc, Ctrl+Q — очистить поиск; ↓ из поиска — к списку; Enter, F3 — 1С: Предприятие;
/// F4 — Конфигуратор; F6 — запуск с параметрами; Ctrl+D — избранное; F5 — обновить; Ctrl+N / Ins — новая база; Ctrl+Shift+N — папка;
/// F2 — изменить; Del — удалить; Alt+↑/↓ — порядок. Набор текста в списке уходит в поиск.
/// </remarks>
public partial class MainWindow : Window
{
    private const double MinRestoredSize = 200;
    private const double DragThreshold = 6;

    private static readonly DataFormat<TreeNodeViewModel> TreeNodeFormat =
        DataFormat.CreateInProcessFormat<TreeNodeViewModel>("YetAnotherOneCLauncher.TreeNode");

    /// <summary>Список баз не сжимается уже этого, сколько ни тяни разделитель.</summary>
    private const double MinListWidth = 280;
    private const double MinSearchWidth = 200;

    /// <summary>Поле поиска по центру верхней строки (панель команд слева).</summary>
    private const double CenteredSearchWidth = 360;

    /// <summary>Сколько пустого места в верхней строке оставить для перетаскивания окна.</summary>
    private const double MinDragWidth = 48;

    /// <summary>Отступ меню от кнопок окна (и от края окна, если кнопок нет).</summary>
    private const double MinCaptionGap = 8;

    private PointerPressedEventArgs? _dragStart;

    // Перетаскивание границы колонки: какая колонка, где нажали и какой была ширина.
    private (ListColumn Column, double StartX, double StartWidth)? _columnResize;
    private bool _focusRestorePending;
    private Control? _focusedList;

    // Нужен дизайнеру XAML; в приложении окно создаётся из контейнера.
    public MainWindow()
    {
        InitializeComponent();
        WindowTitleBar.ApplyMain(this, HeaderPanel);
        MarkHeaderInteractive();
    }

    public MainWindow(MainWindowViewModel viewModel)
    {
        InitializeComponent();
        WindowTitleBar.ApplyMain(this, HeaderPanel);
        MarkHeaderInteractive();
        DataContext = viewModel;
        RestorePlacement(viewModel.WindowPlacement);

        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        SearchBox.KeyDown += OnSearchBoxKeyDown;
        foreach (var list in new Control[] { CatalogTree, CatalogList })
        {
            list.KeyDown += OnListKeyDown;
            list.AddHandler(KeyDownEvent, OnListPreviewKeyDown, RoutingStrategies.Tunnel);
            list.AddHandler(PointerPressedEvent, OnRowModifierPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
            list.DoubleTapped += OnListDoubleTapped;
            list.TextInput += OnListTextInput;
        }

        // Перетаскивание в дереве: папки и базы личного списка — в папку или перед базой; базу — в «Избранное».
        TagReordering.Attach<TagFilterViewModel>(TagFilterList, true, (source, target, after) =>
        {
            if (DataContext is MainWindowViewModel vm) vm.MoveTag(source.Name, target.Name, after);
        });
        TagReordering.Attach<TagFilterViewModel>(NavTagsList, false, (source, target, after) =>
        {
            if (DataContext is MainWindowViewModel vm) vm.MoveTag(source.Name, target.Name, after);
        });
        CatalogTree.AddHandler(PointerPressedEvent, OnTreePointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        CatalogTree.AddHandler(PointerMovedEvent, OnTreePointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        CatalogTree.AddHandler(PointerReleasedEvent, (_, _) => _dragStart = null, RoutingStrategies.Tunnel, handledEventsToo: true);
        CatalogTree.AddHandler(DragDrop.DragOverEvent, OnTreeDragOver);
        CatalogTree.AddHandler(DragDrop.DropEvent, OnTreeDrop);

        // После правки дерево и список перестраиваются, и фокус клавиатуры теряется вместе со старыми элементами.
        // Возвращаем его на выделенную запись, чтобы можно было сразу продолжать с клавиатуры (Alt+↑, Del…).
        AddHandler(GotFocusEvent, OnAnyGotFocus, RoutingStrategies.Bubble, handledEventsToo: true);
        viewModel.TreeItems.CollectionChanged += (_, _) => RestoreFocusLater(CatalogTree, () => viewModel.SelectedTreeItem);
        viewModel.ListItems.CollectionChanged += (_, _) => RestoreFocusLater(CatalogList, () => viewModel.SelectedListItem);

        Opened += async (_, _) =>
        {
            viewModel.OnWindowOpened();
            EnsureOnScreen();
            SearchBox.Focus();
            await viewModel.InitializeAsync();
        };

        Closing += (_, _) => viewModel.WindowPlacement = CapturePlacement();
        Closed += (_, _) => viewModel.StopRunningWatch();

        // «5 минут назад» в списке и свойствах — раз в минуту, только пока окно видно и не свёрнуто: свёрнутое
        // (или в трее) таймер не будит; при разворачивании надписи сразу догоняют время.
        _relativeTimeTimer.Tick += (_, _) => viewModel.RefreshRelativeTimes();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty || e.Property == IsVisibleProperty)
            {
                UpdateRelativeTimeTimer(viewModel);
            }
        };
        Opened += (_, _) => UpdateRelativeTimeTimer(viewModel);
        Closed += (_, _) => _relativeTimeTimer.Stop();
        InitTray(viewModel);

        // Панель подробностей: ширина — из настроек, меняется разделителем; поле поиска над ней следует за шириной.
        ApplyDetailsLayout();
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainWindowViewModel.ShowDetails) or nameof(MainWindowViewModel.DetailsWidth)
                or nameof(MainWindowViewModel.ShowSideLaunchButtons))
            {
                ApplyDetailsLayout();
            }
        };
        // Ширина колонок списка: тянуть границу в заголовке, двойной щелчок — ширина по умолчанию.
        foreach (var grip in new[] { PlatformColumnGrip, ModeColumnGrip, LastLaunchColumnGrip })
        {
            grip.PointerPressed += OnColumnGripPressed;
            grip.PointerMoved += OnColumnGripMoved;
            grip.PointerReleased += (_, _) => _columnResize = null;
            grip.PointerCaptureLost += (_, _) => _columnResize = null;
        }

        // Метки в свойствах: «+» открывает выбор метки; поставили — выбор закрывается.
        AddTagButton.Flyout!.Opened += (_, _) => TagPicker.Activate();
        viewModel.TagPicker.Picked += (_, _) => AddTagButton.Flyout?.Hide();

        // Контекстное меню списка: подменю «Порядок» недоступно, если недоступны все его пункты (недавние, избранное).
        ICommand[] orderCommands = [viewModel.MoveUpCommand, viewModel.MoveDownCommand, viewModel.SortFolderByNameCommand];
        void UpdateOrderMenu() => OrderMenu.IsEnabled = orderCommands.Any(c => c.CanExecute(null));
        foreach (var command in orderCommands)
        {
            command.CanExecuteChanged += (_, _) => UpdateOrderMenu();
        }

        UpdateOrderMenu();

        // Кнопка ▶ в строке (кнопки слева от наименования): меню режимов запуска этой базы.
        AddHandler(Button.ClickEvent, OnRowLaunchMenuClick);

        HeaderPanel.SizeChanged += (_, _) => FitSearchBox();
        SearchHost.SizeChanged += (_, _) => FitSearchBox();
        DetailsSplitter.DragDelta += (_, _) => FitSearchBox(DetailsColumn.ActualWidth);
        DetailsSplitter.DragCompleted += (_, _) =>
        {
            viewModel.DetailsWidth = DetailsColumn.ActualWidth;
            ApplyDetailsLayout(); // ширина могла упереться в пределы
        };

        // Раскладка (задача #31): панель команд сверху или слева; верхняя строка — заголовок окна.
        ApplyToolbarPlacement(viewModel);
        InitToolbarOverflow();
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainWindowViewModel.IsToolbarLeft) or nameof(MainWindowViewModel.IsNavigationExpanded) or nameof(MainWindowViewModel.IsToolbarEffectiveLeft))
            {
                ApplyToolbarPlacement(viewModel);
            }
        };
        Opened += (_, _) => UpdateCaptionSpacer();
        SizeChanged += (_, _) => UpdateCaptionSpacer();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty)
            {
                Dispatcher.UIThread.Post(UpdateCaptionSpacer, DispatcherPriority.Loaded);
            }
        };
    }

    /// <summary>Щелчок по ▶ в строке: строка выделяется, рядом с кнопкой — меню режимов запуска.</summary>
    private void OnRowLaunchMenuClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not Button { Tag: InfoBaseViewModel infoBase } button || !button.Classes.Contains("rowLaunchMenu")
            || DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        e.Handled = true;
        switch (button.DataContext)
        {
            case BaseListItemViewModel item:
                viewModel.SelectedListItem = item;
                break;
            case TreeNodeViewModel node:
                viewModel.SelectedTreeItem = node;
                break;
        }

        CreateRowLaunchMenu(viewModel, infoBase).ShowAt(button);
    }

    /// <summary>Меню кнопки ▶: те же команды, что у трёх кнопок строки, — для базы этой строки.</summary>
    internal MenuFlyout CreateRowLaunchMenu(MainWindowViewModel viewModel, InfoBaseViewModel infoBase)
    {
        MenuItem Item(string header, ICommand command, KeyGesture? gesture, string icon, string? solidIcon = null) => new()
        {
            Header = header,
            Command = command,
            CommandParameter = infoBase,
            InputGesture = gesture,
            Icon = new Controls.ToolIcon
            {
                Classes = { "buttonIcon" },
                Data = (Avalonia.Media.Geometry?)this.FindResource(icon),
                SolidData = solidIcon is null ? null : (Avalonia.Media.Geometry?)this.FindResource(solidIcon),
            },
        };

        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        menu.Items.Add(Item("1С: Предприятие", viewModel.LaunchEnterpriseCommand, viewModel.HotKeys.LaunchEnterprise,
            "EnterpriseIconGeometry", "EnterpriseIconGeometry"));
        menu.Items.Add(Item("Конфигуратор", viewModel.LaunchDesignerCommand, viewModel.HotKeys.LaunchDesigner, "DesignerIconGeometry"));
        menu.Items.Add(Item("Запустить с параметрами…", viewModel.LaunchWithParametersCommand, viewModel.HotKeys.LaunchWithParameters,
            "ParametersIconGeometry", "ParametersKnobsIconGeometry"));
        if (infoBase.HasEdtProject)
        {
            // База связана с проектом 1C:EDT — как кнопка «1C:EDT» в строке при кнопках справа.
            menu.Items.Add(new MenuItem
            {
                Header = infoBase.EdtButtonToolTip,
                Command = viewModel.OpenInEdtCommand,
                CommandParameter = infoBase,
                Icon = viewModel.EdtIcon is { } icon
                    ? new Image { Source = icon, Width = 16, Height = 16 }
                    : new Controls.ToolIcon { Classes = { "buttonIcon" }, Data = (Avalonia.Media.Geometry?)this.FindResource("DesignerIconGeometry") },
            });
        }

        return menu;
    }

    private void OnColumnGripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { Tag: ListColumn column } grip || DataContext is not MainWindowViewModel vm
            || !e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed)
        {
            return;
        }

        e.Handled = true;
        if (e.ClickCount == 2)
        {
            _columnResize = null;
            vm.SetColumnWidth(column, null);
            return;
        }

        _columnResize = (column, e.GetPosition(this).X, vm.ColumnWidth(column));
        e.Pointer.Capture(grip);
    }

    /// <summary>Колонки прижаты к правому краю: граница слева от колонки — влево шире, вправо уже.</summary>
    private void OnColumnGripMoved(object? sender, PointerEventArgs e)
    {
        if (_columnResize is not { } resize || DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        vm.SetColumnWidth(resize.Column, resize.StartWidth - (e.GetPosition(this).X - resize.StartX));
        e.Handled = true;
    }

    private ColumnDefinition DetailsColumn => BodyGrid.ColumnDefinitions[2];

    private void ApplyDetailsLayout()
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        // Правая колонка — кнопки запуска и свойства базы; если оба выключены, колонка с разделителем убирается
        // и список занимает всю ширину.
        BodyGrid.ColumnDefinitions[0].MinWidth = MinListWidth;
        var show = vm.ShowRightPanel;
        DetailsBorder.IsVisible = show;
        DetailsSplitter.IsVisible = show;
        DetailsColumn.MinWidth = show ? MainWindowViewModel.MinDetailsWidth : 0;
        DetailsColumn.MaxWidth = show ? MainWindowViewModel.MaxDetailsWidth : 0;
        DetailsColumn.Width = new GridLength(show ? vm.DetailsWidth : 0);
        FitSearchBox();
    }

    /// <summary>Кнопки и поле верхней строки нажимаются, а не перетаскивают окно (строка — заголовок окна).</summary>
    private void MarkHeaderInteractive()
    {
        WindowTitleBar.MarkTitleBar(HeaderBand);
        foreach (var control in new Control[] { SideToolbarToggle, TopToolbarHost, SideToolbarHost, WorkspaceAddButton, ThemeButton, MenuButton, SearchBox })
        {
            WindowTitleBar.MarkInteractive(control);
        }
    }

    /// <summary>
    /// Панель команд — сверху (в верхней строке) или слева (полоса вдоль края): панель одна, переносится между ними.
    /// Поиск сверху — у правого края строки, слева — по центру.
    /// </summary>
    private void ApplyToolbarPlacement(MainWindowViewModel vm)
    {
        if (vm.IsToolbarEffectiveLeft && ToolbarFrame.Parent != SideToolbarContent)
        {
            TopToolbarHost.Child = null;
            SideToolbarContent.Child = ToolbarFrame;
        }
        else if (vm.IsToolbarTop && ToolbarFrame.Parent != TopToolbarHost)
        {
            SideToolbarContent.Child = null;
            TopToolbarHost.Child = ToolbarFrame;
        }

        ((MenuFlyout)ToolbarOverflowButton.Flyout!).Placement =
            vm.IsToolbarEffectiveLeft ? PlacementMode.RightEdgeAlignedBottom : PlacementMode.BottomEdgeAlignedLeft;

        // При левой панели (в том числе скрытой или развёрнутой в «Рабочем месте») поиск по центру;
        // при верхней панели — справа, перед меню.
        SearchHost.ColumnDefinitions[2].Width = vm.IsToolbarLeft ? GridLength.Star : new GridLength(0);
        FitSearchBox();
    }

    /// <summary>
    /// Место под кнопки окна (свернуть, развернуть, закрыть) у правого края верхней строки — меню и поиск не должны под них
    /// заходить. В Windows их рисует система (ширину сообщает DWM), в Linux — Avalonia (кнопки — в дереве окна).
    /// Без продления окна в заголовок (тесты, часть Linux) кнопок нет.
    /// </summary>
    private void UpdateCaptionSpacer()
    {
        double width;
        if (TryGetPlatformHandle()?.Handle is { } handle && WindowCaption.TryGetButtonsWidth(handle, out var pixels))
        {
            width = pixels / RenderScaling;
        }
        else
        {
            var left = this.GetVisualDescendants()
                .OfType<Button>()
                .Where(b => b.Name is "PART_MinimizeButton" or "PART_MaximizeButton" or "PART_CloseButton" && b.IsEffectivelyVisible && b.Bounds.Width > 0)
                .Select(b => b.TranslatePoint(default, this))
                .Where(p => p is not null)
                .Select(p => p!.Value.X)
                .DefaultIfEmpty(Bounds.Width)
                .Min();
            width = Bounds.Width - left;
        }

        CaptionSpacer.Width = width + MinCaptionGap;
        FitSearchBox();
    }

    /// <summary>
    /// Ширина поиска: сверху — как у правой панели (поле над ней), слева — <see cref="CenteredSearchWidth"/>. В узком окне
    /// поле сужается, а при нехватке места сдвигается от центра к свободному промежутку между кнопками, не наезжая на них.
    /// При левой панели в широком окне поле центрируется по окну. По бокам остаётся место, за которое перетаскивают окно.
    /// </summary>
    private void FitSearchBox(double? detailsWidth = null)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        if (vm.IsToolbarLeft && HeaderPanel.Bounds.Width > 0)
        {
            var leftWidth = OccupiedWidth(SideToolbarToggle) + OccupiedWidth(TopToolbarHost);
            var rightWidth = OccupiedWidth(CaptionSpacer) + OccupiedWidth(MenuButton)
                + OccupiedWidth(ThemeButton) + OccupiedWidth(WorkspaceAddButton);
            const double baseGap = 8;
            var freeWidth = HeaderPanel.Bounds.Width - leftWidth - rightWidth - 2 * baseGap;
            var width = freeWidth <= 0
                ? 0
                : freeWidth - 2 * MinDragWidth >= MinSearchWidth
                    ? Math.Min(CenteredSearchWidth, freeWidth - 2 * MinDragWidth)
                    : Math.Min(CenteredSearchWidth, freeWidth);
            width = Math.Max(0, width);

            var leftLimit = leftWidth + baseGap;
            var rightLimit = HeaderPanel.Bounds.Width - rightWidth - baseGap;
            var headerOffset = HeaderPanel.TranslatePoint(default, this)?.X ?? 0;
            var windowCenter = Bounds.Width / 2 - headerOffset;
            var desiredCenter = width > 0 && rightLimit - leftLimit >= width
                ? Math.Clamp(windowCenter, leftLimit + width / 2, rightLimit - width / 2)
                : (leftLimit + rightLimit) / 2;
            var hostLeft = desiredCenter - width / 2;
            var leftMargin = Math.Max(baseGap, hostLeft - leftWidth);
            var rightMargin = Math.Max(baseGap, HeaderPanel.Bounds.Width - rightWidth - (hostLeft + width));
            if (Math.Abs(SearchHost.Margin.Left - leftMargin) > 0.01
                || Math.Abs(SearchHost.Margin.Right - rightMargin) > 0.01)
            {
                SearchHost.Margin = new Thickness(leftMargin, 0, rightMargin, 0);
            }

            SearchBox.Width = width;
            return;
        }

        if (Math.Abs(SearchHost.Margin.Left - 8) > 0.01 || Math.Abs(SearchHost.Margin.Right - 8) > 0.01)
        {
            SearchHost.Margin = new Thickness(8, 0);
        }

        var target = (detailsWidth ?? vm.DetailsWidth) - DetailsBorder.Padding.Left;
        var available = SearchHost.Bounds.Width - MinDragWidth;
        SearchBox.Width = available > 0 ? Math.Max(Math.Min(target, available), Math.Min(MinSearchWidth, available)) : target;
    }

    private static double OccupiedWidth(Control control) =>
        control.IsVisible ? control.Bounds.Width + control.Margin.Left + control.Margin.Right : 0;

    private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        // Esc — не переопределяется: очищает поиск.
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None && vm.HasSearch)
        {
            ClearSearch(vm);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None && vm.IsSelectionMode)
        {
            vm.ToggleSelectionModeCommand.Execute(null);
            e.Handled = true;
            return;
        }

        // Остальное — по сочетаниям из настроек (окно «Настройки» → «Горячие клавиши»).
        if (vm.HotKeys.Match(e.Key, e.KeyModifiers, e.PhysicalKey, HotKeyScope.Window) is { } command)
        {
            RunHotKey(vm, command);
            e.Handled = true;
        }
    }

    /// <summary>Клавиши правки — раньше, чем их обработает дерево (стрелки оно забирает себе).</summary>
    private void OnListPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        // Ins — не переопределяется: новая база.
        if (e.Key == Key.Insert && e.KeyModifiers == KeyModifiers.None)
        {
            Execute(vm.AddBaseCommand);
            e.Handled = true;
            return;
        }

        if (vm.HotKeys.Match(e.Key, e.KeyModifiers, e.PhysicalKey, HotKeyScope.List) is { } command)
        {
            RunHotKey(vm, command);
            e.Handled = true;
        }
    }

    private void RunHotKey(MainWindowViewModel vm, HotKeyCommand command)
    {
        switch (command)
        {
            case HotKeyCommand.FocusSearch:
                FocusSearch(selectAll: true);
                break;
            case HotKeyCommand.ClearSearch:
                ClearSearch(vm);
                break;
            default:
                Execute(command switch
                {
                    HotKeyCommand.LaunchEnterprise => vm.LaunchEnterpriseCommand,
                    HotKeyCommand.LaunchDesigner => vm.LaunchDesignerCommand,
                    HotKeyCommand.LaunchWithParameters => vm.LaunchWithParametersCommand,
                    HotKeyCommand.Reload => vm.ReloadCommand,
                    HotKeyCommand.ToggleFavorite => vm.ToggleFavoriteCommand,
                    HotKeyCommand.AddBase => vm.AddBaseCommand,
                    HotKeyCommand.AddFolder => vm.AddFolderCommand,
                    HotKeyCommand.Edit => vm.EditCommand,
                    HotKeyCommand.Delete => vm.DeleteCommand,
                    HotKeyCommand.MoveUp => vm.MoveUpCommand,
                    HotKeyCommand.MoveDown => vm.MoveDownCommand,
                    HotKeyCommand.ShowEdtProjects => vm.ShowEdtProjectsModeCommand,
                    HotKeyCommand.ExportListJson => vm.ExportListJsonCommand,
                    HotKeyCommand.ImportListJson => vm.ImportListJsonCommand,
                    _ => throw new ArgumentOutOfRangeException(nameof(command), command, null),
                });
                break;
        }
    }

    private void ClearSearch(MainWindowViewModel vm)
    {
        vm.SearchText = string.Empty;
        FocusSearch(selectAll: false);
    }

    /// <summary>Запоминает, в дереве или в списке фокус; при удалении элемента <c>GotFocus</c> не приходит — значение сохраняется.</summary>
    private void OnAnyGotFocus(object? sender, FocusChangedEventArgs e)
    {
        var visual = e.Source as Visual;
        _focusedList = visual?.FindAncestorOfType<TreeView>(includeSelf: true) == CatalogTree ? CatalogTree
            : visual?.FindAncestorOfType<ListBox>(includeSelf: true) == CatalogList ? CatalogList
            : null;
    }

    private void RestoreFocusLater(Control list, Func<object?> selected)
    {
        if (_focusRestorePending || !ReferenceEquals(_focusedList, list))
        {
            return;
        }

        _focusRestorePending = true;
        Dispatcher.UIThread.Post(
            () =>
            {
                _focusRestorePending = false;
                if (!list.IsEffectivelyVisible || selected() is not { } item)
                {
                    list.Focus();
                    return;
                }

                var container = list is TreeView tree ? tree.TreeContainerFromItem(item) : ((ItemsControl)list).ContainerFromItem(item);
                (container ?? list).Focus(NavigationMethod.Directional);
            },
            DispatcherPriority.Background);
    }

    private readonly DispatcherTimer _relativeTimeTimer = new() { Interval = TimeSpan.FromMinutes(1) };

    private void UpdateRelativeTimeTimer(MainWindowViewModel viewModel)
    {
        var active = IsVisible && WindowState != WindowState.Minimized;
        if (active == _relativeTimeTimer.IsEnabled)
        {
            return;
        }

        if (active)
        {
            viewModel.RefreshRelativeTimes();
            _relativeTimeTimer.Start();
        }
        else
        {
            _relativeTimeTimer.Stop();
        }
    }

    private static void Execute(ICommand command)
    {
        if (command.CanExecute(null))
        {
            command.Execute(null);
        }
    }

    private void OnPlatformCellPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control control || DataContext is not MainWindowViewModel viewModel
            || !e.GetCurrentPoint(control).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (control.DataContext switch
            {
                BaseNodeViewModel node => node.Base,
                BaseListItemViewModel item => item.Base,
                _ => null,
            } is not { IsPlatformMissing: true } target)
        {
            return;
        }

        if (viewModel.ChoosePlatformVersionCommand.CanExecute(target))
        {
            viewModel.ChoosePlatformVersionCommand.Execute(target);
        }

        e.Handled = true;
    }

    private void OnTreePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _dragStart = e.GetCurrentPoint(CatalogTree).Properties.IsLeftButtonPressed && NodeFrom(e.Source) is { } node && CanDrag(node)
            ? e
            : null;
    }

    /// <summary>Ctrl+щелчок по строке включает режим выбора и переключает флажок; Shift+щелчок отмечает диапазон.</summary>
    private void OnRowModifierPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ViewModel is not { } vm || sender is not Control control
            || (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Shift)) == 0
            || !e.GetCurrentPoint(control).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.Source is Visual source
            && (source.FindAncestorOfType<CheckBox>(includeSelf: true) is not null
                || source.FindAncestorOfType<Button>(includeSelf: true) is not null))
        {
            return;
        }

        var data = (e.Source as Visual)?.FindAncestorOfType<TreeViewItem>(includeSelf: true)?.DataContext
                   ?? (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext;
        var target = data switch
        {
            BaseNodeViewModel node => node.Base,
            BaseListItemViewModel item => item.Base,
            _ => null,
        };
        if (target is null)
        {
            return;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            vm.SelectMultiSelectionRange(target);
        }
        else
        {
            vm.ToggleMultiSelection(target);
        }

        e.Handled = true;
    }

    private async void OnTreePointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragStart is not { } start || NodeFrom(start.Source) is not { } node)
        {
            return;
        }

        var delta = e.GetPosition(CatalogTree) - start.GetPosition(CatalogTree);
        if (Math.Abs(delta.X) < DragThreshold && Math.Abs(delta.Y) < DragThreshold)
        {
            return;
        }

        _dragStart = null;
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(TreeNodeFormat, node));
        await DragDrop.DoDragDropAsync(start, data, DragDropEffects.Move | DragDropEffects.Copy);
    }

    private void OnTreeDragOver(object? sender, DragEventArgs e)
    {
        var source = e.DataTransfer.TryGetValue(TreeNodeFormat);
        var target = NodeFrom(e.Source);
        e.DragEffects = source is null || target is null || ReferenceEquals(source, target) ? DragDropEffects.None
            : IsDuplicateDrag(e, source) ? (CanDuplicateOn(target) ? DragDropEffects.Copy : DragDropEffects.None)
            : CanDropOn(source, target) ? DragDropEffects.Move
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnTreeDrop(object? sender, DragEventArgs e)
    {
        if (ViewModel is not { } vm
            || e.DataTransfer.TryGetValue(TreeNodeFormat) is not { } source
            || NodeFrom(e.Source) is not { } target)
        {
            return;
        }

        e.Handled = true;
        if (IsDuplicateDrag(e, source))
        {
            await vm.DuplicateNodeAsync(source, target);
        }
        else
        {
            await vm.MoveNodeAsync(source, target);
        }
    }

    /// <summary>База, перетаскиваемая с зажатым Ctrl, дублируется, а не перемещается.</summary>
    private static bool IsDuplicateDrag(DragEventArgs e, TreeNodeViewModel source) =>
        source is BaseNodeViewModel && e.KeyModifiers.HasFlag(KeyModifiers.Control);

    /// <summary>Дубликат ложится в личный список: в обычную папку или рядом с базой в ней (базу из общего списка тоже можно дублировать).</summary>
    private static bool CanDuplicateOn(TreeNodeViewModel target) =>
        target is FolderNodeViewModel { Kind: FolderKind.Regular } or BaseNodeViewModel;

    private static TreeNodeViewModel? NodeFrom(object? source) =>
        (source as Visual)?.FindAncestorOfType<TreeViewItem>(includeSelf: true)?.DataContext as TreeNodeViewModel;

    private static bool CanDrag(TreeNodeViewModel node) => node switch
    {
        BaseNodeViewModel => true, // базу из общего списка можно бросить в «Избранное»
        FolderNodeViewModel folder => folder.IsEditable,
        _ => false,
    };

    private static bool CanDropOn(TreeNodeViewModel source, TreeNodeViewModel target) => target switch
    {
        FolderNodeViewModel { Kind: FolderKind.Favorites } => source is BaseNodeViewModel,
        FolderNodeViewModel { Kind: FolderKind.Regular } => source is BaseNodeViewModel { Base.InfoBase.IsReadOnly: false } or FolderNodeViewModel,
        BaseNodeViewModel => source is BaseNodeViewModel { Base.InfoBase.IsReadOnly: false } or FolderNodeViewModel,
        _ => false,
    };

    private void OnSearchBoxKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down:
                FocusCurrentList();
                e.Handled = true;
                break;

            case Key.Enter when e.KeyModifiers == KeyModifiers.None:
                LaunchEnterprise();
                e.Handled = true;
                break;
        }
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
        {
            LaunchEnterprise();
            e.Handled = true;
        }
    }

    private void OnListDoubleTapped(object? sender, TappedEventArgs e)
    {
        // Двойной щелчок по папке раскрывает её, по базе — запускает.
        var item = (e.Source as Visual)?.FindAncestorOfType<TreeViewItem>(includeSelf: true)?.DataContext
                   ?? (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext;
        if (item is BaseNodeViewModel or BaseListItemViewModel or EdtProjectNodeViewModel)
        {
            LaunchEnterprise();
            e.Handled = true;
        }
    }

    /// <summary>Начали печатать в списке — продолжаем в поиске.</summary>
    private void OnListTextInput(object? sender, TextInputEventArgs e)
    {
        if (ViewModel is not { } vm || string.IsNullOrEmpty(e.Text) || e.Text.Any(char.IsControl))
        {
            return;
        }

        vm.SearchText += e.Text;
        FocusSearch(selectAll: false);
        e.Handled = true;
    }

    /// <summary>Enter и двойной щелчок — 1С: Предприятие (как F3); у проекта 1C:EDT — открыть его в EDT.</summary>
    private void LaunchEnterprise()
    {
        if (ViewModel is { } vm)
        {
            Execute(vm.IsEdtProjectSelected ? vm.OpenInEdtCommand : vm.LaunchEnterpriseCommand);
        }
    }

    private void FocusSearch(bool selectAll)
    {
        SearchBox.Focus();
        if (selectAll)
        {
            SearchBox.SelectAll();
        }
        else
        {
            SearchBox.CaretIndex = SearchBox.Text?.Length ?? 0;
        }
    }

    private void FocusCurrentList()
    {
        if (ViewModel?.ShowTree == true)
        {
            CatalogTree.Focus(NavigationMethod.Directional);
            return;
        }

        if (CatalogList.SelectedIndex < 0 && CatalogList.ItemCount > 0)
        {
            CatalogList.SelectedIndex = 0;
        }

        (CatalogList.ContainerFromIndex(Math.Max(CatalogList.SelectedIndex, 0)) ?? CatalogList).Focus(NavigationMethod.Directional);
    }

    private void RestorePlacement(WindowPlacement? placement)
    {
        if (placement is null || placement.Width < MinRestoredSize || placement.Height < MinRestoredSize)
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return;
        }

        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(placement.X, placement.Y);
        Width = placement.Width;
        Height = placement.Height;
        if (placement.IsMaximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    /// <summary>Окно могло сохраниться на мониторе, которого больше нет.</summary>
    private void EnsureOnScreen()
    {
        var visible = Screens.All.Any(s => s.WorkingArea.Contains(Position + new PixelPoint(40, 20)));
        if (!visible && Screens.Primary is { } primary)
        {
            var area = primary.WorkingArea;
            var size = PixelSize.FromSize(ClientSize, DesktopScaling);
            Position = new PixelPoint(
                area.X + Math.Max(0, (area.Width - size.Width) / 2),
                area.Y + Math.Max(0, (area.Height - size.Height) / 2));
        }
    }

    private WindowPlacement CapturePlacement()
    {
        var previous = ViewModel?.WindowPlacement;

        // Закрыт свёрнутым (из трея, с панели задач): положение свёрнутого окна — за пределами экрана, не сохраняем.
        if (WindowState == WindowState.Minimized && previous is not null)
        {
            return previous with { IsMaximized = _restoreState == WindowState.Maximized };
        }

        var isMaximized = WindowState == WindowState.Maximized;

        // У развёрнутого окна сохраняем прежние размеры, чтобы после «восстановить» оно было нормальным.
        if (isMaximized && previous is not null)
        {
            return previous with { IsMaximized = true };
        }

        return new WindowPlacement
        {
            X = Position.X,
            Y = Position.Y,
            Width = Width,
            Height = Height,
            IsMaximized = isMaximized,
        };
    }
}
