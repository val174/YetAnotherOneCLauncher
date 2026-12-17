using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using YetAnotherOneCLauncher.App.Controls;
using YetAnotherOneCLauncher.App.ViewModels;
using YetAnotherOneCLauncher.Core.Launching;
using YetAnotherOneCLauncher.Core.Parsing;
using YetAnotherOneCLauncher.Core.Settings;

namespace YetAnotherOneCLauncher.App.Tests;

/// <summary>Мультивыбор флажками и массовые действия над отмеченными базами.</summary>
public class MultiSelectTests
{
    private const string BuhId = "00000000-0000-0000-0000-000000000001";

    [Fact]
    public async Task Checking_and_clearing_bases_updates_selection_summary()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        var vm = fixture.ViewModel;
        var buh = fixture.Base("Бухгалтерия предприятия");
        var zup = fixture.Base("Зарплата и управление персоналом");

        Assert.False(vm.HasCheckedBases);
        Assert.Equal("Выбрано: 0", vm.SelectionSummary);

        buh.IsMultiSelected = true;
        zup.IsMultiSelected = true;
        Assert.True(vm.HasCheckedBases);
        Assert.Equal(2, vm.CheckedBaseCount);
        Assert.Equal("Выбрано: 2", vm.SelectionSummary);

        vm.ClearMultiSelectionCommand.Execute(null);
        Assert.False(vm.HasCheckedBases);
        Assert.Equal(0, vm.CheckedBaseCount);
        Assert.False(buh.IsMultiSelected);
        Assert.False(zup.IsMultiSelected);

        vm.SelectAllBasesCommand.Execute(null);
        Assert.Equal(4, vm.CheckedBaseCount);
        Assert.Equal("Выбрано: 4", vm.SelectionSummary);
        vm.ClearMultiSelectionCommand.Execute(null);
        Assert.False(vm.HasCheckedBases);
    }

    [Fact]
    public async Task Selected_favorite_toggles_all_checked_bases()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        var vm = fixture.ViewModel;
        var buh = fixture.Base("Бухгалтерия предприятия");
        var zup = fixture.Base("Зарплата и управление персоналом");
        buh.IsMultiSelected = true;
        zup.IsMultiSelected = true;

        vm.ToggleSelectedFavoriteCommand.Execute(null);
        Assert.True(buh.IsFavorite);
        Assert.True(zup.IsFavorite);
        Assert.Equal("Из избранного", vm.SelectionFavoriteText);
        Assert.True(buh.IsMultiSelected);
        Assert.True(zup.IsMultiSelected);

        vm.ToggleSelectedFavoriteCommand.Execute(null);
        Assert.False(buh.IsFavorite);
        Assert.False(zup.IsFavorite);
        Assert.Equal("В избранное", vm.SelectionFavoriteText);
    }

    [Fact]
    public async Task Selected_launch_uses_each_base_default_mode()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        var vm = fixture.ViewModel;
        var buh = fixture.Base("Бухгалтерия предприятия");
        var zup = fixture.Base("Зарплата и управление персоналом");
        fixture.Settings.UserData.SetDefaultLaunchMode(buh.InfoBase, LaunchMode.Designer);
        buh.IsMultiSelected = true;
        zup.IsMultiSelected = true;

        await vm.LaunchSelectedDefaultCommand.ExecuteAsync(null);

        Assert.Equal(2, fixture.Processes.Started.Count);
        Assert.Contains(fixture.Processes.Started, p => p.Arguments[0] == "DESIGNER");
        Assert.Contains(fixture.Processes.Started, p => p.Arguments[0] == "ENTERPRISE");
        Assert.Contains("Запущено выбранных баз: 2", vm.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tags_apply_to_checked_bases_and_clear_for_all()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        var vm = fixture.ViewModel;
        var buh = fixture.Base("Бухгалтерия предприятия");
        var zup = fixture.Base("Зарплата и управление персоналом");
        buh.IsMultiSelected = true;
        zup.IsMultiSelected = true;

        vm.AddTagCommand.Execute("прод");
        Assert.Equal(["прод"], buh.AssignedTags);
        Assert.Equal(["прод"], zup.AssignedTags);
        Assert.True(vm.CanClearSelectedTags);

        vm.ClearSelectedTagsCommand.Execute(null);
        Assert.Empty(buh.AssignedTags);
        Assert.Empty(zup.AssignedTags);
        Assert.False(vm.CanClearSelectedTags);
    }

    [Fact]
    public async Task Selected_common_bases_can_be_copied_to_personal()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadWithCommonListAsync("""
            [Общая база]
            Connect=Srvr="shared";Ref="common";
            ID=cccc0000-0000-0000-0000-000000000001
            Folder=/
            """);
        var vm = fixture.ViewModel;
        var common = fixture.Base("Общая база");
        Assert.True(common.InfoBase.IsReadOnly);
        common.IsMultiSelected = true;

        await vm.CopySelectedToPersonalCommand.ExecuteAsync(null);

        Assert.Contains(fixture.SavedList().Sections, s => s.Name == "Общая база (копия)");
        Assert.Single(fixture.ViewModel.InfoBases, b => b.Name == "Общая база (копия)" && !b.InfoBase.IsReadOnly);
        Assert.True(vm.CanCopySelectedToPersonal);
    }

    [Fact]
    public async Task Selected_bases_are_deleted_from_personal_list_only()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadWithCommonListAsync("""
            [Общая база]
            Connect=Srvr="shared";Ref="common";
            ID=cccc0000-0000-0000-0000-000000000001
            Folder=/
            """);
        var vm = fixture.ViewModel;
        var copy = fixture.Base("Копия бухгалтерии");
        var common = fixture.Base("Общая база");
        copy.IsMultiSelected = true;
        common.IsMultiSelected = true;
        fixture.Dialogs.ConfirmAnswer = true;

        await vm.DeleteSelectedCommand.ExecuteAsync(null);

        var saved = fixture.SavedList();
        Assert.DoesNotContain(saved.Sections, s => s.Name == "Копия бухгалтерии");
        Assert.Contains(fixture.ViewModel.InfoBases, b => b.Name == "Общая база" && b.InfoBase.IsReadOnly);
        Assert.DoesNotContain(fixture.ViewModel.InfoBases, b => b.Name == "Копия бухгалтерии");
        Assert.Contains("Удалено из списка: 1", vm.StatusText, StringComparison.Ordinal);
        Assert.Contains("Общих пропущено: 1", vm.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Selected_cache_can_be_cleared()
    {
        using var fixture = new ViewModelFixture();
        fixture.AddCache(BuhId, 2048);
        await fixture.LoadAsync();
        await fixture.ViewModel.CacheScanTask;
        var vm = fixture.ViewModel;
        var buh = fixture.Base("Бухгалтерия предприятия");
        buh.IsMultiSelected = true;
        Assert.True(vm.CanClearSelectedCache);
        fixture.Dialogs.ConfirmAnswer = true;

        await vm.ClearSelectedCacheCommand.ExecuteAsync(null);

        Assert.False(Directory.Exists(Path.Combine(fixture.LocalCacheRoot, BuhId)));
        Assert.StartsWith("Освобождено", vm.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Server_changes_only_for_selected_client_server_bases()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        var vm = fixture.ViewModel;
        var buh = fixture.Base("Бухгалтерия предприятия");
        var zup = fixture.Base("Зарплата и управление персоналом");
        buh.IsMultiSelected = true;
        zup.IsMultiSelected = true;
        Assert.True(vm.CanChangeSelectedServer);
        fixture.Dialogs.PromptAnswer = "srv-new:1541";
        fixture.Dialogs.ConfirmAnswer = true;

        await vm.ChangeSelectedServerCommand.ExecuteAsync(null);

        var updatedBuh = fixture.Base("Бухгалтерия предприятия");
        var updatedZup = fixture.Base("Зарплата и управление персоналом");
        Assert.Equal("srv-new:1541", updatedBuh.InfoBase.Connection.Server);
        Assert.Equal("buh_prod", updatedBuh.InfoBase.Connection.InfobaseName);
        Assert.Equal("srv-new:1541", updatedZup.InfoBase.Connection.Server);
        Assert.Equal("zup", updatedZup.InfoBase.Connection.InfobaseName);
        Assert.Equal(ConnectionKind.File, fixture.Base("Копия бухгалтерии").InfoBase.ConnectionKind);
        Assert.True(updatedBuh.IsMultiSelected);
        Assert.True(updatedZup.IsMultiSelected);
    }

    [Fact]
    public async Task Server_can_change_for_one_selected_base()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        var vm = fixture.ViewModel;
        var node = AllBases(vm.TreeItems).Single(n => n.Name == "Бухгалтерия предприятия");
        vm.SelectedTreeItem = node;
        Assert.True(vm.CanChangeSelectedBaseServer);
        fixture.Dialogs.PromptAnswer = "one-server";
        fixture.Dialogs.ConfirmAnswer = true;

        await vm.ChangeServerForBaseCommand.ExecuteAsync(node.Base);

        Assert.Equal("one-server", fixture.Base("Бухгалтерия предприятия").InfoBase.Connection.Server);
        Assert.Equal("buh_prod", fixture.Base("Бухгалтерия предприятия").InfoBase.Connection.InfobaseName);
    }

    [AvaloniaFact]
    public async Task Selection_bar_and_row_checkboxes_are_shown()
    {
        using var fixture = new ViewModelFixture();
        var window = await MainWindowTests.OpenAsync(fixture);
        var vm = fixture.ViewModel;
        vm.ToolbarPlacementIndex = (int)ToolbarPlacement.Left;
        vm.NavigationCollapsed = false;
        vm.ShowDetails = false;
        MainWindowTests.Render();
        var bar = window.FindControl<Border>("SelectionBar")!;
        Assert.False(bar.IsEffectivelyVisible);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<CheckBox>(),
            c => c.Classes.Contains("rowCheck") && c.IsEffectivelyVisible);
        MainWindowTests.Snapshot(window, "65-selection-mode-default");

        var modeButton = window.FindControl<Button>("SelectionModeButton")!;
        Assert.NotNull(modeButton);
        var modePoint = modeButton.TranslatePoint(new Point(modeButton.Bounds.Width / 2, modeButton.Bounds.Height / 2), window)!.Value;
        window.MouseDown(modePoint, MouseButton.Left);
        window.MouseUp(modePoint, MouseButton.Left);
        MainWindowTests.Render();
        Assert.True(vm.IsSelectionMode);
        Assert.Contains("checked", modeButton.Classes);
        Assert.True(bar.IsEffectivelyVisible);

        var bases = AllBases(vm.TreeItems).ToList();
        bases.Single(n => n.Name == "Бухгалтерия предприятия").Base.IsMultiSelected = true;
        bases.Single(n => n.Name == "Зарплата и управление персоналом").Base.IsMultiSelected = true;
        MainWindowTests.Render();

        Assert.True(bar.IsEffectivelyVisible);
        Assert.NotNull(window.FindControl<Button>("SelectionLaunchButton"));
        Assert.NotNull(window.FindControl<Button>("SelectionFavoriteButton"));
        Assert.NotNull(window.FindControl<Button>("SelectionTagsButton"));
        Assert.NotNull(window.FindControl<Button>("SelectionMoreButton"));
        var selectAll = window.FindControl<Button>("SelectionSelectAllButton")!;
        var clear = window.FindControl<Button>("SelectionClearButton")!;
        Assert.Equal("Выбрать все", ToolTip.GetTip(selectAll));
        Assert.Equal("Снять выделение", ToolTip.GetTip(clear));
        Assert.True(bar.Bounds.Height < 42);
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
            t => t.Text == "Выбрано: 2" && t.IsEffectivelyVisible);
        Assert.True(window.GetVisualDescendants().OfType<CheckBox>().Count(c => c.Classes.Contains("rowCheck") && c.IsEffectivelyVisible) >= 2);
        MainWindowTests.Snapshot(window, "62-multi-select");

        var checkbox = window.GetVisualDescendants().OfType<CheckBox>()
            .First(c => c.Classes.Contains("rowCheck") && c.IsEffectivelyVisible
                && c.DataContext is BaseNodeViewModel node && node.Name == "Копия бухгалтерии");
        var point = checkbox.TranslatePoint(new Point(checkbox.Bounds.Width / 2, checkbox.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        MainWindowTests.Render();
        Assert.Equal(3, vm.CheckedBaseCount);
        Assert.True(vm.HasCheckedBases);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Row_checkbox_comes_before_left_row_launch_button()
    {
        using var fixture = new ViewModelFixture();
        var window = await MainWindowTests.OpenAsync(fixture);
        var vm = fixture.ViewModel;
        vm.RowLaunchPlacementIndex = 1; // кнопка запуска слева от имени
        vm.ShowRowLaunchButtons = true;
        vm.ToggleSelectionModeCommand.Execute(null);
        MainWindowTests.Render();

        var row = window.GetVisualDescendants().OfType<Grid>()
            .First(g => g.Classes.Contains("baseRow") && g.DataContext is BaseNodeViewModel node
                && node.Name == "Копия бухгалтерии" && g.IsEffectivelyVisible);
        var checkbox = row.GetVisualDescendants().OfType<CheckBox>().First(c => c.Classes.Contains("rowCheck"));
        var launch = row.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("rowLaunchMenu"));
        Assert.True(checkbox.TranslatePoint(default, row)!.Value.X < launch.TranslatePoint(default, row)!.Value.X);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Multi_select_ui_is_centered_in_two_line_rows()
    {
        using var fixture = new ViewModelFixture();
        var window = await MainWindowTests.OpenAsync(fixture);
        var vm = fixture.ViewModel;
        vm.ToolbarPlacementIndex = (int)ToolbarPlacement.Left;
        vm.NavigationCollapsed = false;
        vm.ShowDetails = false;
        vm.TwoLineRows = true;
        vm.RowLaunchPlacementIndex = 1;
        vm.ShowRowLaunchButtons = true;
        vm.ToggleSelectionModeCommand.Execute(null);
        AllBases(vm.TreeItems).Single(n => n.Name == "Бухгалтерия предприятия").Base.IsMultiSelected = true;
        AllBases(vm.TreeItems).Single(n => n.Name == "Зарплата и управление персоналом").Base.IsMultiSelected = true;
        MainWindowTests.Render();

        MainWindowTests.Snapshot(window, "64-multi-select-two-line");
        var row = window.GetVisualDescendants().OfType<Grid>()
            .First(g => g.Classes.Contains("baseRow") && g.DataContext is BaseNodeViewModel node
                && node.Name == "Бухгалтерия предприятия" && g.IsEffectivelyVisible);
        var box = row.GetVisualDescendants().OfType<CheckBox>().First(c => c.Classes.Contains("rowCheck"));
        var name = row.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "Бухгалтерия предприятия");
        var boxCenter = box.TranslatePoint(new Point(0, box.Bounds.Height / 2), row)!.Value.Y;
        var nameCenter = name.TranslatePoint(new Point(0, name.Bounds.Height / 2), row)!.Value.Y;
        Assert.True(Math.Abs(boxCenter - nameCenter) < 2, $"row={row.Bounds} box={box.Bounds} ({boxCenter}) name={name.Bounds} ({nameCenter})");

        vm.SetListViewCommand.Execute(null);
        MainWindowTests.Render();
        var listRow = window.GetVisualDescendants().OfType<Grid>()
            .First(g => g.Classes.Contains("baseRow") && g.DataContext is BaseListItemViewModel item
                && item.Base.Name == "Бухгалтерия предприятия" && g.IsEffectivelyVisible);
        var listBox = listRow.GetVisualDescendants().OfType<CheckBox>().First(c => c.Classes.Contains("rowCheck"));
        var listName = listRow.GetVisualDescendants().OfType<HighlightTextBlock>().First();
        var listBoxCenter = listBox.TranslatePoint(new Point(0, listBox.Bounds.Height / 2), listRow)!.Value.Y;
        var listNameCenter = listName.TranslatePoint(new Point(0, listName.Bounds.Height / 2), listRow)!.Value.Y;
        Assert.True(Math.Abs(listBoxCenter - listNameCenter) < 2,
            $"row={listRow.Bounds} box={listBox.Bounds} ({listBoxCenter}) name={listName.Bounds} ({listNameCenter})");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Selection_icons_render_in_plate_icon_style()
    {
        using var fixture = new ViewModelFixture();
        var window = await MainWindowTests.OpenAsync(fixture);
        var vm = fixture.ViewModel;
        vm.ToolbarPlacementIndex = (int)ToolbarPlacement.Left;
        vm.NavigationCollapsed = false;
        vm.ShowDetails = false;
        vm.IconStyleIndex = 1;
        vm.ToggleSelectionModeCommand.Execute(null);
        AllBases(vm.TreeItems).Single(n => n.Name == "Бухгалтерия предприятия").Base.IsMultiSelected = true;
        MainWindowTests.Render();

        Assert.True(window.FindControl<Border>("SelectionBar")!.IsEffectivelyVisible);
        Assert.NotNull(window.FindControl<Button>("SelectionSelectAllButton"));
        Assert.NotNull(window.FindControl<Button>("SelectionClearButton"));
        MainWindowTests.Snapshot(window, "63-multi-select-plate");
        window.Close();
    }

    [Fact]
    public async Task Selection_mode_toggle_clears_checks_and_keeps_selected_base()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        var vm = fixture.ViewModel;
        var node = AllBases(vm.TreeItems).Single(n => n.Name == "Бухгалтерия предприятия");
        vm.SelectedTreeItem = node;
        var buh = node.Base;

        Assert.False(vm.IsSelectionMode);
        vm.ToggleSelectionModeCommand.Execute(null);
        Assert.True(vm.IsSelectionMode);
        buh.IsMultiSelected = true;
        Assert.True(vm.HasCheckedBases);

        vm.ToggleSelectionModeCommand.Execute(null);

        Assert.False(vm.IsSelectionMode);
        Assert.False(buh.IsMultiSelected);
        Assert.False(vm.HasCheckedBases);
        Assert.Same(buh, vm.SelectedInfoBase);
    }

    [Fact]
    public async Task Mass_debugger_type_change_applies_to_checked_bases()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        var vm = fixture.ViewModel;
        fixture.Base("Бухгалтерия предприятия").IsMultiSelected = true;
        fixture.Base("Зарплата и управление персоналом").IsMultiSelected = true;
        fixture.Dialogs.ChoiceAnswer = 1;
        fixture.Dialogs.ConfirmAnswer = true;
        fixture.Dialogs.OptionAnswer = false;

        await vm.ChangeSelectedDebuggerTypeCommand.ExecuteAsync(null);

        Assert.Equal(2, fixture.DebugProfiles.Calls.Count);
        Assert.All(fixture.DebugProfiles.Calls, call =>
        {
            Assert.Equal("tcp", call.Target);
            Assert.False(call.DryRun);
        });
        Assert.Contains("Изменено: 2", vm.StatusText, StringComparison.Ordinal);
        Assert.Contains(fixture.Dialogs.Messages, m => m.Contains("Резервные копии", StringComparison.Ordinal));
        var choice = Assert.Single(fixture.Dialogs.Choices);
        Assert.Equal(["http", "tcp"], choice.Options);
    }

    [Fact]
    public async Task Mass_debugger_type_dry_run_reports_preview()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        var vm = fixture.ViewModel;
        fixture.Base("Бухгалтерия предприятия").IsMultiSelected = true;
        fixture.Dialogs.ChoiceAnswer = 0;
        fixture.Dialogs.ConfirmAnswer = true;
        fixture.Dialogs.OptionAnswer = true;

        await vm.ChangeSelectedDebuggerTypeCommand.ExecuteAsync(null);

        var call = Assert.Single(fixture.DebugProfiles.Calls);
        Assert.True(call.DryRun);
        Assert.Equal("http", call.Target);
        Assert.Contains("Предпросмотр", vm.StatusText, StringComparison.Ordinal);
        Assert.Contains(fixture.Dialogs.Messages, m => m.Contains("Будет изменено", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Single_base_debugger_type_action_uses_selected_base()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        var vm = fixture.ViewModel;
        var node = AllBases(vm.TreeItems).Single(n => n.Name == "Копия бухгалтерии");
        fixture.Dialogs.ChoiceAnswer = 1;
        fixture.Dialogs.ConfirmAnswer = true;
        fixture.Dialogs.OptionAnswer = false;

        await vm.ChangeDebuggerTypeForBaseCommand.ExecuteAsync(node.Base);

        var call = Assert.Single(fixture.DebugProfiles.Calls);
        Assert.Equal("Копия бухгалтерии", call.Base.Name);
        Assert.Equal("tcp", call.Target);
        Assert.Contains("Изменено: 1", vm.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mass_debugger_type_change_reports_per_base_errors()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        var vm = fixture.ViewModel;
        fixture.Base("Бухгалтерия предприятия").IsMultiSelected = true;
        fixture.Base("Зарплата и управление персоналом").IsMultiSelected = true;
        fixture.DebugProfiles.Handler = (infoBase, target, dryRun) =>
            infoBase.Name == "Бухгалтерия предприятия"
                ? new(false, "C:\\profile\\1Cv8.pfl", "Файл профиля не найден.", "debuggerType", "http", null, false, dryRun, null, null)
                : new(true, "C:\\profile\\1Cv8.pfl", null, "debuggerType", "http", target, !dryRun, dryRun, null, null);
        fixture.Dialogs.ChoiceAnswer = 1;
        fixture.Dialogs.ConfirmAnswer = true;
        fixture.Dialogs.OptionAnswer = false;

        await vm.ChangeSelectedDebuggerTypeCommand.ExecuteAsync(null);

        Assert.Contains("Изменено: 1", vm.StatusText, StringComparison.Ordinal);
        Assert.Contains("ошибок: 1", vm.StatusText, StringComparison.Ordinal);
        Assert.Contains(fixture.Dialogs.Messages, m =>
            m.Contains("Бухгалтерия предприятия", StringComparison.Ordinal)
            && m.Contains("Файл профиля не найден", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Debugger_type_action_is_hidden_when_not_supported()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        var vm = fixture.ViewModel;
        fixture.Base("Бухгалтерия предприятия").IsMultiSelected = true;
        fixture.DebugProfiles.IsSupported = false;

        await vm.ChangeSelectedDebuggerTypeCommand.ExecuteAsync(null);

        Assert.False(vm.IsDebuggerProfileEditingSupported);
        Assert.Empty(fixture.DebugProfiles.Calls);
        Assert.Empty(fixture.Dialogs.Choices);
    }

    [Fact]
    public async Task Ctrl_and_shift_helpers_enter_mode_and_select_range()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        var vm = fixture.ViewModel;
        var ordered = vm.ListItems.OfType<BaseListItemViewModel>().Select(i => i.Base).ToList();
        Assert.True(ordered.Count >= 4);

        vm.ToggleMultiSelection(ordered[0]);
        Assert.True(vm.IsSelectionMode);
        Assert.True(ordered[0].IsMultiSelected);

        vm.SelectMultiSelectionRange(ordered[2]);

        Assert.All(ordered.Take(3), b => Assert.True(b.IsMultiSelected));
        Assert.False(ordered[3].IsMultiSelected);
    }

    [AvaloniaFact]
    public async Task Ctrl_click_enters_selection_mode_and_escape_exits()
    {
        using var fixture = new ViewModelFixture();
        var window = await MainWindowTests.OpenAsync(fixture);
        var vm = fixture.ViewModel;
        vm.IsTreeMode = false;
        vm.ShowDetails = false;
        MainWindowTests.Render();

        var rows = window.GetVisualDescendants().OfType<Grid>()
            .Where(g => g.Classes.Contains("baseRow") && g.DataContext is BaseListItemViewModel && g.IsEffectivelyVisible)
            .ToList();
        Assert.True(rows.Count >= 3);
        var first = (BaseListItemViewModel)rows[0].DataContext!;
        var name = rows[0].GetVisualDescendants().OfType<HighlightTextBlock>().First();
        var point = name.TranslatePoint(new Point(name.Bounds.Width / 2, name.Bounds.Height / 2), window)!.Value;

        window.MouseDown(point, MouseButton.Left, RawInputModifiers.Control);
        window.MouseUp(point, MouseButton.Left);
        MainWindowTests.Render();

        Assert.True(vm.IsSelectionMode);
        Assert.True(first.Base.IsMultiSelected);

        var third = (BaseListItemViewModel)rows[2].DataContext!;
        var thirdName = rows[2].GetVisualDescendants().OfType<HighlightTextBlock>().First();
        var thirdPoint = thirdName.TranslatePoint(new Point(thirdName.Bounds.Width / 2, thirdName.Bounds.Height / 2), window)!.Value;
        window.MouseDown(thirdPoint, MouseButton.Left, RawInputModifiers.Shift);
        window.MouseUp(thirdPoint, MouseButton.Left);
        MainWindowTests.Render();
        Assert.True(first.Base.IsMultiSelected);
        Assert.True(((BaseListItemViewModel)rows[1].DataContext!).Base.IsMultiSelected);
        Assert.True(third.Base.IsMultiSelected);

        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        MainWindowTests.Render();

        Assert.False(vm.IsSelectionMode);
        Assert.False(first.Base.IsMultiSelected);
        Assert.False(third.Base.IsMultiSelected);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Two_line_rows_align_names_and_details_with_favorite()
    {
        using var fixture = new ViewModelFixture();
        var window = await MainWindowTests.OpenAsync(fixture);
        var vm = fixture.ViewModel;
        vm.ToggleFavoriteCommand.Execute(fixture.Base("Бухгалтерия предприятия"));
        vm.IsTreeMode = false;
        vm.TwoLineRows = true;
        vm.ShowDetails = false;
        MainWindowTests.Render();

        var rows = window.GetVisualDescendants().OfType<Grid>()
            .Where(g => g.Classes.Contains("baseRow") && g.DataContext is BaseListItemViewModel && g.IsEffectivelyVisible)
            .ToList();
        var favorite = rows.First(r => ((BaseListItemViewModel)r.DataContext!).Base.IsFavorite);
        var ordinary = rows.First(r => !((BaseListItemViewModel)r.DataContext!).Base.IsFavorite);
        double X(Control c, Grid row) => c.TranslatePoint(default, row)!.Value.X;
        var favoriteName = favorite.GetVisualDescendants().OfType<HighlightTextBlock>().First();
        var ordinaryName = ordinary.GetVisualDescendants().OfType<HighlightTextBlock>().First();
        Assert.True(Math.Abs(X(favoriteName, favorite) - X(ordinaryName, ordinary)) < 1,
            $"{X(favoriteName, favorite)} != {X(ordinaryName, ordinary)}");

        foreach (var row in new[] { favorite, ordinary })
        {
            var name = row.GetVisualDescendants().OfType<HighlightTextBlock>().First();
            var details = row.GetVisualDescendants().OfType<StackPanel>().First(p => p.Classes.Contains("rowDetails"));
            var detail = details.GetVisualDescendants().OfType<TextBlock>().First(t => t.IsEffectivelyVisible);
            Assert.True(Math.Abs(X(name, row) - X(detail, row)) < 1.5,
                $"name={X(name, row)} detail={X(detail, row)}");
        }

        MainWindowTests.Snapshot(window, "67-two-line-align");
        window.Close();
    }

    private static IEnumerable<BaseNodeViewModel> AllBases(IEnumerable<TreeNodeViewModel> nodes)
    {
        foreach (var node in nodes)
        {
            if (node is BaseNodeViewModel infoBase)
            {
                yield return infoBase;
            }
            else if (node is FolderNodeViewModel folder)
            {
                foreach (var child in AllBases(folder.Children))
                {
                    yield return child;
                }
            }
        }
    }
}
