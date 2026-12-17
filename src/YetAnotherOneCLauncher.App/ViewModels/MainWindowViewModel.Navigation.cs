using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace YetAnotherOneCLauncher.App.ViewModels;

/// <summary>Отбор баз по источнику: все, только личный список или только общие.</summary>
public enum BaseSourceFilter
{
    All,
    Personal,
    Common,
}

/// <summary>Развёрнутая панель навигации: фильтры, папки, метки и источники.</summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>Верхнеуровневые обычные папки для панели навигации.</summary>
    public ObservableCollection<FolderNodeViewModel> NavigationFolders { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTree), nameof(ShowList), nameof(IsSourceAll), nameof(IsSourcePersonal), nameof(IsSourceCommon))]
    public partial BaseSourceFilter SourceFilter { get; set; }

    public bool IsSourceAll => SourceFilter == BaseSourceFilter.All;

    public bool IsSourcePersonal => SourceFilter == BaseSourceFilter.Personal;

    public bool IsSourceCommon => SourceFilter == BaseSourceFilter.Common;

    public bool IsNavListExpanded => !IsNavSectionCollapsed("list");

    public bool IsNavFoldersExpanded => !IsNavSectionCollapsed("folders");

    public bool IsNavTagsExpanded => !IsNavSectionCollapsed("tags");

    public bool IsNavSourcesExpanded => !IsNavSectionCollapsed("sources");

    public int AllBasesNavCount => _bases.Count;

    public int RecentNavCount => _catalog is null ? 0 : _settings.UserData.Recent(_catalog.InfoBases, RecentCount).Count;

    public int FavoritesNavCount => _bases.Count(b => b.IsFavorite);

    public int EdtProjectsNavCount => _edtCatalog.Projects.Count;

    public int AllSourcesNavCount => _bases.Count;

    public int PersonalSourceNavCount => _bases.Count(b => !b.InfoBase.IsReadOnly);

    public int CommonSourceNavCount => _bases.Count(b => b.InfoBase.IsReadOnly);

    internal void NotifyNavigationCounts()
    {
        OnPropertyChanged(nameof(AllBasesNavCount));
        OnPropertyChanged(nameof(RecentNavCount));
        OnPropertyChanged(nameof(FavoritesNavCount));
        OnPropertyChanged(nameof(EdtProjectsNavCount));
        OnPropertyChanged(nameof(AllSourcesNavCount));
        OnPropertyChanged(nameof(PersonalSourceNavCount));
        OnPropertyChanged(nameof(CommonSourceNavCount));
    }

    /// <summary>Свернуть или развернуть раздел навигации; состояние запоминается в настройках.</summary>
    [RelayCommand]
    private void ToggleNavSection(string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return;
        }

        var sections = _settings.Settings.Ui.NavigationCollapsedSections ??= [];
        var collapsed = sections.TryGetValue(key, out var current) && current;
        if (collapsed)
        {
            sections.Remove(key);
        }
        else
        {
            sections[key] = true;
        }

        _settings.RequestSave();
        OnPropertyChanged(key switch
        {
            "list" => nameof(IsNavListExpanded),
            "folders" => nameof(IsNavFoldersExpanded),
            "tags" => nameof(IsNavTagsExpanded),
            "sources" => nameof(IsNavSourcesExpanded),
            _ => string.Empty,
        });
    }

    private bool IsNavSectionCollapsed(string key) =>
        _settings.Settings.Ui.NavigationCollapsedSections is { } sections
        && sections.TryGetValue(key, out var collapsed)
        && collapsed;

    [RelayCommand]
    private void ShowAllSources() => SourceFilter = BaseSourceFilter.All;

    [RelayCommand]
    private void ShowPersonalSource() => SourceFilter = BaseSourceFilter.Personal;

    [RelayCommand]
    private void ShowCommonSource() => SourceFilter = BaseSourceFilter.Common;

    /// <summary>Перейти к папке: дерево, все базы, без поиска и отборов, затем выделить папку.</summary>
    [RelayCommand]
    private void NavigateToFolder(FolderNodeViewModel? folder)
    {
        if (folder is null)
        {
            return;
        }

        IsTreeMode = true;
        ListFilter = BaseListFilter.All;
        SourceFilter = BaseSourceFilter.All;
        SearchText = string.Empty;
        ClearTagFilterCommand.Execute(null);
        SelectedTreeItem = folder;
    }

    partial void OnSourceFilterChanged(BaseSourceFilter value)
    {
        OnPropertyChanged(nameof(ShowTree));
        OnPropertyChanged(nameof(ShowList));
        RebuildList();
    }
}
