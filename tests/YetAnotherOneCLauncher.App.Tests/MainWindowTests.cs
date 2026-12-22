using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Ellipse = Avalonia.Controls.Shapes.Ellipse;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using YetAnotherOneCLauncher.App.Controls;
using YetAnotherOneCLauncher.App.Services;
using YetAnotherOneCLauncher.App.ViewModels;
using YetAnotherOneCLauncher.Core.Launching;
using YetAnotherOneCLauncher.Core.Settings;

namespace YetAnotherOneCLauncher.App.Tests;

/// <summary>
/// Окно в headless-режиме: разметка, привязки и клавиатура.
/// Если задана переменная YAOCL_SCREENSHOTS, кадры окна сохраняются туда в PNG — для просмотра вёрстки.
/// </summary>
public class MainWindowTests
{
    [AvaloniaFact]
    public async Task Opens_with_tree_and_focused_search()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);

        var tree = window.FindControl<TreeView>("CatalogTree")!;
        Assert.True(tree.IsEffectivelyVisible);
        Assert.Equal(3, tree.ItemCount);
        Assert.NotNull(window.Icon); // значок приложения из стиля окон
        Assert.True(window.FindControl<TextBox>("SearchBox")!.IsFocused);

        // Без выделенной базы панель свойств пустая, но «Стартер 1С» доступен.
        Assert.False(window.FindControl<ScrollViewer>("BasePropertiesScroll")!.IsVisible);
        Assert.True(window.FindControl<Button>("EmptyStarterButton")!.IsEffectivelyVisible);
        Assert.False(window.FindControl<Button>("EditButton")!.IsEffectivelyEnabled); // «Изменить» — для выделенной записи
        Snapshot(window, "01-tree");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Launch_error_shows_card_in_top_right_without_success_action()
    {
        using var fixture = new ViewModelFixture("""
            [Веб]
            Connect=ws="https://web.example/retail";
            App=WebClient
            [Файловая в веб-клиенте]
            Connect=File="C:\B";
            App=WebClient
            """);
        var window = await OpenAsync(fixture);
        await fixture.ViewModel.LaunchEnterpriseCommand.ExecuteAsync(fixture.Base("Файловая в веб-клиенте"));
        Render();

        var toast = window.FindControl<Border>("ErrorToast")!;
        Assert.True(toast.IsVisible);
        Assert.Equal(HorizontalAlignment.Right, toast.HorizontalAlignment);
        Assert.Equal(VerticalAlignment.Top, toast.VerticalAlignment);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), b => b.Content?.ToString() == "Открыть окно");
        Snapshot(window, "60-launch-error");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Rows_hide_connection_path_but_search_still_finds_by_it()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);
        string RowTexts(Control root) => string.Join("|", root.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));

        var tree = window.FindControl<TreeView>("CatalogTree")!;
        Assert.DoesNotContain(@"srv-1c\buh_prod", RowTexts(tree), StringComparison.Ordinal);
        Assert.DoesNotContain(@"C:\Bases\BuhCopy", RowTexts(tree), StringComparison.Ordinal);

        fixture.ViewModel.SearchText = "buh_prod"; // только в пути, в имени такого нет
        Render();
        var list = window.FindControl<ListBox>("CatalogList")!;
        var item = Assert.Single(fixture.ViewModel.ListItems);
        Assert.Equal("Бухгалтерия предприятия", item.Base.Name);
        Assert.DoesNotContain("srv-1c", RowTexts(list), StringComparison.Ordinal);
        Assert.Contains("/Рабочие", RowTexts(list), StringComparison.Ordinal); // папка в списке осталась
        Assert.Contains(@"srv-1c\buh_prod", item.Base.NameToolTip, StringComparison.Ordinal);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Typing_searches_and_enter_launches_best_match()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);

        window.KeyTextInput(",e["); // «бух» в английской раскладке
        Render();

        var list = window.FindControl<ListBox>("CatalogList")!;
        Assert.True(list.IsEffectivelyVisible);
        Assert.Equal(2, list.ItemCount);
        Snapshot(window, "02-search");

        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        await WaitAsync(() => fixture.Processes.Started.Count > 0);

        Assert.Equal("ENTERPRISE", Assert.Single(fixture.Processes.Started).Arguments[0]);
        Assert.Equal("Бухгалтерия предприятия", fixture.Settings.Settings.History.Single().InfoBase.Name);
        window.Close();
    }

    [AvaloniaFact]
    public async Task F4_launches_designer_and_ctrl_d_toggles_favorite()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);
        window.KeyTextInput("зуп");
        Render();

        window.KeyPress(Key.D, RawInputModifiers.Control, PhysicalKey.D, "d");
        window.KeyPress(Key.F4, RawInputModifiers.None, PhysicalKey.F4, null);
        await WaitAsync(() => fixture.Processes.Started.Count > 0);

        Assert.Equal("DESIGNER", Assert.Single(fixture.Processes.Started).Arguments[0]);
        Assert.True(fixture.ViewModel.InfoBases.Single(b => b.Name == "Зарплата и управление персоналом").IsFavorite);

        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Render();
        Assert.True(fixture.ViewModel.ShowTree);
        Snapshot(window, "03-favorites-and-recent");

        // Переключатель: щелчок по «Недавним» выбирает режим и снимает «Все базы».
        var recent = window.FindControl<RadioButton>("RecentButton")!;
        Assert.True(window.FindControl<RadioButton>("AllBasesButton")!.IsChecked);
        recent.IsChecked = true;
        Render();
        Assert.True(fixture.ViewModel.IsRecentMode);
        Assert.False(window.FindControl<RadioButton>("AllBasesButton")!.IsChecked);
        Assert.True(window.FindControl<ListBox>("CatalogList")!.IsEffectivelyVisible);
        Assert.False(window.FindControl<Button>("AddButton")!.IsEffectivelyEnabled);
        Assert.False(window.FindControl<Button>("DeleteButton")!.IsEffectivelyEnabled);
        Snapshot(window, "17-recent");
        fixture.ViewModel.ShowFavoritesCommand.Execute(null);
        Render();
        Assert.True(window.FindControl<RadioButton>("FavoritesButton")!.IsChecked);
        Assert.False(recent.IsChecked);
        Assert.Equal("Зарплата и управление персоналом", Assert.Single(fixture.ViewModel.ListItems).Base.Name);
        Snapshot(window, "18-favorites");
        fixture.ViewModel.ShowAllBasesCommand.Execute(null);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Properties_are_grouped_and_favorite_button_has_star()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);
        fixture.ViewModel.SelectedTreeItem = fixture.ViewModel.TreeItems.OfType<ViewModels.BaseNodeViewModel>().Single(n => n.Name == "Копия бухгалтерии");
        Render();

        Assert.True(fixture.ViewModel.IsLaunchPropertiesExpanded);
        Assert.True(fixture.ViewModel.IsConnectionPropertiesExpanded);
        Assert.False(fixture.ViewModel.IsStatePropertiesExpanded);
        Assert.NotNull(window.FindControl<Button>("LaunchPropertiesHeader"));
        Assert.NotNull(window.FindControl<Button>("ConnectionPropertiesHeader"));
        Assert.NotNull(window.FindControl<Button>("StatePropertiesHeader"));
        var editInspector = window.FindControl<Button>("EditInspectorButton")!;
        Assert.True(editInspector.IsEffectivelyEnabled);
        Assert.Same(fixture.ViewModel.EditCommand, editInspector.Command);
        var fallbackButton = window.FindControl<Button>("LaunchFallbackButton")!;
        Assert.True(fallbackButton.IsEffectivelyVisible);
        Assert.Contains("8.3.27", fallbackButton.Content?.ToString(), StringComparison.Ordinal);
        var launchButtons = window.FindControl<StackPanel>("LaunchButtons")!;
        var tagsGrid = window.FindControl<Grid>("TagsGrid")!;
        Assert.True(launchButtons.TranslatePoint(default, window)!.Value.Y < tagsGrid.TranslatePoint(default, window)!.Value.Y);
        var labels = window.FindControl<Grid>("LaunchPropertiesGrid")!.Children.OfType<TextBlock>()
            .Where(t => t.Classes.Contains("label")).OrderBy(Grid.GetRow).Select(t => t.Text);
        Assert.Equal(["Тип", "Клиент", "Платформа", "Параметры", "Пользователь"], labels);
        labels = window.FindControl<Grid>("ConnectionPropertiesGrid")!.Children.OfType<TextBlock>()
            .Where(t => t.Classes.Contains("label") && t.IsVisible).OrderBy(Grid.GetRow).Select(t => t.Text);
        Assert.Equal(["Строка", "Источник", "Группа", "Проект 1C:EDT"], labels);
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.StartsWith("кэш", StringComparison.Ordinal) == true);
        fixture.ViewModel.TogglePropertiesGroupCommand.Execute("state");
        Render();
        Assert.True(fixture.ViewModel.IsStatePropertiesExpanded);

        // Звезда на кнопке: контур — не в избранном, закрашенная — в избранном.
        var favorite = window.FindControl<Button>("FavoriteButton")!;
        ToolIcon VisibleStar() => favorite.GetVisualDescendants().OfType<ToolIcon>().Single(i => i.IsEffectivelyVisible);
        Assert.Null(VisibleStar().SolidData);
        fixture.ViewModel.ToggleFavoriteCommand.Execute(null);
        Render();
        Assert.NotNull(VisibleStar().SolidData);
        Snapshot(window, "08c-properties");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Row_launch_buttons_do_not_change_row_height_in_search_list_and_tree()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);
        var vm = fixture.ViewModel;

        // Поиск — плоский список: кнопки у выделенной строки (и у строки под указателем) не должны сдвигать строки ниже.
        vm.SearchText = "а";
        Render();
        var list = window.FindControl<ListBox>("CatalogList")!;
        double[] ListTops() => [.. list.GetVisualDescendants().OfType<ListBoxItem>().Select(i => i.TranslatePoint(default, list)!.Value.Y)];
        Assert.True(vm.ListItems.Count >= 3);
        vm.SelectedListItem = null;
        Render();
        var before = ListTops();
        vm.SelectedListItem = vm.ListItems[0];
        Render();
        Assert.Contains(list.GetVisualDescendants().OfType<StackPanel>(), p => p.Classes.Contains("rowLaunch") && p.IsVisible);
        Assert.Equal(before, ListTops());

        // То же в дереве.
        vm.SearchText = string.Empty;
        Render();
        var tree = window.FindControl<TreeView>("CatalogTree")!;
        double[] TreeTops() => [.. tree.GetVisualDescendants().OfType<TreeViewItem>().Select(i => i.TranslatePoint(default, tree)!.Value.Y)];
        vm.SelectedTreeItem = null;
        Render();
        var treeBefore = TreeTops();
        vm.SelectedTreeItem = vm.TreeItems.OfType<ViewModels.FolderNodeViewModel>().Single(f => f.Name == "Рабочие").Children[0];
        Render();
        Assert.Equal(treeBefore, TreeTops());
        window.Close();
    }

    [AvaloniaFact]
    public async Task Two_line_rows_show_platform_mode_and_last_launch_under_name()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);
        var vm = fixture.ViewModel;
        var headers = window.FindControl<Grid>("ColumnHeaders")!;
        var tree = window.FindControl<TreeView>("CatalogTree")!;
        bool HeaderCellsVisible() => headers.Children.OfType<TextBlock>().Where(t => t.Classes.Contains("cell")).Any(t => t.IsVisible);
        StackPanel[] Details(Control root) => [.. root.GetVisualDescendants().OfType<StackPanel>().Where(p => p.Classes.Contains("rowDetails"))];
        Assert.False(vm.TwoLineRows); // по умолчанию — колонки
        Assert.True(HeaderCellsVisible());
        Assert.All(Details(tree), p => Assert.False(p.IsVisible));

        // Включается в окне настроек («Внешний вид») и сохраняется.
        var settings = new ViewModels.SettingsViewModel(vm.CurrentSettings) { TwoLineRows = true };
        Assert.True(settings.IsAppearanceDirty);
        vm.ApplySettings(settings.Result);
        Render();
        Assert.True(vm.TwoLineRows);
        Assert.True(fixture.Settings.Settings.Ui.TwoLineRows);

        // Колонок нет: под наименованием — платформа, режим запуска (и последний запуск, если был).
        Assert.False(HeaderCellsVisible());
        var row = tree.GetVisualDescendants().OfType<Grid>().First(g => g.Classes.Contains("baseRow") && g.IsEffectivelyVisible);
        Assert.All(row.Children.OfType<TextBlock>().Where(t => t.Classes.Contains("cell")), t => Assert.False(t.IsVisible));
        var details = Details(row).Single();
        Assert.True(details.IsEffectivelyVisible);
        var name = row.GetVisualDescendants().OfType<TextBlock>().First(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text));
        Assert.True(details.TranslatePoint(default, row)!.Value.Y >= name.Bounds.Height);
        var texts = details.Children.OfType<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text).ToList();
        var node = (ViewModels.BaseNodeViewModel)row.DataContext!;
        Assert.Equal(node.Base.PlatformText, texts[0]);
        Assert.Equal("·  " + node.Base.ClientShortText, texts[1]);

        // Кнопки запуска — в первой строке, высоту строк не меняют (поиск — плоский список).
        vm.SearchText = "а";
        Render();
        var list = window.FindControl<ListBox>("CatalogList")!;
        Assert.All(Details(list), p => Assert.True(p.IsEffectivelyVisible));
        double[] ListTops() => [.. list.GetVisualDescendants().OfType<ListBoxItem>().Select(i => i.TranslatePoint(default, list)!.Value.Y)];
        vm.SelectedListItem = null;
        Render();
        var before = ListTops();
        vm.SelectedListItem = vm.ListItems[0];
        Render();
        Assert.Equal(before, ListTops());
        Snapshot(window, "18b-two-line-rows");

        // Выключается обратно.
        vm.TwoLineRows = false;
        Render();
        Assert.True(HeaderCellsVisible());
        Assert.All(Details(list), p => Assert.False(p.IsEffectivelyVisible));
        Assert.False(fixture.Settings.Settings.Ui.TwoLineRows);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Row_launch_button_left_of_name_is_always_visible_and_opens_mode_menu()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);
        var vm = fixture.ViewModel;
        Assert.False(vm.IsRowLaunchLeft); // по умолчанию — справа

        // Выбирается в окне настроек («Внешний вид») и сохраняется.
        var settings = new ViewModels.SettingsViewModel(vm.CurrentSettings) { RowLaunchPlacementIndex = 1 };
        Assert.True(settings.IsAppearanceDirty);
        Assert.Contains("видна всегда", settings.RowLaunchHint, StringComparison.Ordinal);
        vm.ApplySettings(settings.Result);
        Assert.True(vm.IsRowLaunchLeft);
        Assert.Equal(Core.Settings.RowLaunchPlacement.Left, fixture.Settings.Settings.Ui.RowLaunchPlacement);

        vm.SearchText = "а";
        vm.SelectedListItem = null;
        vm.ToggleSelectionModeCommand.Execute(null);
        Render();
        var list = window.FindControl<ListBox>("CatalogList")!;
        Grid[] Rows() => [.. list.GetVisualDescendants().OfType<Grid>().Where(g => g.Classes.Contains("baseRow"))];
        CheckBox Box(Grid row) => row.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Classes.Contains("rowCheck"));
        Button Menu(Grid row) => row.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("rowLaunchMenu"));
        StackPanel Buttons(Grid row) => row.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Classes.Contains("rowLaunch"));
        double NameX(Grid row) => row.GetVisualDescendants().OfType<HighlightTextBlock>().Single().TranslatePoint(default, row)!.Value.X;

        // Во всех строках флажок первый, затем ▶ слева от имени — и без выделения; три кнопки справа не показываются.
        Assert.True(Rows().Length >= 3);
        Assert.All(Rows(), r =>
        {
            var box = Box(r);
            var boxX = box.TranslatePoint(default, r)!.Value.X;
            var menuX = Menu(r).TranslatePoint(default, r)!.Value.X;
            Assert.True(box.IsEffectivelyVisible);
            Assert.True(boxX < 1);
            Assert.True(boxX + box.Bounds.Width <= menuX + 0.5);
            Assert.True(Menu(r).IsEffectivelyVisible);
            Assert.True(NameX(r) >= menuX + Menu(r).Bounds.Width);
            Assert.False(Buttons(r).IsVisible);
        });
        Assert.Single(Rows().Select(NameX).Distinct()); // имена — на одной линии
        var tops = list.GetVisualDescendants().OfType<ListBoxItem>().Select(i => i.Bounds.Y).ToList();

        // Щелчок по ▶ выделяет строку и открывает меню, но базу не запускает.
        var second = Rows()[1];
        Menu(second).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Render();
        Assert.Same(second.DataContext, vm.SelectedListItem);
        Assert.Empty(fixture.Processes.Started);
        Assert.False(Buttons(second).IsVisible); // и у выделенной — только ▶
        Assert.Equal(tops, list.GetVisualDescendants().OfType<ListBoxItem>().Select(i => i.Bounds.Y).ToList());
        Snapshot(window, "18c-row-launch-left");

        // Меню: три режима запуска для базы этой строки.
        var infoBase = ((ViewModels.BaseListItemViewModel)second.DataContext!).Base;
        var menu = ((MainWindow)window).CreateRowLaunchMenu(vm, infoBase);
        var items = menu.Items.OfType<MenuItem>().ToList();
        Assert.Equal(["1С: Предприятие", "Конфигуратор", "Запустить с параметрами…"], items.Select(i => (string)i.Header!));
        Assert.All(items, i => Assert.Same(infoBase, i.CommandParameter));
        items[1].Command!.Execute(items[1].CommandParameter);
        await WaitAsync(() => fixture.Processes.Started.Count == 1);
        Assert.Equal("DESIGNER", fixture.Processes.Started[0].Arguments[0]);

        // То же в дереве: флажок первый, затем ▶ в начале строки базы.
        vm.SearchText = string.Empty;
        Render();
        var tree = window.FindControl<TreeView>("CatalogTree")!;
        var treeRow = tree.GetVisualDescendants().OfType<Grid>().First(g => g.Classes.Contains("baseRow") && g.IsEffectivelyVisible);
        var treeBox = Box(treeRow);
        var treeBoxX = treeBox.TranslatePoint(default, treeRow)!.Value.X;
        var treeMenuX = Menu(treeRow).TranslatePoint(default, treeRow)!.Value.X;
        Assert.True(treeBox.IsEffectivelyVisible);
        Assert.True(treeBoxX < 1);
        Assert.True(treeBoxX + treeBox.Bounds.Width <= treeMenuX + 0.5);
        Assert.True(Menu(treeRow).IsEffectivelyVisible);

        // Обратно — справа: ▶ нет.
        vm.RowLaunchPlacementIndex = 0;
        Render();
        Assert.False(Menu(treeRow).IsVisible);
        Assert.Equal(Core.Settings.RowLaunchPlacement.Right, fixture.Settings.Settings.Ui.RowLaunchPlacement);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Running_base_has_green_dot_right_after_its_name()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);
        var vm = fixture.ViewModel;
        fixture.CacheUsage.Processes.Add(new Platform.Abstractions.PlatformProcess(1, "1cv8c", @"1cv8c.exe ENTERPRISE /S ""srv-1c\buh_prod"""));
        fixture.CacheUsage.Processes.Add(new Platform.Abstractions.PlatformProcess(2, "1cv8c", @"1cv8c.exe ENTERPRISE /S ""srv-1c\zup"""));
        await vm.RefreshRunningAsync();
        Render();

        var tree = window.FindControl<TreeView>("CatalogTree")!;
        Grid Row(string name) => tree.GetVisualDescendants().OfType<Grid>()
            .Single(g => g.Classes.Contains("baseRow") && g.DataContext is ViewModels.BaseNodeViewModel n && n.Name == name);
        Ellipse Dot(Grid row) => row.GetVisualDescendants().OfType<Ellipse>().Single(e => e.Classes.Contains("runningDot"));
        TextBlock NameText(Grid row) => row.GetVisualDescendants().OfType<TextBlock>()
            .First(t => t.Text == ((ViewModels.BaseNodeViewModel)row.DataContext!).Name);

        // Точка — сразу за текстом имени, а не у края колонки; у незапущенной базы её нет.
        var buh = Row("Бухгалтерия предприятия");
        Assert.True(Dot(buh).IsEffectivelyVisible);
        Assert.Equal("Открыта в 1С: тонкий клиент", ToolTip.GetTip(Dot(buh)));
        var nameRight = NameText(buh).TranslatePoint(new Point(NameText(buh).Bounds.Width, 0), buh)!.Value.X;
        var dotLeft = Dot(buh).TranslatePoint(default, buh)!.Value.X;
        Assert.InRange(dotLeft - nameRight, 0, 10);
        Assert.True(Dot(buh).Bounds.Width >= 10);
        Assert.False(Dot(Row("Розница (тест)")).IsVisible);
        Snapshot(window, "18d-running-dot");

        // Узко: длинное имя обрезается, точка остаётся видна внутри колонки наименования.
        window.Width = 900;
        Render();
        var zup = Row("Зарплата и управление персоналом");
        Assert.True(Dot(zup).IsEffectivelyVisible);
        Assert.True(NameText(zup).Bounds.Width < NameText(zup).DesiredSize.Width || NameText(zup).TextLayout.TextLines[0].HasCollapsed, "имя должно быть обрезано");
        var platform = zup.Children.OfType<TextBlock>().Single(t => t.Classes.Contains("platform"));
        Snapshot(window, "18e-running-dot-narrow");
        Assert.True(Dot(zup).TranslatePoint(new Point(Dot(zup).Bounds.Width, 0), zup)!.Value.X <= platform.Bounds.X);

        // Выключили — точек нет.
        vm.HighlightRunning = false;
        Render();
        Assert.False(Dot(Row("Бухгалтерия предприятия")).IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Row_launch_buttons_show_on_selected_row_and_launch_its_base()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);
        var tree = window.FindControl<TreeView>("CatalogTree")!;
        var node = fixture.ViewModel.TreeItems.OfType<ViewModels.FolderNodeViewModel>().Single(f => f.Name == "Рабочие").Children
            .OfType<ViewModels.BaseNodeViewModel>().Single(n => n.Name == "Бухгалтерия предприятия");
        fixture.ViewModel.SelectedTreeItem = node;
        Render();

        StackPanel[] RowButtons() => [.. tree.GetVisualDescendants().OfType<StackPanel>().Where(p => p.Classes.Contains("rowLaunch"))];
        var visible = Assert.Single(RowButtons(), p => p.IsVisible); // только у выделенной строки
        Assert.Same(node, visible.DataContext);
        Snapshot(window, "18-row-launch");

        // Кнопки — в колонке наименования: правее имени, левее колонки «Платформа».
        var row = visible.FindAncestorOfType<Grid>()!;
        Assert.Equal(0, Grid.GetColumn(visible.FindAncestorOfType<DockPanel>()!));
        double Left(Control c) => c.TranslatePoint(default, row)!.Value.X;
        var platform = row.Children.OfType<TextBlock>().Single(t => t.Classes.Contains("platform"));
        Assert.True(Left(visible) + visible.Bounds.Width <= Left(platform));

        Button RowButton(string kind) => visible.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains(kind));
        Assert.Equal(3, visible.GetVisualDescendants().OfType<Button>().Count(b => b.IsVisible)); // кнопка 1C:EDT — только у связанной с проектом базы

        // «Конфигуратор» в строке запускает именно эту базу.
        RowButton("designer").Command!.Execute(RowButton("designer").CommandParameter);
        await WaitAsync(() => fixture.Processes.Started.Count == 1);
        Assert.Equal("DESIGNER", fixture.Processes.Started[0].Arguments[0]);
        Assert.Contains("buh_prod", string.Join(' ', fixture.Processes.Started[0].Arguments), StringComparison.Ordinal);

        // «Запустить с параметрами» — окно параметров для этой базы.
        ViewModels.LaunchParametersViewModel? asked = null;
        fixture.Dialogs.LaunchParameters = form =>
        {
            asked = form;
            return (false, null);
        };
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)RowButton("parameters").Command!).ExecuteAsync(RowButton("parameters").CommandParameter);
        Assert.Contains("Бухгалтерия предприятия", asked!.Title, StringComparison.Ordinal);

        // Настройка выключает кнопки.
        fixture.ViewModel.ShowRowLaunchButtons = false;
        Render();
        Assert.All(tree.GetVisualDescendants().OfType<Panel>().Where(p => p.Classes.Contains("rowLaunchCell")), p => Assert.False(p.IsEffectivelyVisible));
        Assert.False(fixture.Settings.Settings.Ui.ShowRowLaunchButtons);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Side_launch_buttons_can_be_hidden_and_empty_right_panel_collapses()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);
        var vm = fixture.ViewModel;

        vm.ShowSideLaunchButtons = false;
        Render();
        Assert.False(window.FindControl<StackPanel>("LaunchButtons")!.IsVisible);
        Assert.True(window.FindControl<Border>("DetailsBorder")!.IsVisible); // свойства базы остались
        Assert.False(fixture.Settings.Settings.Ui.ShowSideLaunchButtons);

        vm.ShowDetails = false; // справа больше нечего показывать — колонка убирается, список во всю ширину
        Render();
        Assert.False(window.FindControl<Border>("DetailsBorder")!.IsVisible);
        Assert.False(window.FindControl<GridSplitter>("DetailsSplitter")!.IsVisible);
        Assert.Equal(0, window.FindControl<Grid>("BodyGrid")!.ColumnDefinitions[2].ActualWidth);
        Snapshot(window, "19-no-right-panel");

        vm.ShowSideLaunchButtons = true;
        Render();
        // Кнопки запуска теперь внутри свойств: без свойств колонка не возвращается.
        Assert.False(window.FindControl<Border>("DetailsBorder")!.IsVisible);
        Assert.Equal(0, window.FindControl<Grid>("BodyGrid")!.ColumnDefinitions[2].ActualWidth);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Status_bar_button_toggles_details_panel()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);
        var toggle = window.FindControl<ToggleButton>("DetailsToggle")!;
        Assert.True(toggle.IsChecked);
        Snapshot(window, "08-details-on");

        toggle.IsChecked = false;
        Render();

        Assert.False(fixture.ViewModel.ShowDetails);
        Assert.False(fixture.Settings.Settings.Ui.ShowDetails); // запоминается
        Assert.False(window.FindControl<Border>("DetailsBorder")!.IsVisible);
        Assert.False(window.FindControl<ScrollViewer>("BasePropertiesScroll")!.IsVisible);
        Snapshot(window, "09-details-off");

        toggle.IsChecked = true;
        Render();
        Assert.True(fixture.ViewModel.ShowDetails);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Platform_cell_click_opens_version_choice()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);
        var vm = fixture.ViewModel;
        vm.SetListViewCommand.Execute(null);
        Render();

        var node = vm.TreeItems.OfType<BaseNodeViewModel>().Single(n => n.Name == "Копия бухгалтерии");
        var platform = window.GetVisualDescendants().OfType<TextBlock>()
            .First(t => t.Classes.Contains("platform") && t.DataContext is BaseListItemViewModel item
                && item.Base.Name == "Копия бухгалтерии" && t.IsEffectivelyVisible);
        fixture.Dialogs.ChoiceAnswer = 2; // 8.3.27.2130 после «Как в списке баз»

        var point = platform.TranslatePoint(new Point(platform.Bounds.Width / 2, platform.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        await Task.Yield();
        Render();

        Assert.Single(fixture.Dialogs.Choices);
        Assert.Equal("8.3.27.2130", node.Base.PlatformVersionOverride);
        Assert.False(node.Base.IsPlatformMissing);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Connection_row_has_copy_and_open_folder_buttons()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);
        fixture.ViewModel.IsTreeMode = false;
        fixture.ViewModel.SelectedListItem = fixture.ViewModel.ListItems.Single(i => i.Base.Name == "Копия бухгалтерии");
        Render();

        var copy = window.FindControl<Button>("CopyConnectionButton")!;
        var open = window.FindControl<Button>("OpenBaseFolderButton")!;
        Assert.True(copy.IsEffectivelyVisible);
        Assert.True(open.IsEffectivelyVisible);
        // Значки кнопок запуска — цвета надписи: на синей «1С: Предприятие» — белые, не серые по умолчанию.
        foreach (var name in new[] { "LaunchEnterpriseButton" })
        {
            var button = window.FindControl<Button>(name)!;
            var icon = button.GetVisualDescendants().OfType<ToolIcon>().Single();
            var caption = button.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "Запустить");
            Assert.NotNull(icon.Foreground);
            Assert.Equal((icon.Foreground as Avalonia.Media.ISolidColorBrush)?.Color, (caption.Foreground as Avalonia.Media.ISolidColorBrush)?.Color);
        }

        // Строка состояния: адрес выделенной базы и копирование строки подключения.
        Assert.Equal(@"C:\Bases\BuhCopy", window.FindControl<TextBlock>("StatusAddressText")!.Text);
        var statusCopy = window.FindControl<Button>("StatusCopyConnectionButton")!;
        Assert.True(statusCopy.IsEffectivelyVisible);
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)statusCopy.Command!).ExecuteAsync(null);
        Assert.Equal(@"File=""C:\Bases\BuhCopy"";", fixture.Shell.ClipboardText);

        Snapshot(window, "10-details-file-base");

        copy.Command!.Execute(copy.CommandParameter);
        await WaitAsync(() => fixture.Shell.ClipboardText is not null);
        Assert.Equal("""File="C:\Bases\BuhCopy";""", fixture.Shell.ClipboardText);

        // У серверной базы каталога нет — кнопка скрыта.
        fixture.ViewModel.SelectedListItem = fixture.ViewModel.ListItems.Single(i => i.Base.Name == "Бухгалтерия предприятия");
        Render();
        Assert.False(open.IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Choice_dialog_returns_selected_option_or_null_on_cancel()
    {
        var owner = new Window();
        owner.Show();
        async Task<int?> Choose(int index, bool cancel = false)
        {
            var task = MessageDialog.ChooseAsync(owner, "Стартер 1С", "Какой запустить?", ["Program Files", "Program Files (x86)"]);
            Render();
            var dialog = owner.OwnedWindows.OfType<MessageDialog>().Single();
            var list = dialog.GetLogicalDescendants().OfType<ListBox>().Single();
            Assert.Equal(["Program Files", "Program Files (x86)"], list.ItemsSource!.Cast<string>());
            var buttons = dialog.GetLogicalDescendants().OfType<Button>().ToList();
            Assert.Equal(["Выбрать", "Отмена"], buttons.Select(b => (string)b.Content!));
            if (cancel)
            {
                buttons.Single(b => (string)b.Content! == "Отмена").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            }
            else
            {
                list.SelectedIndex = index;
                buttons.Single(b => (string)b.Content! == "Выбрать").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            }
            Render();
            return await task;
        }

        Assert.Equal(1, await Choose(1));
        Assert.Equal(0, await Choose(0));
        Assert.Null(await Choose(0, cancel: true));
        owner.Close();
    }

    [AvaloniaFact]
    public async Task Choice_dialog_shows_many_options_in_scrollable_list()
    {
        var owner = new Window();
        owner.Show();
        var options = Enumerable.Range(0, 20).Select(i => $"8.3.{i}.{1000 + i}").ToList();
        var task = MessageDialog.ChooseAsync(owner, "Выбор версии платформы", "Версия платформы для «db_retail»:", options);
        Render();
        var dialog = owner.OwnedWindows.OfType<MessageDialog>().Single();
        var list = dialog.GetLogicalDescendants().OfType<ListBox>().Single();

        Assert.Equal(options.Count, list.ItemCount);
        Assert.True(list.Bounds.Height <= 280.5);
        Assert.True(list.Bounds.Height > 100);
        Assert.True(list.Bounds.Height < dialog.Bounds.Height);
        MainWindowTests.Snapshot(dialog, "61-platform-choice-list");
        list.SelectedIndex = options.Count - 1;
        dialog.GetLogicalDescendants().OfType<Button>().Single(b => (string)b.Content! == "Выбрать")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Render();

        Assert.Equal(options.Count - 1, await task);
        owner.Close();
    }
    [AvaloniaFact]
    public async Task List_columns_are_resized_by_dragging_header_border()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);
        var header = window.FindControl<Grid>("ColumnHeaders")!.Children.OfType<TextBlock>().Single(t => t.Classes.Contains("platform"));
        TextBlock RowCell() => window.FindControl<TreeView>("CatalogTree")!.GetVisualDescendants().OfType<TextBlock>()
            .First(t => t.Classes.Contains("platform") && t.IsEffectivelyVisible);
        Assert.Equal(120, header.Bounds.Width, tolerance: 0.5);
        Assert.Equal(120, RowCell().Bounds.Width, tolerance: 0.5);

        // Граница слева от «Платформы»: на 60 пикселей влево — колонка шире, и в заголовке, и в строках.
        var grip = window.FindControl<Border>("PlatformColumnGrip")!;
        var start = grip.TranslatePoint(new Point(grip.Bounds.Width / 2, grip.Bounds.Height / 2), window)!.Value;
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(start + new Point(-30, 0));
        window.MouseMove(start + new Point(-60, 0));
        window.MouseUp(start + new Point(-60, 0), MouseButton.Left);
        Render();

        Assert.Equal(180, header.Bounds.Width, tolerance: 0.5);
        Assert.Equal(180, RowCell().Bounds.Width, tolerance: 0.5);
        Assert.Equal(180, fixture.Settings.Settings.Ui.ColumnWidths["Platform"]); // запоминается
        Assert.Equal(100, fixture.ViewModel.ModeColumnWidth); // соседние не меняются
        Snapshot(window, "20-column-widths");

        // Не уже и не шире пределов; ширина по умолчанию в настройках не хранится.
        fixture.ViewModel.SetColumnWidth(ListColumn.Mode, 5);
        Assert.Equal(MainWindowViewModel.MinColumnWidth, fixture.ViewModel.ModeColumnWidth);
        fixture.ViewModel.SetColumnWidth(ListColumn.Mode, 5000);
        Assert.Equal(MainWindowViewModel.MaxColumnWidth, fixture.ViewModel.ModeColumnWidth);
        fixture.ViewModel.SetColumnWidth(ListColumn.Mode, null);
        Assert.False(fixture.Settings.Settings.Ui.ColumnWidths.ContainsKey("Mode"));

        // Двойной щелчок по границе — ширина по умолчанию.
        var point = grip.TranslatePoint(new Point(grip.Bounds.Width / 2, grip.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Render();
        Assert.Equal(120, header.Bounds.Width, tolerance: 0.5);
        Assert.Empty(fixture.Settings.Settings.Ui.ColumnWidths);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Splitter_resizes_details_panel_and_width_is_remembered()
    {
        using var fixture = new ViewModelFixture();
        fixture.Settings.Settings.Ui.DetailsWidth = 360;
        var window = await OpenAsync(fixture);
        window.Width = 1200; // панель кнопок «Стиля 1» широкая: поле поиска должно успевать за панелью подробностей
        Render();
        var splitter = window.FindControl<GridSplitter>("DetailsSplitter")!;
        var search = window.FindControl<TextBox>("SearchBox")!;
        var tree = window.FindControl<TreeView>("CatalogTree")!;
        double RightEdge(Control c) => c.TranslatePoint(new Point(c.Bounds.Width, 0), window)!.Value.X;

        Assert.Equal(360, window.FindControl<Grid>("BodyGrid")!.ColumnDefinitions[2].ActualWidth);
        // Панель команд слева в верхней строке (она же заголовок окна); поле поиска — перед меню ≡, ширины панели подробностей.
        var toolbar = window.FindControl<Panel>("ToolbarPanel")!;
        var menu = window.FindControl<Button>("MenuButton")!;
        var theme = window.FindControl<Button>("ThemeButton")!; // слева от меню ≡
        double LeftEdge(Control c) => c.TranslatePoint(default, window)!.Value.X;
        Assert.Equal(8, LeftEdge(window.FindControl<Border>("TopToolbarHost")!), tolerance: 1.5);
        Assert.True(LeftEdge(search) > RightEdge(toolbar));
        Assert.Equal(LeftEdge(theme) - 8, RightEdge(search), tolerance: 1.5); // поиск — перед кнопкой темы
        Assert.True(RightEdge(theme) < LeftEdge(menu)); // тема — слева от меню ≡
        Assert.Equal(360 - 12, search.Bounds.Width, tolerance: 1.5); // ширины содержимого панели подробностей

        fixture.ViewModel.SelectedTreeItem = fixture.ViewModel.TreeItems.OfType<ViewModels.FolderNodeViewModel>()
            .SelectMany(f => f.Children).OfType<ViewModels.BaseNodeViewModel>().First();
        Render();
        var launch = window.FindControl<Button>("LaunchEnterpriseButton")!;
        var launchWidth = launch.Bounds.Width;

        // Тянем разделитель на 100 пикселей влево — панель шире.
        var start = splitter.TranslatePoint(new Point(2, 200), window)!.Value;
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(start + new Point(-50, 0));
        window.MouseMove(start + new Point(-100, 0));
        window.MouseUp(start + new Point(-100, 0), MouseButton.Left);
        Render();

        Assert.Equal(460, fixture.ViewModel.DetailsWidth, tolerance: 1);
        Assert.True(launch.Bounds.Width > launchWidth); // кнопка запуска тянется по ширине панели, как в превью
        Assert.Equal(460, fixture.Settings.Settings.Ui.DetailsWidth, tolerance: 1);
        Assert.Equal(LeftEdge(theme) - 8, RightEdge(search), tolerance: 1.5); // поиск — перед кнопкой темы
        Snapshot(window, "11-details-wide");

        // Свойства скрыты — кнопки запуска остаются на месте, ширина колонки и поиска прежние.
        var searchWidth = search.Bounds.Width;
        var treeRight = RightEdge(tree);
        fixture.ViewModel.ShowDetails = false;
        Render();
        Assert.False(window.FindControl<Panel>("PropertiesPanel")!.IsEffectivelyVisible);
        Assert.False(window.FindControl<ScrollViewer>("BasePropertiesScroll")!.IsEffectivelyVisible);
        Assert.True(RightEdge(tree) > treeRight); // список занимает скрытую колонку свойств
        Assert.Equal(0, window.FindControl<Grid>("BodyGrid")!.ColumnDefinitions[2].ActualWidth);
        Assert.Equal(LeftEdge(theme) - 8, RightEdge(search), tolerance: 1.5); // поиск — перед кнопкой темы
        Assert.Equal(searchWidth, search.Bounds.Width, tolerance: 0.5);
        Snapshot(window, "09b-properties-hidden");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Editor_offers_installed_platform_versions()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        fixture.ViewModel.SelectedTreeItem = fixture.ViewModel.TreeItems.OfType<ViewModels.BaseNodeViewModel>().Single(n => n.Name == "Копия бухгалтерии");
        ViewModels.InfoBaseEditorViewModel? editor = null;
        fixture.Dialogs.InfoBaseEditor = e =>
        {
            editor = e;
            return false;
        };
        await fixture.ViewModel.EditCommand.ExecuteAsync(null);

        Assert.Equal(new[] { "8.5", "8.3", "8.5.1.1150", "8.3.27.2130", "8.3.24.1667" }, editor!.PlatformVersions);

        var window = new InfoBaseEditorWindow(editor);
        window.Show();
        Render();
        var box = window.FindControl<ComboBox>("VersionBox")!;
        Assert.Equal("8.3.22", box.Text); // версия из списка баз, которой нет среди установленных, — как есть

        box.SelectedItem = "8.3.24.1667";
        Render();
        Assert.Equal("8.3.24.1667", editor.Version);

        box.IsDropDownOpen = true;
        Render();
        Snapshot(window, "12-editor-versions");
        box.IsDropDownOpen = false;

        editor.Version = "8.3.25";
        Render();
        Assert.Equal("8.3.25", box.Text);
        Assert.True(editor.TryAccept());
        Assert.Equal("8.3.25", editor.Result!.Version);
        window.Close();
    }

    [AvaloniaFact]
    public async Task One_off_window_shows_platform_choice()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        ViewModels.LaunchParametersViewModel? form = null;
        fixture.Dialogs.LaunchParameters = f =>
        {
            form = f;
            return (false, null);
        };
        await fixture.ViewModel.LaunchWithParametersCommand.ExecuteAsync(fixture.Base("Бухгалтерия предприятия"));

        var window = new LaunchParametersWindow(form!);
        window.Show();
        Render();
        Assert.True(window.FindControl<ComboBox>("PlatformBox")!.IsEffectivelyVisible);
        Assert.Equal(4, window.FindControl<ComboBox>("PlatformBox")!.ItemCount);
        Snapshot(window, "13-one-off-platform");
        window.Close();
    }

    [AvaloniaFact]
    public async Task List_view_controls_live_in_context_menu_and_work_only_in_tree()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);
        var vm = fixture.ViewModel;
        vm.ToggleFavoriteCommand.Execute(fixture.Base("Бухгалтерия предприятия"));
        Render();
        var menu = window.GetVisualDescendants().OfType<Panel>().Select(p => p.ContextMenu).First(m => m is not null)!;
        var items = menu.Items.OfType<MenuItem>().ToDictionary(i => (string)i.Header!);
        var view = items["Вид"];
        Assert.Equal(
            ["Дерево", "Список", "Развернуть все папки", "Свернуть все папки"],
            view.Items.OfType<MenuItem>().Select(i => (string)i.Header!));
        Assert.Null(window.FindControl<Button>("ViewModeButton"));
        Assert.Null(window.FindControl<Button>("ExpandAllButton"));
        Assert.Null(window.FindControl<Button>("CollapseAllButton"));
        var treeItem = view.Items.OfType<MenuItem>().Single(i => (string)i.Header! == "Дерево");
        var listItem = view.Items.OfType<MenuItem>().Single(i => (string)i.Header! == "Список");
        var collapse = view.Items.OfType<MenuItem>().Single(i => (string)i.Header! == "Свернуть все папки");
        var expand = view.Items.OfType<MenuItem>().Single(i => (string)i.Header! == "Развернуть все папки");
        var listPanel = window.GetVisualDescendants().OfType<Panel>().First(p => p.ContextMenu == menu);
        menu.Open(listPanel);
        Render();
        IEnumerable<ViewModels.FolderNodeViewModel> Folders() => vm.TreeItems.OfType<ViewModels.FolderNodeViewModel>();
        Assert.True(collapse.IsEnabled);
        Assert.True(expand.IsEnabled);

        collapse.Command!.Execute(null);
        Render();
        Assert.All(Folders(), f => Assert.False(f.IsExpanded));
        Assert.Contains("/Рабочие", fixture.Settings.Settings.Ui.CollapsedFolders);
        Snapshot(window, "14-collapsed");

        expand.Command!.Execute(null);
        Render();
        Assert.All(Folders(), f => Assert.True(f.IsExpanded));
        Assert.Empty(fixture.Settings.Settings.Ui.CollapsedFolders);

        // В поиске — только плоский список: «Дерево» и сворачивание папок недоступны.
        vm.SearchText = "бух";
        Render();
        menu.Open(listPanel);
        Render();
        Assert.False(collapse.IsEnabled);
        Assert.False(expand.IsEnabled);
        Assert.False(treeItem.IsEnabled);
        Assert.True(listItem.IsEnabled);
        vm.SearchText = string.Empty;
        vm.IsTreeMode = false;
        Render();
        menu.Open(listPanel);
        Render();
        Assert.False(collapse.IsEnabled);
        Assert.True(treeItem.IsEnabled);
        Assert.True(listItem.IsEnabled);
        menu.Close();
        // Пункты контекстного меню — со значками, как у кнопок главного окна.
        foreach (var header in new[] { "1С: Предприятие", "Конфигуратор", "Запустить с параметрами…", "Удалить", "Новая база…", "Избранное", "Копировать строку подключения" })
        {
            Assert.IsType<ToolIcon>(items[header].Icon);
        }

        // «Перейти»: каталог базы (только у файловых), каталог проекта 1C:EDT (только у проектов), каталоги кэша — подменю «Кэш».
        var goTo = items["Перейти"];
        var goToItems = goTo.Items.OfType<MenuItem>().ToDictionary(i => (string)i.Header!);
        Assert.Equal(new[] { "Каталог базы", "Каталог проекта", "Кэш" }, goToItems.Keys);
        Assert.Equal(
            new[] { "Программный кэш", "Пользовательский кэш" },
            goToItems["Кэш"].Items.OfType<MenuItem>().Select(i => (string)i.Header!));
        Assert.DoesNotContain(items.Keys, h => h.StartsWith("Открыть каталог", StringComparison.Ordinal));
        Assert.False(items["Изменить как текст…"].IsVisible); // скрыт, команда осталась

        string[] VisibleGoTo() => [.. goToItems.Values.Where(i => i.IsVisible).Select(i => (string)i.Header!)];
        vm.IsTreeMode = true;
        Render();
        var bases = vm.TreeItems.SelectMany(n => n is FolderNodeViewModel f ? f.Children.Prepend(n) : [n]).ToList();
        // Привязки пунктов работают у открытого меню.
        menu.Open(window.GetVisualDescendants().OfType<Panel>().First(p => p.ContextMenu == menu));
        vm.SelectedTreeItem = bases.OfType<BaseNodeViewModel>().Single(n => n.Name == "Копия бухгалтерии"); // файловая
        Render();
        Assert.True(goTo.IsVisible);
        Assert.Equal(["Каталог базы", "Кэш"], VisibleGoTo());
        goTo.Open();
        Render();
        Snapshot(window, "58-context-go-to");
        goTo.Close();
        vm.SelectedTreeItem = bases.OfType<BaseNodeViewModel>().First(n => !n.Base.IsFileBase); // серверная
        Render();
        Assert.True(goTo.IsVisible);
        Assert.Equal(["Кэш"], VisibleGoTo());
        vm.SelectedTreeItem = bases.OfType<FolderNodeViewModel>().First(); // папка — переходить некуда
        Render();
        Assert.False(goTo.IsVisible);
        menu.Close();

        // «Порядок»: выше, ниже и упорядочить папку — одним подменю; все недоступны (недавние, избранное) — недоступно и оно.
        var order = items["Порядок"];
        Assert.Equal(["Выше", "Ниже", "По наименованию"], order.Items.OfType<MenuItem>().Select(i => (string)i.Header!));
        Assert.IsType<Separator>(order.Items[2]);
        Assert.DoesNotContain(items.Keys, h => h is "Выше" or "Ниже" || h.StartsWith("Упорядочить", StringComparison.Ordinal));
        vm.SelectedTreeItem = bases.OfType<BaseNodeViewModel>().Single(n => n.Name == "Копия бухгалтерии");
        menu.Open(listPanel);
        Render();
        Assert.True(order.IsEnabled);
        order.Open();
        Render();
        Snapshot(window, "59-context-order");
        menu.Close();
        vm.IsRecentMode = true; // в недавних порядок не меняется
        vm.SelectedTreeItem = null;
        Render();
        menu.Open(listPanel);
        Render();
        Assert.False(order.IsEnabled);
        menu.Close();
        window.Close();
    }

    [AvaloniaFact]
    public async Task Toolbar_order_and_theme_button_cycles_themes()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);
        var vm = fixture.ViewModel;
        var toolbar = window.FindControl<Panel>("ToolbarPanel")!.Children.OfType<StackPanel>().Single().Children.OfType<Button>().ToList();
        // Сначала — правка списка и переключатель режимов, в конце — вид списка/дерева; тема и «Меню» (с настройками) —
        // в верхней строке справа (задача #31).
        Assert.Equal(new[] { "AddButton", "EditButton", "DeleteButton" }, toolbar.Take(3).Select(b => b.Name));
        Assert.DoesNotContain(toolbar, b => b.Name is "ViewModeButton" or "ExpandAllButton" or "CollapseAllButton");
        Assert.DoesNotContain(toolbar, b => b.Name is "ThemeButton" or "SettingsButton");
        var panel = window.FindControl<StackPanel>("ToolbarButtons")!;
        // Черты между группами («Стиль 1») не в счёт.
        var items = panel.Children.Where(c => !c.Classes.Contains("toolbarSeparator")).ToList();
        Assert.Equal(items.IndexOf(window.FindControl<Button>("DeleteButton")!) + 1, items.IndexOf(window.FindControl<Border>("ListFilterSwitch")!));

        var theme = window.FindControl<Button>("ThemeButton")!;
        var expected = new[] { ThemeMode.Light, ThemeMode.Dark, ThemeMode.System };
        Assert.True(vm.IsSystemTheme);
        Snapshot(window, "15-theme-system");
        foreach (var mode in expected)
        {
            theme.Command!.Execute(null);
            Avalonia.Application.Current!.RequestedThemeVariant = mode switch
            {
                ThemeMode.Light => Avalonia.Styling.ThemeVariant.Light,
                ThemeMode.Dark => Avalonia.Styling.ThemeVariant.Dark,
                _ => Avalonia.Styling.ThemeVariant.Light,
            };
            Render();
            Assert.Equal(mode, fixture.Shell.AppliedTheme);
            Assert.Equal(mode, fixture.Settings.Settings.Ui.Theme);
            Assert.Equal((int)mode, vm.ThemeIndex); // тот же выбор, что в настройках
            Snapshot(window, "15-theme-" + mode.ToString().ToLowerInvariant());
        }

        Assert.Contains("светлая", vm.ThemeToolTip, StringComparison.Ordinal);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Icon_style_switches_all_icons_and_is_saved()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);
        var vm = fixture.ViewModel;
        window.KeyTextInput("зуп");
        Render();
        window.KeyPress(Key.D, RawInputModifiers.Control, PhysicalKey.D, "d"); // «Избранное» в дереве
        window.KeyPress(Key.F4, RawInputModifiers.None, PhysicalKey.F4, null);
        await WaitAsync(() => fixture.Processes.Started.Count > 0);
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Render();

        Assert.Equal(IconStyle.Flat, vm.IconStyle); // «Стиль 1» — по умолчанию
        Assert.Equal(new[] { "Стиль 1", "Стиль 2" }, new ViewModels.SettingsViewModel(vm.CurrentSettings).IconStyleNames);
        var addIcon = window.FindControl<Button>("AddButton")!.GetVisualDescendants().OfType<ToolIcon>().Single();
        foreach (var (index, style) in new[] { (1, IconStyle.Plate), (0, IconStyle.Flat) })
        {
            vm.IconStyleIndex = index;
            foreach (var variant in new[] { Avalonia.Styling.ThemeVariant.Light, Avalonia.Styling.ThemeVariant.Dark })
            {
                Avalonia.Application.Current!.RequestedThemeVariant = variant;
                Render();
                Assert.Equal(style, ToolIcon.GetIconStyle(addIcon)); // стиль наследуется от окна
                Assert.Equal(style, fixture.Settings.Settings.Ui.IconStyle);
                Snapshot(window, $"16-icons-{style.ToString().ToLowerInvariant()}-{variant.Key.ToString()!.ToLowerInvariant()}");
            }
        }

        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
        window.Close();
    }

    [AvaloniaFact]
    public async Task Both_styles_have_flat_toolbar_with_larger_icons_and_mode_switch()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);
        var vm = fixture.ViewModel;
        var add = window.FindControl<Button>("AddButton")!;
        var thumb = window.FindControl<Border>("ListFilterThumb")!;
        var separators = window.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("toolbarSeparator")).ToList();

        // Панель плоская в обоих стилях значков; «Стиль 2» отличается только значками на плашке.
        Assert.Contains("flatToolbar", window.Classes);
        vm.IconStyleIndex = 1;
        Render();
        Assert.Contains("flatToolbar", window.Classes);
        Assert.Equal(26, add.GetVisualDescendants().OfType<ToolIcon>().Single().Bounds.Width);
        Assert.True(thumb.IsVisible);
        Assert.Equal(2, separators.Count(s => s.IsVisible));
        Snapshot(window, "16a-style2-flat");

        vm.IconStyleIndex = 0;
        Render();
        Assert.Equal(IconStyle.Flat, fixture.Settings.Settings.Ui.IconStyle);
        Assert.Equal((40, 40), (add.Bounds.Width, add.Bounds.Height));
        Assert.Equal(26, add.GetVisualDescendants().OfType<ToolIcon>().Single().Bounds.Width);
        Assert.Equal(22, window.FindControl<Button>("ThemeButton")!.GetVisualDescendants().OfType<Panel>().First(p => p.Classes.Contains("toolbarGlyph")).Bounds.Width); // как меню ≡
        Assert.Equal(2, separators.Count(s => s.IsVisible)); // правка | режимы и метки | сервис
        Assert.Equal(Avalonia.Media.Brushes.Transparent, add.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First().Background);

        // Тумблер: плашка под выбранным режимом, переезжает при переключении.
        Assert.True(thumb.IsVisible);
        Assert.Equal(0, thumb.Margin.Left);
        Assert.Equal(24, window.FindControl<RadioButton>("RecentButton")!.GetVisualDescendants().OfType<ToolIcon>().Single().Bounds.Width);
        Snapshot(window, "16b-style3-all");
        window.FindControl<RadioButton>("FavoritesButton")!.IsChecked = true;
        Assert.Equal(ViewModels.BaseListFilter.Favorites, vm.ListFilter);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Render();
        Assert.Equal(
            window.FindControl<RadioButton>("FavoritesButton")!.TranslatePoint(default, window)!.Value.X,
            thumb.TranslatePoint(default, window)!.Value.X, precision: 0);
        Snapshot(window, "16c-style3-favorites");
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        Render();
        Snapshot(window, "16d-style3-dark");
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
        window.Close();
    }

    [AvaloniaFact]
    public async Task Delete_button_uses_same_command_and_dialog_has_checked_flag()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);
        var delete = window.FindControl<Button>("DeleteButton")!;
        Assert.Same(fixture.ViewModel.DeleteCommand, delete.Command);

        var dialog = MessageDialog.AskWithOptionAsync(
            window,
            "Список баз",
            "Удалить «Копия бухгалтерии» из списка баз?" + Environment.NewLine + "Сама база (её данные) не удаляется.",
            "Удалить",
            "Удалить временные файлы информационной базы (4 КБ)",
            optionChecked: true);
        Render();
        var dialogWindow = window.OwnedWindows.OfType<MessageDialog>().Single();
        var option = dialogWindow.GetLogicalDescendants().OfType<CheckBox>().Single();
        Assert.True(option.IsChecked);
        Snapshot(dialogWindow, "16-delete-dialog");

        // Снять флажок и нажать «Удалить» (кнопка закрывает окно с true).
        option.IsChecked = false;
        dialogWindow.Close(true);
        var (accepted, deleteCache) = await dialog;
        Assert.True(accepted);
        Assert.False(deleteCache);
        window.Close();
    }

    [AvaloniaFact]
    public async Task F3_launches_enterprise_and_f6_opens_launch_with_parameters()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);
        window.KeyTextInput("зуп");
        Render();

        window.KeyPress(Key.F3, RawInputModifiers.None, PhysicalKey.F3, null);
        await WaitAsync(() => fixture.Processes.Started.Count == 1);
        Assert.Equal("ENTERPRISE", fixture.Processes.Started[0].Arguments[0]);

        fixture.Dialogs.LaunchParameters = _ => (true, LaunchMode.Designer);
        window.KeyPress(Key.F6, RawInputModifiers.None, PhysicalKey.F6, null);
        await WaitAsync(() => fixture.Processes.Started.Count == 2);
        Assert.Single(fixture.Dialogs.LaunchParameterForms);
        Assert.Equal("DESIGNER", fixture.Processes.Started[1].Arguments[0]);

        // Прежние сочетания больше не запускают Конфигуратор: Ctrl+Enter — ничего.
        window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
        Render();
        Assert.Equal(2, fixture.Processes.Started.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Ctrl_q_clears_search_from_list()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);
        window.KeyTextInput("бух");
        Render();
        window.FindControl<ListBox>("CatalogList")!.ContainerFromIndex(0)!.Focus();
        Render();

        window.KeyPress(Key.Q, RawInputModifiers.Control, PhysicalKey.Q, "q");
        Render();

        Assert.Equal(string.Empty, fixture.ViewModel.SearchText);
        Assert.True(fixture.ViewModel.ShowTree);
        Assert.True(window.FindControl<TextBox>("SearchBox")!.IsFocused);

        // Русская раскладка: та же физическая клавиша, символ «й».
        window.KeyTextInput("зуп");
        Render();
        window.KeyPress(Key.None, RawInputModifiers.Control, PhysicalKey.Q, "й");
        Render();
        Assert.Equal(string.Empty, fixture.ViewModel.SearchText);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Dark_theme_list_mode_snapshot()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);

        fixture.ViewModel.ThemeIndex = (int)ThemeMode.Dark;
        Assert.Equal(ThemeMode.Dark, fixture.Shell.AppliedTheme);
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark; // вместо поддельной службы темы
        fixture.ViewModel.IsTreeMode = false;
        fixture.ViewModel.SelectedListItem = fixture.ViewModel.ListItems[1];
        Render();

        Assert.True(window.FindControl<ListBox>("CatalogList")!.IsEffectivelyVisible);
        Snapshot(window, "04-dark-list");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Editing_keys_in_tree_keep_focus_after_rebuild()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);
        var tree = window.FindControl<TreeView>("CatalogTree")!;
        var retail = fixture.ViewModel.TreeItems.Single(n => n.Name == "Розница (тест)");
        fixture.ViewModel.SelectedTreeItem = retail;
        Render();
        tree.ContainerFromItem(retail)!.Focus(); // как после щелчка по элементу
        Render();

        window.KeyPress(Key.Up, RawInputModifiers.Alt, PhysicalKey.ArrowUp, null);
        await WaitAsync(() => fixture.ViewModel.TreeItems[1].Name == "Розница (тест)");
        Render();

        // Дерево перестроено — фокус вернулся на ту же базу, Del работает сразу.
        Assert.True(tree.IsKeyboardFocusWithin);
        fixture.Dialogs.ConfirmAnswer = false;
        window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
        await WaitAsync(() => fixture.Dialogs.Questions.Count == 1);
        Assert.Contains("Розница (тест)", fixture.Dialogs.Questions[0], StringComparison.Ordinal);

        var opened = false;
        fixture.Dialogs.InfoBaseEditor = _ =>
        {
            opened = true;
            return false; // отмена: правка списка не начинается и не переживает тест
        };
        window.KeyPress(Key.F2, RawInputModifiers.None, PhysicalKey.F2, null);
        await WaitAsync(() => opened);
        window.Close();
    }

    [AvaloniaFact]
    public void Editor_window_snapshot()
    {
        var editor = new ViewModels.InfoBaseEditorViewModel(
            new Core.Editing.InfoBaseDraft { Name = "Бухгалтерия", Kind = Core.Parsing.ConnectionKind.Server, Server = "srv-1c", InfobaseName = "buh", FolderPath = "/Рабочие", Version = "8.3" },
            ["/Рабочие", "/Архив"],
            isNew: false,
            new FakeFiles())
        {
            LaunchParametersEditor = _ => Task.CompletedTask,
        };
        var window = new InfoBaseEditorWindow(editor);
        window.Show();
        editor.InfobaseName = string.Empty;
        editor.TryAccept(); // показать ошибку проверки
        Render();

        Assert.True(editor.HasErrors);
        Snapshot(window, "05-editor");
        window.Close();
    }

    [AvaloniaFact]
    public void Launch_parameters_window_snapshot()
    {
        var form = new ViewModels.LaunchParametersViewModel(
            ViewModels.LaunchParametersKind.InfoBase,
            "Бухгалтерия",
            Core.Launching.ParameterLibrary.BuiltIn,
            ["/DisableStartupMessages", "/L ru"],
            new FakeFiles())
        {
            Parameters = "/UC 42",
            UserName = "Бухгалтер",
            HasSavedPassword = true,
            SavePassword = true,
        };
        var window = new LaunchParametersWindow(form);
        window.Show();
        Render();

        Assert.True(window.FindControl<TextBox>("ParametersBox")!.IsFocused);
        Assert.False(window.FindControl<Button>("EnterpriseButton")!.IsVisible);
        Snapshot(window, "06-launch-parameters");
        window.Close();
    }

    [AvaloniaFact]
    public void Launch_parameters_with_preset_mode_show_continue_and_enter_accepts_it()
    {
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
        var form = new ViewModels.LaunchParametersViewModel(
            ViewModels.LaunchParametersKind.OneOff, "Бухгалтерия", Core.Launching.ParameterLibrary.BuiltIn, [], new FakeFiles())
        {
            PresetMode = Core.Launching.LaunchMode.Designer,
        };
        var window = new LaunchParametersWindow(form);
        window.Show();
        Render();

        Assert.EndsWith("— Конфигуратор", window.Title, StringComparison.Ordinal);
        Assert.True(window.FindControl<Button>("ContinueButton")!.IsVisible);
        Assert.False(window.FindControl<Button>("EnterpriseButton")!.IsVisible);
        Assert.False(window.FindControl<Button>("DesignerButton")!.IsVisible);
        Snapshot(window, "06b-launch-parameters-continue");

        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Render();
        Assert.False(window.IsVisible); // «Продолжить» — кнопка по умолчанию
        Assert.Equal(Core.Launching.LaunchMode.Designer, form.Mode);
    }

    [AvaloniaFact]
    public async Task Cache_manager_window_snapshot()
    {
        using var fixture = new ViewModelFixture();
        fixture.AddCache("00000000-0000-0000-0000-000000000001", 3_500_000);
        fixture.AddCache("00000000-0000-0000-0000-000000000001", 120_000, roaming: true);
        fixture.AddCache("00000000-0000-0000-0000-000000000003", 800_000);
        fixture.AddCache("99999999-0000-0000-0000-000000000009", 1_200_000_000 / 1000);
        await fixture.LoadAsync();
        await fixture.ViewModel.CacheScanTask;

        ViewModels.CacheManagerViewModel? manager = null;
        fixture.Dialogs.CacheManager = m =>
        {
            manager = m;
            return Task.CompletedTask;
        };
        await fixture.ViewModel.OpenCacheManagerCommand.ExecuteAsync(null);
        manager!.SelectOrphansCommand.Execute(null);

        var window = new CacheManagerWindow(manager) { Width = 820, Height = 420 };
        window.Show();
        Render();

        Assert.Equal(3, window.FindControl<ListBox>("RowsList")!.ItemCount);
        Assert.True(window.FindControl<Button>("CleanButton")!.IsEffectivelyEnabled);
        Snapshot(window, "07-cache-manager");
        window.Close();
    }

    [AvaloniaFact]
    public void Parameter_templates_tab_adds_edits_and_deletes_from_keyboard()
    {
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
        var settings = new ViewModels.SettingsViewModel(new ViewModels.SettingsValues { ParameterTemplates = [ParameterLibrary.Custom("N Тест", "Тестовый вход")] });
        var form = settings.Templates;
        var settingsWindow = new SettingsWindow(settings);
        settingsWindow.Show();
        settingsWindow.FindControl<TabControl>("Tabs")!.SelectedIndex = 3; // «Шаблоны параметров»
        Render();
        var window = settingsWindow.GetVisualDescendants().OfType<ParameterTemplatesView>().Single(); // имена элементов — внутри вкладки

        var rows = window.FindControl<ListBox>("RowsList")!;
        Assert.Equal(form.Rows.Count, rows.ItemCount);
        Assert.False(window.FindControl<Button>("DeleteButton")!.IsEffectivelyEnabled);
        Assert.False(window.FindControl<Button>("EditButton")!.IsEffectivelyEnabled);
        Assert.DoesNotContain("/", window.FindControl<TextBox>("NewParameterBox")!.PlaceholderText, StringComparison.Ordinal);
        string RowTexts() => string.Join("|", rows.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
        Assert.DoesNotContain("/", RowTexts(), StringComparison.Ordinal); // в колонке «Параметр» — без «/»

        var parameter = window.FindControl<TextBox>("NewParameterBox")!;
        parameter.Focus();
        form.NewParameter = "L en";
        form.NewDescription = "Английский интерфейс";
        settingsWindow.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Render();
        Assert.Equal(2, form.CustomTemplates.Count);
        Assert.True(window.FindControl<Button>("DeleteButton")!.IsEffectivelyEnabled); // выделен добавленный

        // F2 в таблице — изменить: поля заполняются, Esc отменяет только изменение, окно остаётся открытым.
        rows.ContainerFromItem(form.SelectedRow!)!.Focus(); // как после щелчка по строке
        settingsWindow.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);
        Render();
        Assert.True(form.IsEditing);
        Assert.True(parameter.IsFocused);
        Assert.Equal("Применить", window.FindControl<TextBlock>("ApplyText")!.Text);
        Assert.True(window.FindControl<Button>("CancelEditButton")!.IsVisible);
        Snapshot(settingsWindow, "09-parameter-templates");
        settingsWindow.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Render();
        Assert.False(form.IsEditing);
        Assert.True(settingsWindow.IsVisible); // Esc отменил только изменение, окно настроек открыто

        rows.ContainerFromItem(form.SelectedRow!)!.Focus();
        settingsWindow.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        Render();
        Assert.Single(form.CustomTemplates);
        settingsWindow.Close();
    }

    [AvaloniaFact]
    public async Task About_window_shows_version_and_author()
    {
        using var fixture = new ViewModelFixture();
        await fixture.ViewModel.ShowAboutCommand.ExecuteAsync(null);
        var about = fixture.Dialogs.ShownAbout!;
        Assert.Equal("YetAnotherOneCLauncher", about.Product);
        Assert.Equal("Автор: Val", about.AuthorText);
        Assert.Matches(@"^\d+\.\d+\.\d+", about.Version);
        Assert.DoesNotContain("+", about.VersionText, StringComparison.Ordinal); // хеш коммита — коротко, в скобках

        var window = new AboutWindow(about);
        window.Show();
        Render();
        Assert.Equal("Автор: Val", window.FindControl<TextBlock>("AuthorText")!.Text);
        Snapshot(window, "08-about");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Minimized_window_hides_to_tray_and_comes_back_as_it_was()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);
        Assert.Null(window.TrayIcon); // настройка выключена — значка нет

        // Без настройки свёрнутое окно остаётся на панели задач.
        window.WindowState = WindowState.Minimized;
        Render();
        Assert.False(window.IsInTray);
        Assert.True(window.IsVisible);
        window.BringToFront();
        Assert.Equal(WindowState.Normal, window.WindowState);

        fixture.ViewModel.MinimizeToTray = true;
        Assert.True(window.TrayIcon!.IsVisible);
        window.WindowState = WindowState.Maximized;
        window.WindowState = WindowState.Minimized;
        Render();
        Assert.True(window.IsInTray);
        Assert.False(window.IsVisible);

        window.BringToFront(); // щелчок по значку или повторный запуск лаунчера
        Assert.True(window.IsVisible);
        Assert.False(window.IsInTray);
        Assert.Equal(WindowState.Maximized, window.WindowState);

        fixture.ViewModel.MinimizeToTray = false;
        Assert.False(window.TrayIcon.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Link_in_search_shows_card_and_enter_adds_and_launches()
    {
        using var fixture = new ViewModelFixture();
        var window = await OpenAsync(fixture);

        window.KeyTextInput("https://server/buh/ru_RU/#e1cib/app");
        Render();

        Assert.True(window.FindControl<Border>("LinkCardHost")!.IsEffectivelyVisible);
        Assert.False(window.FindControl<ListBox>("CatalogList")!.IsEffectivelyVisible);
        Assert.Equal("buh", window.FindControl<TextBox>("LinkNameBox")!.Text);
        Assert.True(fixture.ViewModel.ShowLinkCard);
        fixture.ViewModel.Link.Folder = "/Рабочие";
        fixture.ViewModel.Link.TagPicker.PickCommand.Execute("бух");
        fixture.ViewModel.Link.TagPicker.PickCommand.Execute("прод");
        Render();
        Snapshot(window, "70-link-card");

        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        await WaitAsync(() => fixture.Processes.Started.Count > 0);
        Render();

        Assert.Single(fixture.Processes.Started);
        Assert.False(fixture.ViewModel.ShowLinkCard);
        Assert.Equal("buh", fixture.ViewModel.SelectedInfoBase?.Name);
        Assert.Equal("buh", Assert.Single(fixture.ViewModel.ListItems).Base.Name);
        window.Close();
    }

    internal static async Task<MainWindow> OpenAsync(ViewModelFixture fixture)
    {
        // Настоящее окно применяет тему через Application; в тестах — через подделку, поэтому ставим вручную.
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
        var window = new MainWindow(fixture.ViewModel) { Width = 1040, Height = 560 };
        window.Show();
        await WaitAsync(() => fixture.ViewModel.InfoBases.Count > 0);
        Render();
        return window;
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }

        Assert.True(condition(), "Условие не выполнилось за отведённое время.");
    }

    internal static void Render()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    internal static void Snapshot(Window window, string name)
    {
        var directory = Environment.GetEnvironmentVariable("YAOCL_SCREENSHOTS");
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        // Второй набор кадров для страницы: YAOCL_SCREENSHOTS_THEME=dark.
        // Оттенки — как по умолчанию в приложении: «Белый» и «Графит». Первый вызов сбрасывает
        // оттенки, если тема приложения пересоздана между тестами, а _applied помнит прежнюю пару.
        var forcedTheme = Environment.GetEnvironmentVariable("YAOCL_SCREENSHOTS_THEME");
        if (!string.IsNullOrWhiteSpace(forcedTheme))
        {
            ThemeShades.Apply(Avalonia.Application.Current!, LightShade.White, DarkShade.Black);
            ThemeShades.Apply(Avalonia.Application.Current!, LightShade.White, DarkShade.Graphite);
            window.RequestedThemeVariant = forcedTheme.Equals("dark", StringComparison.OrdinalIgnoreCase)
                ? ThemeVariant.Dark
                : ThemeVariant.Light;
        }

        Directory.CreateDirectory(directory);
        Render();
        window.CaptureRenderedFrame()?.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}
