using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using YetAnotherOneCLauncher.App.ViewModels;
using YetAnotherOneCLauncher.Core.Exchange;
using YetAnotherOneCLauncher.Core.Settings;

namespace YetAnotherOneCLauncher.App.Tests;

    public class SettingsPresetTests
{
    [AvaloniaFact]
    public void Appearance_tabs_show_design_before_presets()
    {
        var window = new SettingsWindow(new SettingsViewModel(new SettingsValues()));
        window.Show();
        var tabs = window.FindControl<TabControl>("AppearanceTabs")!;
        Assert.Equal(
            ["DesignSubTab", "PresetsSubTab"],
            tabs.Items.OfType<TabItem>().Select(tab => tab.Name));
        Assert.Same(window.FindControl<TabItem>("DesignSubTab"), tabs.SelectedItem);
        window.Close();
    }

    [Fact]
    public void Applying_compact_preset_updates_draft_and_result()
    {
        var form = new SettingsViewModel(new SettingsValues
        {
            ShowDetails = true,
            ToolbarPlacementIndex = (int)ToolbarPlacement.Top,
        });

        var card = form.PresetCards.Single(c => c.Preset.Id == UiPresetCatalog.WorkspaceId);
        form.ApplyPresetCommand.Execute(card.Preset);

        Assert.True(form.IsAppearanceDirty);
        Assert.Equal((int)ThemeMode.Dark, form.ThemeIndex);
        Assert.Equal((int)ToolbarPlacement.Left, form.ToolbarPlacementIndex);
        Assert.Equal(UiPresetCatalog.WorkspaceId, form.Result.PresetId);
        Assert.True(form.Result.Appearance!.ShowDetails);
        Assert.False(form.Result.Appearance!.ShowRowLaunchButtons);
        Assert.True(form.Result.Appearance!.ShowSideLaunchButtons);
        Assert.True(form.Result.Appearance!.TwoLineRows);
        Assert.Equal(0, form.IconStyleIndex);
        Assert.Equal(IconStyle.Flat, form.Result.Appearance.IconStyle);
    }

    [Fact]
    public void Icon_style_plate_from_preset_selects_second_item()
    {
        var form = new SettingsViewModel(new SettingsValues());
        var preset = new UiPreset
        {
            Id = "custom:plate",
            Name = "Плашки",
            Data = new UiPresetData { IconStyle = IconStyle.Plate },
        };

        form.ApplyPresetCommand.Execute(preset);

        Assert.Equal(1, form.IconStyleIndex);
        Assert.Equal(IconStyle.Plate, form.Result.Appearance!.IconStyle);
    }

    [Fact]
    public void Manual_change_after_preset_makes_view_custom()
    {
        var form = new SettingsViewModel(new SettingsValues());
        form.ApplyPresetCommand.Execute(form.PresetCards.Single(c => c.Preset.Id == UiPresetCatalog.WorkspaceId).Preset);

        form.TwoLineRows = false;

        Assert.Equal(UiPresetCatalog.CustomPresetId, form.Result.PresetId);
    }

    [Fact]
    public async Task Save_current_draft_as_preset()
    {
        var dialogs = new FakeDialogs { PromptAnswer = "Мой вид" };
        var form = new SettingsViewModel(new SettingsValues(), dialogs: dialogs);

        await form.SavePresetAsCommand.ExecuteAsync(null);

        var preset = Assert.Single(form.Result.CustomPresets);
        Assert.Equal("Мой вид", preset.Name);
        Assert.Contains(form.PresetCards, c => c.Name == "Мой вид" && c.IsActive);
    }

    [Fact]
    public async Task Import_preset_file_into_settings_draft()
    {
        var dialogs = new FakeDialogs();
        var files = new FakeFiles();
        var source = new UiPreset
        {
            Id = "custom:from-file",
            Name = "Из файла",
            CreatedAt = DateTimeOffset.Now,
            Data = new UiPresetData { Theme = ThemeMode.Light, ToolbarPlacement = ToolbarPlacement.Top },
        };
        var path = Path.Combine(Path.GetTempPath(), "yaocl-preset-" + Guid.NewGuid().ToString("N") + ".json");
        await File.WriteAllBytesAsync(path, UiPresetExchange.Serialize(source), TestContext.Current.CancellationToken);
        files.OpenAnswer = path;
        var form = new SettingsViewModel(new SettingsValues(), files: files, dialogs: dialogs);

        try
        {
            await form.ImportPresetCommand.ExecuteAsync(null);
        }
        finally
        {
            File.Delete(path);
        }

        var preset = Assert.Single(form.Result.CustomPresets);
        Assert.Equal("Из файла", preset.Name);
        Assert.Equal((int)ThemeMode.Light, form.ThemeIndex);
        Assert.Equal(preset.Id, form.Result.PresetId);
    }

    [Fact]
    public async Task Export_preset_from_settings_writes_file()
    {
        var dialogs = new FakeDialogs();
        var files = new FakeFiles();
        var path = Path.Combine(Path.GetTempPath(), "yaocl-preset-" + Guid.NewGuid().ToString("N") + ".json");
        files.SaveAnswer = path;
        var form = new SettingsViewModel(new SettingsValues(), files: files, dialogs: dialogs);
        var compact = form.PresetCards.Single(c => c.Preset.Id == UiPresetCatalog.WorkspaceId).Preset;

        try
        {
            await form.ExportPresetCommand.ExecuteAsync(compact);

            var parsed = UiPresetExchange.Deserialize(
                await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken), DateTimeOffset.Now);
            Assert.True(parsed.Ok);
            Assert.Equal("Рабочее место", parsed.Preset!.Name);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [AvaloniaFact]
    public async Task All_settings_tabs_render_in_the_new_style()
    {
        using var fixture = new ViewModelFixture();
        var form = new SettingsViewModel(
            new SettingsValues(),
            backups: fixture.ViewModel.Backups,
            configuratorProfiles: fixture.ViewModel.ConfiguratorProfiles);
        var window = new SettingsWindow(form);
        window.Show();
        var tabs = window.FindControl<TabControl>("Tabs")!;
        foreach (var name in new[] { "GeneralTab", "AppearanceTab", "HotKeysTab", "TemplatesTab", "AdminToolsTab", "ConfiguratorProfilesTab", "DataTab" })
        {
            tabs.SelectedItem = window.FindControl<TabItem>(name);
            MainWindowTests.Render();
            MainWindowTests.Snapshot(window, "settings-" + name);
        }

        tabs.SelectedItem = window.FindControl<TabItem>("AppearanceTab");
        window.FindControl<TabControl>("AppearanceTabs")!.SelectedItem = window.FindControl<TabItem>("DesignSubTab");
        MainWindowTests.Render();
        MainWindowTests.Snapshot(window, "settings-design");
        window.Close();
        await Task.CompletedTask;
    }

    [AvaloniaFact]
    public async Task Settings_window_shows_preset_cards_and_backup_tab()
    {
        using var fixture = new ViewModelFixture();
        await fixture.ViewModel.Backups.CreateBackupCommand.ExecuteAsync(null);
        var form = new SettingsViewModel(new SettingsValues
        {
            ShowDetails = true,
            ToolbarPlacementIndex = (int)ToolbarPlacement.Top,
        }, backups: fixture.ViewModel.Backups);
        var window = new SettingsWindow(form);
        window.Show();
        window.FindControl<TabControl>("Tabs")!.SelectedItem = window.FindControl<TabItem>("AppearanceTab");
        window.FindControl<TabControl>("AppearanceTabs")!.SelectedItem = window.FindControl<TabItem>("PresetsSubTab");
        MainWindowTests.Render();

        var list = window.FindControl<ItemsControl>("PresetsList")!;
        MainWindowTests.Snapshot(window, "settings-presets");
        Assert.Equal(2, form.PresetCards.Count);
        var apply = list.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(b => (b.Content as string) == "Применить"
                && b.DataContext is PresetCardViewModel { Name: "Рабочее место" });
        Assert.NotNull(apply);
        Assert.NotNull(apply!.Command);
        apply.Command!.Execute(apply.CommandParameter);
        Assert.Equal((int)ThemeMode.Dark, form.ThemeIndex);

        Assert.NotNull(window.FindControl<TabItem>("DataTab"));
        var tabControl = window.FindControl<TabControl>("Tabs")!;
        tabControl.SelectedItem = window.FindControl<TabItem>("DataTab");
        MainWindowTests.Render();
        MainWindowTests.Snapshot(window, "settings-data");
        var expander = window.FindControl<Expander>("BackupsExpander")!;
        Assert.False(expander.IsExpanded);
        var beforeRestore = window.FindControl<ToggleSwitch>("BeforeRestoreSwitch")!;
        Assert.True(beforeRestore.IsEnabled);
        Assert.True(beforeRestore.IsChecked == true);
        expander.IsExpanded = true;
        MainWindowTests.Render();
        Assert.NotNull(window.FindControl<ItemsControl>("BackupsList"));
        var restore = window.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(b => (b.Content as string) == "Восстановить");
        Assert.NotNull(restore);
        Assert.NotNull(restore!.Command);
        Assert.True(restore.IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Applying_compact_preset_through_settings_does_not_break_window()
    {
        using var fixture = new ViewModelFixture();
        var window = await MainWindowTests.OpenAsync(fixture);
        var form = new SettingsViewModel(fixture.ViewModel.CurrentSettings);
        form.ApplyPresetCommand.Execute(form.PresetCards.Single(c => c.Preset.Id == UiPresetCatalog.WorkspaceId).Preset);

        fixture.ViewModel.ApplySettings(form.Result);

        Assert.Equal(UiPresetCatalog.WorkspaceId, fixture.Settings.Settings.Ui.PresetId);
        Assert.Equal(ToolbarPlacement.Left, fixture.Settings.Settings.Ui.ToolbarPlacement);
        Assert.True(fixture.Settings.Settings.Ui.TwoLineRows);
        Assert.True(fixture.Settings.Settings.Ui.ShowDetails);
        Assert.False(fixture.Settings.Settings.Ui.ShowRowLaunchButtons);
        Assert.True(fixture.Settings.Settings.Ui.ShowSideLaunchButtons);
        window.Close();
    }
}
