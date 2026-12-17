using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YetAnotherOneCLauncher.Core.Launching;
using YetAnotherOneCLauncher.Core.Platforms;

namespace YetAnotherOneCLauncher.App.ViewModels;

/// <summary>Состояние панели свойств: режим запуска по умолчанию и свёрнутые группы.</summary>
public sealed partial class MainWindowViewModel
{
    public bool IsDefaultEnterprise => DefaultLaunchModeFor(SelectedInfoBase) == LaunchMode.Enterprise;

    public bool IsDefaultDesigner => DefaultLaunchModeFor(SelectedInfoBase) == LaunchMode.Designer;

    public string DefaultLaunchModeCaption => IsDefaultEnterprise ? "1С: Предприятие" : "Конфигуратор";

    private LaunchMode DefaultLaunchModeFor(InfoBaseViewModel? target) =>
        target is { } baseVm ? _settings.UserData.DefaultLaunchMode(baseVm.InfoBase) : LaunchMode.Enterprise;

    [RelayCommand(CanExecute = nameof(CanLaunch))]
    private Task LaunchDefaultAsync(InfoBaseViewModel? target)
    {
        target ??= SelectedInfoBase;
        return target is null
            ? Task.CompletedTask
            : DefaultLaunchModeFor(target) == LaunchMode.Designer
                ? LaunchDesignerAsync(target)
                : LaunchEnterpriseAsync(target);
    }

    [RelayCommand(CanExecute = nameof(CanLaunch))]
    private async Task LaunchOnFallbackPlatformAsync(InfoBaseViewModel? target)
    {
        target ??= SelectedInfoBase;
        if (target is null || FallbackPlatformVersion(target) is not { } version)
        {
            return;
        }

        var profile = _settings.UserData.LaunchProfile(target.InfoBase);
        var versionText = version.ToString();
        await LaunchAsync(
            target,
            LaunchMode.Enterprise,
            new OneOffLaunch(string.Empty, profile?.UserName ?? string.Empty, string.Empty, null, new PlatformChoice(versionText, versionText)));
    }

    public bool IsFallbackPlatformAvailable =>
        SelectedInfoBase is { IsPlatformMissing: true } && FallbackPlatformVersion(SelectedInfoBase) is not null;

    public string FallbackPlatformActionText =>
        FallbackPlatformVersion(SelectedInfoBase) is { } version
            ? $"Запустить на {version.Major}.{version.Minor}.{version.Release}"
            : "Запустить на доступной версии";

    private PlatformVersion? FallbackPlatformVersion(InfoBaseViewModel? target)
    {
        if (target is null)
        {
            return null;
        }

        var request = new LaunchRequest(target.InfoBase, LaunchMode.Enterprise)
        {
            PlatformVersionOverride = target.PlatformVersionOverride,
        };
        var plan = LaunchPlanner.Plan(request, _installations, _starterDefaultVersion, _settings.Settings.Launch.ToLaunchOptions());
        return plan is LaunchPlan.ConfirmFallback fallback ? fallback.Command.Platform.Version : null;
    }

    /// <summary>Выбрать режим главной кнопки запуска для выбранной базы; запоминается в настройках.</summary>
    [RelayCommand]
    private void SetDefaultLaunchMode(string? mode)
    {
        if (SelectedInfoBase is not { } target)
        {
            return;
        }

        var value = string.Equals(mode, nameof(LaunchMode.Designer), StringComparison.OrdinalIgnoreCase)
            ? LaunchMode.Designer
            : LaunchMode.Enterprise;
        if (_settings.UserData.DefaultLaunchMode(target.InfoBase) == value)
        {
            return;
        }

        _settings.UserData.SetDefaultLaunchMode(target.InfoBase, value);
        _settings.RequestSave();
        OnPropertyChanged(nameof(IsDefaultEnterprise));
        OnPropertyChanged(nameof(IsDefaultDesigner));
        OnPropertyChanged(nameof(DefaultLaunchModeCaption));
    }

    [ObservableProperty]
    public partial bool IsLaunchPropertiesExpanded { get; set; } = true;

    [ObservableProperty]
    public partial bool IsConnectionPropertiesExpanded { get; set; } = true;

    [ObservableProperty]
    public partial bool IsStatePropertiesExpanded { get; set; }

    [RelayCommand]
    private void TogglePropertiesGroup(string? group)
    {
        switch (group)
        {
            case "launch":
                IsLaunchPropertiesExpanded = !IsLaunchPropertiesExpanded;
                break;
            case "connection":
                IsConnectionPropertiesExpanded = !IsConnectionPropertiesExpanded;
                break;
            case "state":
                IsStatePropertiesExpanded = !IsStatePropertiesExpanded;
                break;
        }
    }

    /// <summary>Панель свойств базы видна только у выбранной базы, а не у проекта EDT.</summary>
    public bool IsBasePropertiesVisible => HasSelection && !IsEdtProjectSelected;

    /// <summary>Переключение вида списка доступно только в общем списке без поиска.</summary>
    public bool CanSwitchTreeView => IsAllBasesMode && !HasSearch;

    public bool IsTreeViewActive => IsTreeMode && IsAllBasesMode && !HasSearch;

    public bool IsListViewActive => !IsTreeViewActive;

    [RelayCommand]
    private void SetTreeView() => IsTreeMode = true;

    [RelayCommand]
    private void SetListView() => IsTreeMode = false;
}
