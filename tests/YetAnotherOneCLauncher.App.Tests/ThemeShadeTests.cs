using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.VisualTree;
using YetAnotherOneCLauncher.App.Services;
using YetAnotherOneCLauncher.App.ViewModels;
using YetAnotherOneCLauncher.Core.Settings;

namespace YetAnotherOneCLauncher.App.Tests;

/// <summary>Оттенки светлой и тёмной темы: настройки с превью, применение к окнам.</summary>
public class ThemeShadeTests
{
    // Палитры Fluent — объекты Avalonia: создавать их можно только в потоке Avalonia, иначе обычный тест привяжет
    // к своему потоку диспетчер, и следующие тесты окон упадут (как было на CI в Linux).
    [AvaloniaFact]
    public void Shades_with_current_ones_first_and_defaults()
    {
        Assert.Equal(["Белый", "Тёплый", "Светло-серый", "Голубоватый"], ThemeShades.Light.Select(s => s.Name));
        Assert.Equal(["Чёрный", "Графит", "Нейтральный серый", "Сине-серый"], ThemeShades.Dark.Select(s => s.Name));
        Assert.Equal((LightShade.White, DarkShade.Graphite), (new UiSettings().LightShade, new UiSettings().DarkShade));

        // «Белый» теперь тоже получает нашу палитру: белые карточки и поля на белом фоне.
        var white = ThemeShades.Palette(LightShade.White)!;
        Assert.Equal(
            (Color.Parse("#FFFFFF"), Colors.White, Colors.White),
            (white.RegionColor, white.AltHigh, white.ChromeMediumLow));
        Assert.Equal(
            (Color.Parse("#EEF0F3"), Color.Parse("#E3E6EA"), Color.Parse("#C9CED6")),
            (white.ChromeLow, white.ChromeMedium, white.ChromeHigh));
        // «Чёрный» — стандартная палитра Fluent.
        Assert.Null(ThemeShades.Palette(DarkShade.Black));
        var warm = ThemeShades.Palette(LightShade.Warm)!;
        Assert.Equal((Color.Parse("#F8F6F1"), Colors.White), (warm.RegionColor, warm.AltHigh)); // фон тонирован, поля — белые
        Assert.Equal(Colors.White, warm.ChromeMediumLow);
        Assert.Equal(Color.Parse("#22272E"), ThemeShades.Palette(DarkShade.Slate)!.RegionColor);
    }

    [Fact]
    public async Task Shades_are_applied_on_open_and_saved_from_settings()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        var vm = fixture.ViewModel;
        await vm.InitializeAsync();
        Assert.Equal((LightShade.White, DarkShade.Graphite), fixture.Shell.AppliedShades);

        fixture.Dialogs.SettingsEditor = settings =>
        {
            settings.LightShadeIndex = (int)LightShade.Warm;
            settings.DarkShadeIndex = (int)DarkShade.Slate;
            Assert.Equal(("Тёплый", "Сине-серый"), (settings.LightShadePreview.Name, settings.DarkShadePreview.Name));
            Assert.True(settings.IsAppearanceDirty);
            return true;
        };
        await vm.OpenSettingsCommand.ExecuteAsync(null);

        Assert.Equal((LightShade.Warm, DarkShade.Slate), (fixture.Settings.Settings.Ui.LightShade, fixture.Settings.Settings.Ui.DarkShade));
        Assert.Equal((LightShade.Warm, DarkShade.Slate), fixture.Shell.AppliedShades);
    }

    [AvaloniaFact]
    public void Applying_shades_recolors_open_windows_of_both_themes()
    {
        var app = Application.Current!;
        var dark = new Window { RequestedThemeVariant = ThemeVariant.Dark, Width = 200, Height = 100 };
        var light = new Window { RequestedThemeVariant = ThemeVariant.Light, Width = 200, Height = 100 };
        dark.Show();
        light.Show();
        static Color Region(Window w) => w.TryFindResource("SystemRegionColor", w.ActualThemeVariant, out var value) ? (Color)value! : default;
        try
        {
            ThemeShades.Apply(app, LightShade.Warm, DarkShade.Graphite);
            Assert.Equal((Color.Parse("#F8F6F1"), Color.Parse("#262624")), (Region(light), Region(dark)));
            ThemeShades.Apply(app, LightShade.Cool, DarkShade.Slate);
            Assert.Equal((Color.Parse("#F3F6FA"), Color.Parse("#22272E")), (Region(light), Region(dark)));
            Assert.Single(app.Styles.OfType<FluentTheme>()); // тема заменяется, а не добавляется
        }
        finally
        {
            ThemeShades.Apply(app, LightShade.White, DarkShade.Black); // остальным тестам — стандартная тема
            Assert.Equal(Color.Parse("#FFFFFF"), Region(light));
            dark.Close();
            light.Close();
        }

        Assert.Equal(Color.Parse("#000000"), Region(dark));
    }

    [AvaloniaFact]
    public async Task Selected_row_has_soft_tint_and_accent_marker_and_new_base_is_neutral()
    {
        using var fixture = new ViewModelFixture();
        var window = await MainWindowTests.OpenAsync(fixture);
        var vm = fixture.ViewModel;
        vm.ToolbarPlacementIndex = (int)ToolbarPlacement.Left;
        vm.NavigationCollapsed = false;
        vm.SelectedTreeItem = vm.TreeItems.OfType<FolderNodeViewModel>()
            .SelectMany(f => f.Children).OfType<BaseNodeViewModel>().First();
        MainWindowTests.Render();

        var add = window.FindControl<Button>("WorkspaceAddButton")!;
        Assert.DoesNotContain("accent", add.Classes);
        var selected = window.GetVisualDescendants().OfType<TreeViewItem>().First(item => item.IsSelected);
        var root = selected.GetVisualDescendants().OfType<Border>().First(border => border.Name == "PART_LayoutRoot");
        var background = Assert.IsAssignableFrom<ISolidColorBrush>(root.Background);
        Assert.Equal(Color.Parse("#332B7FD0"), background.Color);
        Assert.Equal(new Thickness(3, 0, 0, 0), root.BorderThickness);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("light")]
    [InlineData("dark")]
    public void Appearance_tab_shows_both_shade_choices_with_previews(string theme)
    {
        var window = new SettingsWindow(new SettingsViewModel(new SettingsValues()))
        {
            RequestedThemeVariant = theme == "dark" ? ThemeVariant.Dark : ThemeVariant.Light,
        };
        window.Show();
        window.FindControl<TabControl>("Tabs")!.SelectedItem = window.FindControl<TabItem>("AppearanceTab");
        window.FindControl<TabControl>("AppearanceTabs")!.SelectedItem = window.FindControl<TabItem>("DesignSubTab");
        MainWindowTests.Render();

        Color Preview(string name) =>
            ((ISolidColorBrush)window.FindControl<ContentControl>(name)!.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("shadePreview")).Background!).Color;
        var lightBox = window.FindControl<ComboBox>("LightShadeBox")!;
        var darkBox = window.FindControl<ComboBox>("DarkShadeBox")!;
        Assert.Equal((4, 4), (lightBox.ItemCount, darkBox.ItemCount));
        Assert.Equal((Color.Parse("#FFFFFF"), Color.Parse("#262624")), (Preview("LightShadePreview"), Preview("DarkShadePreview")));

        // Как на эскизе: светлая — слева, тёмная — справа, превью — под своим списком.
        Assert.True(lightBox.TranslatePoint(default, window)!.Value.X < darkBox.TranslatePoint(default, window)!.Value.X);
        Assert.True(window.FindControl<ContentControl>("DarkShadePreview")!.TranslatePoint(default, window)!.Value.Y > darkBox.TranslatePoint(default, window)!.Value.Y);

        lightBox.SelectedIndex = (int)LightShade.Warm;
        darkBox.SelectedIndex = (int)DarkShade.Slate;
        MainWindowTests.Render();
        Assert.Equal((Color.Parse("#F8F6F1"), Color.Parse("#22272E")), (Preview("LightShadePreview"), Preview("DarkShadePreview")));
        MainWindowTests.Snapshot(window, "54-shades-settings-" + theme);
        window.Close();
    }
}
