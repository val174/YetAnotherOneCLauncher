using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YetAnotherOneCLauncher.Core.Settings;

namespace YetAnotherOneCLauncher.App.ViewModels;

/// <summary>
/// Раскладка главного окна (задача #31): панель команд сверху — в одной строке с поиском, меню и кнопками окна —
/// или слева, вертикально; левую можно скрыть кнопкой в левом верхнем углу.
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>Где панель команд: 0 — сверху, 1 — слева (<see cref="ToolbarPlacement"/>; настройка «Внешний вид»).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsToolbarLeft), nameof(IsToolbarTop), nameof(IsSideToolbarVisible),
        nameof(IsNavigationExpanded), nameof(IsNavigationCollapsedRail), nameof(IsToolbarEffectiveLeft), nameof(IsToolbarEffectiveTop))]
    public partial int ToolbarPlacementIndex { get; set; }

    public bool IsToolbarLeft => ToolbarPlacementIndex == (int)ToolbarPlacement.Left;

    public bool IsToolbarTop => !IsToolbarLeft;

    /// <summary>Панель слева показана (кнопка в левом верхнем углу; запоминается).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSideToolbarVisible), nameof(IsNavigationExpanded), nameof(IsNavigationCollapsedRail),
        nameof(IsToolbarEffectiveLeft), nameof(IsToolbarEffectiveTop))]
    public partial bool ShowSideToolbar { get; set; } = true;

    /// <summary>Панель навигации слева свёрнута в полосу значков; запоминается между запусками.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNavigationExpanded), nameof(IsNavigationCollapsedRail),
        nameof(IsToolbarEffectiveLeft), nameof(IsToolbarEffectiveTop))]
    public partial bool NavigationCollapsed { get; set; }

    /// <summary>Видна панель слева: она выбрана и не скрыта.</summary>
    public bool IsSideToolbarVisible => IsToolbarLeft && ShowSideToolbar;

    /// <summary>Развёрнутая панель навигации с подписями разделов.</summary>
    public bool IsNavigationExpanded => IsToolbarLeft && ShowSideToolbar && !NavigationCollapsed;

    /// <summary>Свёрнутая панель: полоса значков панели команд.</summary>
    public bool IsNavigationCollapsedRail => IsToolbarLeft && ShowSideToolbar && NavigationCollapsed;

    /// <summary>Панель команд слева: только когда навигация свёрнута; в развёрнутом режиме команды уходят в строку заголовка.</summary>
    public bool IsToolbarEffectiveLeft => IsNavigationCollapsedRail;

    public bool IsToolbarEffectiveTop => IsToolbarTop || IsNavigationExpanded;

    partial void OnToolbarPlacementIndexChanged(int value)
    {
        if (_suppressSettingsSync)
        {
            return;
        }

        _settings.Settings.Ui.ToolbarPlacement = value == (int)ToolbarPlacement.Left ? ToolbarPlacement.Left : ToolbarPlacement.Top;
        _settings.RequestSave();
    }

    partial void OnShowSideToolbarChanged(bool value)
    {
        if (_suppressSettingsSync)
        {
            return;
        }

        _settings.Settings.Ui.ShowSideToolbar = value;
        _settings.RequestSave();
    }

    /// <summary>Кнопка в левом верхнем углу: скрыть или показать панель команд слева.</summary>
    [RelayCommand]
    private void ToggleSideToolbar() => ShowSideToolbar = !ShowSideToolbar;

    /// <summary>Стрелка на панели: свернуть её в полосу значков или развернуть обратно.</summary>
    [RelayCommand]
    private void ToggleNavigation() => NavigationCollapsed = !NavigationCollapsed;

    partial void OnNavigationCollapsedChanged(bool value)
    {
        if (_suppressSettingsSync)
        {
            return;
        }

        _settings.Settings.Ui.NavigationCollapsed = value;
        _settings.RequestSave();
    }
}
