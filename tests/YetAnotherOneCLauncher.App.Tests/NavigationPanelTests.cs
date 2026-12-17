using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using YetAnotherOneCLauncher.App.ViewModels;
using YetAnotherOneCLauncher.Core.Settings;

namespace YetAnotherOneCLauncher.App.Tests;

public class NavigationPanelTests
{
    [AvaloniaFact]
    public async Task Workspace_navigation_toggles_between_expanded_panel_and_icon_rail()
    {
        using var fixture = new ViewModelFixture();
        var window = await MainWindowTests.OpenAsync(fixture);
        var vm = fixture.ViewModel;
        vm.ToolbarPlacementIndex = (int)ToolbarPlacement.Left;
        vm.NavigationCollapsed = false;
        MainWindowTests.Render();

        Assert.True(window.FindControl<Border>("NavigationPanel")!.IsEffectivelyVisible);
        Assert.False(window.FindControl<Border>("SideToolbarHost")!.IsVisible);
        Assert.False(window.FindControl<Border>("TopToolbarHost")!.IsVisible);
        Assert.True(window.FindControl<Button>("WorkspaceAddButton")!.IsEffectivelyVisible);
        Assert.False(window.FindControl<Button>("AddButton")!.IsEffectivelyVisible);
        Assert.False(window.FindControl<Button>("EditButton")!.IsEffectivelyVisible);
        Assert.False(window.FindControl<Button>("DeleteButton")!.IsEffectivelyVisible);
        Assert.NotNull(window.FindControl<Button>("NavAllBasesButton"));
        Assert.NotNull(window.FindControl<Button>("NavSettingsButton"));
        var search = window.FindControl<TextBox>("SearchBox")!;
        var searchHost = window.FindControl<Grid>("SearchHost")!;
        var leftGap = search.TranslatePoint(default, searchHost)!.Value.X;
        var rightGap = searchHost.Bounds.Width - leftGap - search.Bounds.Width;
        Assert.True(Math.Abs(leftGap - rightGap) < 2);
        var searchCenter = search.TranslatePoint(new Avalonia.Point(search.Bounds.Width / 2, 0), window)!.Value.X;
        Assert.True(Math.Abs(searchCenter - window.Bounds.Width / 2) < 2,
            $"search center {searchCenter}, window center {window.Bounds.Width / 2}");

        vm.ToggleNavigationCommand.Execute(null);
        MainWindowTests.Render();

        Assert.True(vm.NavigationCollapsed);
        Assert.True(fixture.Settings.Settings.Ui.NavigationCollapsed);
        Assert.False(window.FindControl<Border>("NavigationPanel")!.IsEffectivelyVisible);
        Assert.True(window.FindControl<Border>("SideToolbarHost")!.IsVisible);
        Assert.False(window.FindControl<Border>("TopToolbarHost")!.IsVisible);
        Assert.True(window.FindControl<Button>("WorkspaceAddButton")!.IsEffectivelyVisible);
        Assert.False(window.FindControl<Button>("AddButton")!.IsEffectivelyVisible);
        Assert.False(window.FindControl<Button>("EditButton")!.IsEffectivelyVisible);
        Assert.False(window.FindControl<Button>("DeleteButton")!.IsEffectivelyVisible);
        MainWindowTests.Snapshot(window, "57-navigation-collapsed");

        vm.ToggleNavigationCommand.Execute(null);
        MainWindowTests.Render();

        Assert.False(vm.NavigationCollapsed);
        Assert.True(window.FindControl<Border>("NavigationPanel")!.IsEffectivelyVisible);
        Assert.True(window.FindControl<Button>("WorkspaceAddButton")!.IsEffectivelyVisible);
        Assert.False(window.FindControl<Button>("AddButton")!.IsEffectivelyVisible);
        MainWindowTests.Snapshot(window, "57-navigation-expanded");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Navigation_items_show_base_counts()
    {
        using var fixture = new ViewModelFixture();
        var window = await MainWindowTests.OpenAsync(fixture);
        var vm = fixture.ViewModel;
        vm.ToolbarPlacementIndex = (int)ToolbarPlacement.Left;
        vm.NavigationCollapsed = false;
        MainWindowTests.Render();

        Assert.Equal(4, vm.AllBasesNavCount);
        Assert.Equal(vm.AllBasesNavCount, vm.AllSourcesNavCount);
        Assert.Equal(vm.AllBasesNavCount, vm.PersonalSourceNavCount + vm.CommonSourceNavCount);
        Assert.NotEmpty(vm.NavigationFolders);
        Assert.All(vm.NavigationFolders, f => Assert.True(f.BaseCount >= 0));

        var counts = window.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.Classes.Contains("navCount") && t.IsEffectivelyVisible)
            .Select(t => t.Text)
            .ToList();
        Assert.Contains("4", counts);
        Assert.Contains(vm.PersonalSourceNavCount.ToString(CultureInfo.InvariantCulture), counts);
        Assert.Contains(vm.CommonSourceNavCount.ToString(CultureInfo.InvariantCulture), counts);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Navigation_sections_collapse_and_remember_state()
    {
        using var fixture = new ViewModelFixture();
        var window = await MainWindowTests.OpenAsync(fixture);
        var vm = fixture.ViewModel;
        vm.ToolbarPlacementIndex = (int)ToolbarPlacement.Left;
        vm.NavigationCollapsed = false;
        MainWindowTests.Render();

        Assert.True(vm.IsNavFoldersExpanded);
        Assert.True(vm.IsNavListExpanded);
        Assert.True(vm.IsNavSourcesExpanded);

        vm.ToggleNavSectionCommand.Execute("folders");
        MainWindowTests.Render();

        Assert.False(vm.IsNavFoldersExpanded);
        Assert.True(vm.IsNavListExpanded);
        Assert.True(fixture.Settings.Settings.Ui.NavigationCollapsedSections.TryGetValue("folders", out var collapsed) && collapsed);
        Assert.False(window.FindControl<ItemsControl>("NavFoldersList")!.IsVisible);

        vm.ToggleNavSectionCommand.Execute("folders");
        MainWindowTests.Render();

        Assert.True(vm.IsNavFoldersExpanded);
        Assert.False(fixture.Settings.Settings.Ui.NavigationCollapsedSections.ContainsKey("folders"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Navigation_tags_are_colored_chips()
    {
        using var fixture = new ViewModelFixture();
        var window = await MainWindowTests.OpenAsync(fixture);
        var vm = fixture.ViewModel;
        var node = vm.TreeItems.OfType<FolderNodeViewModel>().SelectMany(f => f.Children).OfType<BaseNodeViewModel>().First();
        vm.SelectedTreeItem = node;
        vm.AddTagCommand.Execute("прод");
        vm.ToolbarPlacementIndex = (int)ToolbarPlacement.Left;
        vm.NavigationCollapsed = false;
        MainWindowTests.Render();

        var chips = window.FindControl<ItemsControl>("NavTagsList")!.GetVisualDescendants()
            .OfType<Border>().Where(b => b.Classes.Contains("tagChip")).ToList();
        Assert.Single(chips);
        Assert.NotNull(chips[0].Background);
        Assert.DoesNotContain("selected", chips[0].Classes);

        vm.ToggleTagFilterCommand.Execute(vm.TagFilters[0]);
        MainWindowTests.Render();
        chips = window.FindControl<ItemsControl>("NavTagsList")!.GetVisualDescendants()
            .OfType<Border>().Where(b => b.Classes.Contains("tagChip")).ToList();
        Assert.Contains("selected", chips[0].Classes);
        Assert.True(chips[0].BorderThickness.Left > 0);
        MainWindowTests.Snapshot(window, "65-nav-tag-selected");

        vm.ToggleTagFilterCommand.Execute(vm.TagFilters[0]);
        MainWindowTests.Render();
        chips = window.FindControl<ItemsControl>("NavTagsList")!.GetVisualDescendants()
            .OfType<Border>().Where(b => b.Classes.Contains("tagChip")).ToList();
        Assert.DoesNotContain("selected", chips[0].Classes);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Navigation_tags_can_be_reordered_by_drag()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        var window = await MainWindowTests.OpenAsync(fixture);
        var vm = fixture.ViewModel;
        BaseNodeViewModel FindBase(string name) =>
            vm.TreeItems.OfType<FolderNodeViewModel>().SelectMany(f => f.Children)
                .Concat(vm.TreeItems).OfType<BaseNodeViewModel>().First(b => b.Name == name);
        void AddTag(string baseName, string tag)
        {
            vm.SelectedTreeItem = FindBase(baseName);
            vm.AddTagCommand.Execute(tag);
        }

        AddTag("Бухгалтерия предприятия", "метка 1");
        AddTag("Копия бухгалтерии", "метка 2");
        AddTag("Зарплата и управление персоналом", "метка 1");
        AddTag("Зарплата и управление персоналом", "метка 3");
        vm.ToolbarPlacementIndex = (int)ToolbarPlacement.Left;
        vm.NavigationCollapsed = false;
        MainWindowTests.Render();

        var nav = window.FindControl<ItemsControl>("NavTagsList")!;
        Assert.True(DragDrop.GetAllowDrop(nav));
        List<Button> Buttons() => nav.GetVisualDescendants().OfType<Button>()
            .Where(b => b.DataContext is TagFilterViewModel && b.IsEffectivelyVisible)
            .ToList();
        List<string> Names() => [.. vm.TagFilters.Select(t => t.Name)];
        Assert.Equal(["метка 1", "метка 2", "метка 3"], Names());
        var buttons = Buttons();
        Assert.Equal(3, buttons.Count);
        var start = buttons[0].TranslatePoint(new Point(buttons[0].Bounds.Width / 2, buttons[0].Bounds.Height / 2), window)!.Value;
        var end = buttons[2].TranslatePoint(new Point(buttons[2].Bounds.Width / 2, buttons[2].Bounds.Height / 2), window)!.Value
            + new Point(0, 6);

        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(start + new Point(0, 10), RawInputModifiers.LeftMouseButton);
        window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        MainWindowTests.Render();
        window.MouseUp(end, MouseButton.Left);
        MainWindowTests.Render();

        Assert.Equal(["метка 2", "метка 3", "метка 1"], Names());
        MainWindowTests.Snapshot(window, "70-nav-tags-reordered");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Navigation_and_tag_bar_hide_incompatible_tags_after_filter()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        var window = await MainWindowTests.OpenAsync(fixture);
        var vm = fixture.ViewModel;
        BaseNodeViewModel FindBase(string name) =>
            vm.TreeItems.OfType<FolderNodeViewModel>().SelectMany(f => f.Children)
                .Concat(vm.TreeItems).OfType<BaseNodeViewModel>().First(b => b.Name == name);
        void AddTag(string baseName, string tag)
        {
            vm.SelectedTreeItem = FindBase(baseName);
            vm.AddTagCommand.Execute(tag);
        }

        AddTag("Бухгалтерия предприятия", "метка 1");
        AddTag("Копия бухгалтерии", "метка 2");
        AddTag("Зарплата и управление персоналом", "метка 1");
        AddTag("Зарплата и управление персоналом", "метка 3");
        vm.ShowTagBar = true;
        vm.ToolbarPlacementIndex = (int)ToolbarPlacement.Left;
        vm.NavigationCollapsed = false;
        MainWindowTests.Render();

        var nav = window.FindControl<ItemsControl>("NavTagsList")!;
        var bar = window.FindControl<ItemsControl>("TagFilterList")!;
        List<Button> NavButtons() => nav.GetVisualDescendants().OfType<Button>()
            .Where(b => b.DataContext is TagFilterViewModel && b.IsEffectivelyVisible).ToList();
        Assert.Equal(3, bar.ItemCount);
        Assert.Equal(3, NavButtons().Count);

        vm.ToggleTagFilterCommand.Execute(vm.TagFilters.Single(t => t.Name == "метка 1"));
        MainWindowTests.Render();

        Assert.Equal(["метка 1 · 2", "метка 3 · 1"], vm.TagFilters.Select(t => t.Text));
        Assert.Equal(2, bar.ItemCount);
        Assert.Equal(2, NavButtons().Count);
        Assert.Equal(["метка 1", "метка 3"], NavButtons().Select(b => ((TagFilterViewModel)b.DataContext!).Name));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Navigation_tags_header_shows_reset_button_when_filter_active()
    {
        using var fixture = new ViewModelFixture();
        var window = await MainWindowTests.OpenAsync(fixture);
        var vm = fixture.ViewModel;
        var node = vm.TreeItems.OfType<FolderNodeViewModel>().SelectMany(f => f.Children).OfType<BaseNodeViewModel>().First();
        vm.SelectedTreeItem = node;
        vm.AddTagCommand.Execute("прод");
        vm.ToolbarPlacementIndex = (int)ToolbarPlacement.Left;
        vm.NavigationCollapsed = false;
        MainWindowTests.Render();

        var reset = window.FindControl<Button>("NavClearTagFilterButton")!;
        Assert.NotNull(reset);
        Assert.Equal("Сбросить", reset.Content);
        Assert.False(reset.IsEffectivelyVisible);

        vm.ToggleTagFilterCommand.Execute(vm.TagFilters[0]);
        MainWindowTests.Render();
        Assert.True(vm.HasTagFilter);
        Assert.True(reset.IsEffectivelyVisible);
        Assert.Same(vm.ClearTagFilterCommand, reset.Command);
        MainWindowTests.Snapshot(window, "68-nav-tag-reset");

        reset.Command!.Execute(null);
        MainWindowTests.Render();
        Assert.False(vm.HasTagFilter);
        Assert.False(reset.IsEffectivelyVisible);
        Assert.False(vm.TagFilters[0].IsSelected);
        Assert.Contains("Отбор по меткам снят", vm.StatusText, StringComparison.Ordinal);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Properties_panel_has_one_main_launch_with_modes_menu()
    {
        using var fixture = new ViewModelFixture();
        var window = await MainWindowTests.OpenAsync(fixture);

        Assert.Null(fixture.ViewModel.SelectedInfoBase);
        Assert.False(fixture.ViewModel.HasSelection);
        Assert.False(window.FindControl<ScrollViewer>("BasePropertiesScroll")!.IsVisible);
        fixture.ViewModel.IsTreeMode = false;
        fixture.ViewModel.SelectedListItem = fixture.ViewModel.ListItems.First();
        MainWindowTests.Render();

        Assert.True(window.FindControl<Grid>("LaunchSplitGroup")!.IsEffectivelyVisible);
        Assert.True(window.FindControl<Button>("LaunchEnterpriseButton")!.IsEffectivelyVisible);
        Assert.True(window.FindControl<Button>("LaunchModesButton")!.IsEffectivelyVisible);
        Assert.True(window.FindControl<Button>("LaunchEnterpriseButton")!.IsEffectivelyEnabled);
        Assert.True(window.FindControl<Button>("LaunchDesignerButton")!.IsEffectivelyEnabled);
        Assert.True(window.FindControl<Button>("LaunchParametersButton")!.IsEffectivelyEnabled);
        window.Close();
    }
}
