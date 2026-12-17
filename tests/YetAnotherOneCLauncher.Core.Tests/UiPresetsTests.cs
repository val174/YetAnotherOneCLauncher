using System.Text;
using YetAnotherOneCLauncher.Core.Exchange;
using YetAnotherOneCLauncher.Core.Settings;

namespace YetAnotherOneCLauncher.Core.Tests;

public class UiPresetTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 9, 0, 0, TimeSpan.FromHours(3));

    private static UiPreset Compact => UiPresetCatalog.BuiltIn.Single(p => p.Id == UiPresetCatalog.WorkspaceId);

    [Fact]
    public void Built_in_presets_are_unique_and_named()
    {
        Assert.Equal(2, UiPresetCatalog.BuiltIn.Count);
        Assert.Equal(2, UiPresetCatalog.BuiltIn.Select(p => p.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(2, UiPresetCatalog.BuiltIn.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(UiPresetCatalog.BuiltIn, p => Assert.False(string.IsNullOrWhiteSpace(p.Name)));
    }

    [Fact]
    public void Compact_preset_applies_expected_layout()
    {
        var ui = new UiSettings();

        UiPresetCatalog.ApplyPreset(ui, Compact);

        Assert.Equal(UiPresetCatalog.WorkspaceId, ui.PresetId);
        Assert.Equal(ThemeMode.Dark, ui.Theme);
        Assert.Equal(DarkShade.Graphite, ui.DarkShade);
        Assert.Equal(ToolbarPlacement.Left, ui.ToolbarPlacement);
        Assert.True(ui.TwoLineRows);
        Assert.True(ui.ShowDetails);
        Assert.False(ui.ShowRowLaunchButtons);
        Assert.True(ui.ShowSideLaunchButtons);
        Assert.False(ui.ShowTagBar);
        Assert.Equal(RowLaunchPlacement.Left, ui.RowLaunchPlacement);
        Assert.Equal(RowStripes.Moderate, ui.RowStripes);
    }

    [Fact]
    public void Capture_and_apply_keep_every_appearance_field()
    {
        var ui = new UiSettings
        {
            Theme = ThemeMode.Light,
            LightShade = LightShade.Cool,
            IconStyle = IconStyle.Plate,
            ViewMode = CatalogViewMode.List,
            ToolbarPlacement = ToolbarPlacement.Left,
            ShowSideToolbar = false,
            TwoLineRows = true,
            ShowDetails = false,
            ShowTagBar = false,
            ShowRowLaunchButtons = false,
            RowLaunchPlacement = RowLaunchPlacement.Left,
            ShowSideLaunchButtons = false,
            RowStripes = RowStripes.Strong,
            DetailsWidth = 420,
            ColumnWidths = new Dictionary<string, double> { ["Platform"] = 170, ["Mode"] = 90, ["LastLaunch"] = 150 },
        };

        var captured = UiPresetCatalog.Capture(ui);
        var restored = new UiSettings();
        UiPresetCatalog.Apply(restored, captured);

        Assert.True(captured.SameAs(UiPresetCatalog.Capture(restored)));
        Assert.Equal(420d, restored.DetailsWidth);
        Assert.Equal(170d, restored.ColumnWidths["Platform"]);
    }

    [Fact]
    public void Apply_does_not_touch_window_hotkeys_or_favorites()
    {
        var ui = new UiSettings
        {
            Window = new WindowPlacement { X = 10, Y = 20, Width = 800, Height = 600 },
            CollapsedFolders = ["/Архив"],
            HotKeys = new Dictionary<string, string> { ["Search"] = "Ctrl+K" },
        };

        UiPresetCatalog.Apply(ui, Compact.Data);

        Assert.NotNull(ui.Window);
        Assert.Equal(["/Архив"], ui.CollapsedFolders);
        Assert.Equal("Ctrl+K", ui.HotKeys["Search"]);
        Assert.Equal(ToolbarPlacement.Left, ui.ToolbarPlacement);
    }

    [Fact]
    public void Manual_change_marks_view_custom_until_preset_applied_again()
    {
        var ui = new UiSettings();
        UiPresetCatalog.ApplyPreset(ui, Compact);
        Assert.False(UiPresetCatalog.IsCustomized(ui));

        ui.RowStripes = RowStripes.Strong;

        Assert.True(UiPresetCatalog.IsCustomized(ui));

        UiPresetCatalog.ApplyPreset(ui, Compact);
        Assert.False(UiPresetCatalog.IsCustomized(ui));
    }

    [Fact]
    public void SaveAs_creates_custom_preset_and_selects_it()
    {
        var ui = new UiSettings();

        var result = UiPresetCatalog.SaveAs(ui, "  Мой вид  ", Now);

        Assert.True(result.Ok);
        Assert.Equal("Мой вид", result.Preset!.Name);
        Assert.StartsWith("custom:", result.Preset.Id, StringComparison.Ordinal);
        Assert.Single(ui.CustomPresets);
        Assert.Equal(result.Preset.Id, ui.PresetId);
        Assert.Equal("Мой вид", UiPresetCatalog.Find(ui, ui.PresetId)?.Name);
    }

    [Fact]
    public void SaveAs_rejects_empty_duplicate_and_builtin_names()
    {
        var ui = new UiSettings();
        Assert.False(UiPresetCatalog.SaveAs(ui, "   ", Now).Ok);
        Assert.True(UiPresetCatalog.SaveAs(ui, "Мой вид", Now).Ok);

        Assert.False(UiPresetCatalog.SaveAs(ui, "мой вид", Now).Ok);
        Assert.False(UiPresetCatalog.SaveAs(ui, "Рабочее место", Now).Ok);
        Assert.Single(ui.CustomPresets);
    }

    [Fact]
    public void SaveAs_limits_custom_presets()
    {
        var ui = new UiSettings();

        for (var i = 0; i < UiPresetCatalog.MaxCustomPresets; i++)
        {
            Assert.True(UiPresetCatalog.SaveAs(ui, $"Дом {i}", Now).Ok);
        }

        var result = UiPresetCatalog.SaveAs(ui, "Ещё один", Now);

        Assert.False(result.Ok);
        Assert.NotNull(result.Error);
        Assert.Equal(UiPresetCatalog.MaxCustomPresets, ui.CustomPresets.Count);
    }

    [Fact]
    public void Rename_changes_name_but_not_data()
    {
        var ui = new UiSettings();
        var created = UiPresetCatalog.SaveAs(ui, "Первый", Now).Preset!;
        var before = created.Data;

        var result = UiPresetCatalog.Rename(ui, created.Id, "  Второй ");

        Assert.True(result.Ok);
        Assert.Equal("Второй", result.Preset!.Name);
        Assert.True(before.SameAs(result.Preset.Data));
        Assert.Equal("Второй", ui.CustomPresets.Single().Name);
        Assert.False(UiPresetCatalog.Rename(ui, "builtin:workspace", "Чужой").Ok);
    }

    [Fact]
    public void Delete_removes_custom_preset_and_marks_view_custom()
    {
        var ui = new UiSettings();
        var created = UiPresetCatalog.SaveAs(ui, "Мой вид", Now).Preset!;

        Assert.True(UiPresetCatalog.Delete(ui, created.Id));

        Assert.Empty(ui.CustomPresets);
        Assert.Equal(UiPresetCatalog.CustomPresetId, ui.PresetId);
        Assert.False(UiPresetCatalog.Delete(ui, "builtin:workspace"));
    }

    [Fact]
    public void Export_and_import_round_trip()
    {
        var ui = new UiSettings();
        var created = UiPresetCatalog.SaveAs(ui, "Мой вид", Now).Preset!;

        var bytes = UiPresetExchange.Serialize(created);
        var imported = UiPresetExchange.Deserialize(bytes, Now.AddHours(1));

        Assert.True(imported.Ok);
        Assert.Equal("Мой вид", imported.Preset!.Name);
        Assert.Equal(Now, imported.Preset.CreatedAt);
        Assert.True(created.Data.SameAs(imported.Preset.Data));
        Assert.NotEqual(created.Id, imported.Preset.Id);
        Assert.StartsWith("custom:", imported.Preset.Id, StringComparison.Ordinal);
    }

    [Fact]
    public void Preset_file_has_no_passwords_or_paths()
    {
        var ui = new UiSettings();
        var preset = UiPresetCatalog.SaveAs(ui, "Мой вид", Now).Preset!;

        var text = Encoding.UTF8.GetString(UiPresetExchange.Serialize(preset));

        Assert.False(text.Contains("password", StringComparison.OrdinalIgnoreCase));
        Assert.False(text.Contains("ibases", StringComparison.OrdinalIgnoreCase));
        Assert.False(text.Contains("C:\\", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("\"format\": \"YetAnotherOneCLauncher.Preset\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Import_ignores_unknown_fields_and_sanitizes_values()
    {
        const string json = """
            {
              "format": "YetAnotherOneCLauncher.Preset",
              "version": 1,
              "name": "Чужой",
              "settings": {
                "theme": "Dark",
                "toolbarPlacement": "Top",
                "detailsWidth": 9999,
                "columnWidths": { "Platform": 9999, "Unknown": 100 },
                "futureOption": 42
              },
              "somethingNew": true
            }
            """;

        var result = UiPresetExchange.Deserialize(json, Now);

        Assert.True(result.Ok);
        Assert.Equal(ThemeMode.Dark, result.Preset!.Data.Theme);
        Assert.Equal(700d, result.Preset.Data.DetailsWidth);
        Assert.Equal(800d, result.Preset.Data.ColumnWidths["Platform"]);
        Assert.False(result.Preset.Data.ColumnWidths.ContainsKey("Unknown"));
    }

    [Fact]
    public void Import_rejects_wrong_format_version_and_size()
    {
        Assert.NotNull(UiPresetExchange.Deserialize("{}", Now).Error);
        Assert.NotNull(UiPresetExchange.Deserialize("""{ "format": "Other", "version": 1 }""", Now).Error);
        Assert.NotNull(UiPresetExchange.Deserialize(
            """{ "format": "YetAnotherOneCLauncher.Preset", "version": 2, "name": "X", "settings": {} }""", Now).Error);
        Assert.NotNull(UiPresetExchange.Deserialize(
            new byte[UiPresetExchange.MaxFileBytes + 1], Now).Error);
        Assert.NotNull(UiPresetExchange.Deserialize(
            """{ "format": "YetAnotherOneCLauncher.Preset", "version": 1, "name": "X", "settings": { "theme": "Neon" } }""", Now).Error);
    }

    [Fact]
    public void Import_with_same_name_adds_copy_or_replaces()
    {
        var ui = new UiSettings();
        UiPresetCatalog.SaveAs(ui, "Мой вид", Now);
        var imported = new UiPreset
        {
            Id = "custom:other",
            Name = "Мой вид",
            CreatedAt = Now,
            Data = new UiPresetData { Theme = ThemeMode.Light, ToolbarPlacement = ToolbarPlacement.Top },
        };

        var copy = UiPresetCatalog.AddImported(ui, imported, replaceByName: false);

        Assert.True(copy.Ok);
        Assert.Equal("Мой вид (2)", copy.Preset!.Name);
        Assert.Equal(2, ui.CustomPresets.Count);

        var replaced = UiPresetCatalog.AddImported(ui, imported, replaceByName: true);

        Assert.True(replaced.Ok);
        Assert.Equal(2, ui.CustomPresets.Count);
        Assert.Equal(ThemeMode.Light, ui.CustomPresets.First(p => p.Name == "Мой вид").Data.Theme);
        Assert.Equal(replaced.Preset!.Id, ui.PresetId);
    }

    [Fact]
    public void Normalize_drops_broken_custom_presets_and_repairs_active_id()
    {
        var ui = new UiSettings { PresetId = "custom:missing" };
        ui.CustomPresets =
        [
            null!,
            new UiPreset { Id = "", Name = "Пусто" },
            new UiPreset { Id = "builtin:workspace", Name = "Чужой id" },
            new UiPreset { Id = "custom:1", Name = "Классический" },
            new UiPreset { Id = "custom:2", Name = "  Хороший  ", Data = new UiPresetData { DetailsWidth = 9999 } },
            new UiPreset { Id = "custom:2", Name = "Дубль" },
        ];

        UiPresetCatalog.Normalize(ui);

        Assert.Single(ui.CustomPresets);
        Assert.Equal("Хороший", ui.CustomPresets[0].Name);
        Assert.Equal(700d, ui.CustomPresets[0].Data.DetailsWidth);
        Assert.Equal(UiPresetCatalog.CustomPresetId, ui.PresetId);
    }

    [Fact]
    public async Task Custom_presets_survive_settings_round_trip()
    {
        using var temp = new TempDirectory();
        var store = new SettingsStore(temp.Path);
        var settings = new LauncherSettings();
        var created = UiPresetCatalog.SaveAs(settings.Ui, "Мой вид", Now).Preset!;

        await store.SaveAsync(settings);
        var loaded = (await store.LoadAsync()).Settings;

        Assert.Equal(created.Id, loaded.Ui.PresetId);
        Assert.Single(loaded.Ui.CustomPresets);
        Assert.Equal("Мой вид", loaded.Ui.CustomPresets[0].Name);
        Assert.True(created.Data.SameAs(loaded.Ui.CustomPresets[0].Data));
    }

    [Fact]
    public void Legacy_compact_preset_becomes_workspace_with_collapsed_navigation()
    {
        var ui = new UiSettings { PresetId = UiPresetCatalog.LegacyCompactId };

        UiPresetCatalog.Normalize(ui);

        Assert.Equal(UiPresetCatalog.WorkspaceId, ui.PresetId);
        Assert.True(ui.NavigationCollapsed);
        Assert.Equal(RowStripes.Moderate, ui.RowStripes);
    }

    [Fact]
    public void Saved_workspace_preset_gets_row_stripes_back()
    {
        var ui = new UiSettings { PresetId = UiPresetCatalog.WorkspaceId, RowStripes = RowStripes.None };

        UiPresetCatalog.Normalize(ui);

        Assert.Equal(RowStripes.Moderate, ui.RowStripes);
    }

    [Fact]
    public void Saved_workspace_preset_gets_properties_panel_and_side_launch_buttons()
    {
        var ui = new UiSettings
        {
            PresetId = UiPresetCatalog.WorkspaceId,
            ShowDetails = false,
            ShowRowLaunchButtons = true,
            ShowSideLaunchButtons = false,
        };

        UiPresetCatalog.Normalize(ui);

        Assert.True(ui.ShowDetails);
        Assert.False(ui.ShowRowLaunchButtons);
        Assert.True(ui.ShowSideLaunchButtons);
        Assert.Equal(UiPresetCatalog.WorkspaceId, ui.PresetId);
    }

    [Fact]
    public void Custom_workspace_changes_are_not_overwritten()
    {
        var ui = new UiSettings
        {
            PresetId = UiPresetCatalog.WorkspaceId,
            ShowDetails = true,
            ShowRowLaunchButtons = true,
            ShowSideLaunchButtons = false,
        };

        UiPresetCatalog.Normalize(ui);

        Assert.True(ui.ShowDetails);
        Assert.True(ui.ShowRowLaunchButtons);
        Assert.False(ui.ShowSideLaunchButtons);
    }

    [Fact]
    public void Custom_preset_keeps_its_row_stripes_choice()
    {
        var ui = new UiSettings { PresetId = UiPresetCatalog.CustomPresetId, RowStripes = RowStripes.None };

        UiPresetCatalog.Normalize(ui);

        Assert.Equal(RowStripes.None, ui.RowStripes);
    }

    [Fact]
    public async Task Existing_settings_without_preset_id_is_custom()
    {
        using var temp = new TempDirectory();
        var store = new SettingsStore(temp.Path);
        await File.WriteAllTextAsync(store.FilePath, """{ "ui": { "theme": "Light" } }""");

        var loaded = (await store.LoadAsync()).Settings;

        Assert.Equal(ThemeMode.Light, loaded.Ui.Theme);
        Assert.Equal(UiPresetCatalog.CustomPresetId, loaded.Ui.PresetId);
        Assert.Empty(loaded.Ui.CustomPresets);
    }
}



