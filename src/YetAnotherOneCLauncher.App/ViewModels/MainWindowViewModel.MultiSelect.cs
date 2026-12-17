using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YetAnotherOneCLauncher.Core.Cache;
using YetAnotherOneCLauncher.Core.Editing;
using YetAnotherOneCLauncher.Core.Launching;
using YetAnotherOneCLauncher.Core.Model;
using YetAnotherOneCLauncher.Core.Parsing;

namespace YetAnotherOneCLauncher.App.ViewModels;

/// <summary>Мультивыбор баз флажками и массовые действия над отмеченными базами.</summary>
public sealed partial class MainWindowViewModel
{
    private readonly HashSet<string> _multiSelectedKeys = new(StringComparer.OrdinalIgnoreCase);
    private bool _suppressMultiSelection;
    private string? _multiSelectAnchorKey;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSelectionModeOff))]
    public partial bool IsSelectionMode { get; set; }

    public bool IsSelectionModeOff => !IsSelectionMode;

    partial void OnIsSelectionModeChanged(bool value)
    {
        if (value)
        {
            _multiSelectAnchorKey ??= SelectedInfoBase?.InfoBase.IdentityKey;
            return;
        }

        _multiSelectAnchorKey = null;
        if (_bases.Any(b => b.IsMultiSelected))
        {
            SetMultiSelected([.. _bases], false);
        }
    }

    [RelayCommand]
    private void ToggleSelectionMode() => IsSelectionMode = !IsSelectionMode;

    /// <summary>Ctrl+щелчок по строке: включить режим выбора и переключить флажок базы.</summary>
    public void ToggleMultiSelection(InfoBaseViewModel target)
    {
        if (!IsSelectionMode)
        {
            IsSelectionMode = true;
        }

        SetMultiSelected([target], !target.IsMultiSelected);
        _multiSelectAnchorKey = target.InfoBase.IdentityKey;
    }

    /// <summary>Shift+щелчок: отметить диапазон от последней отмеченной базы до выбранной.</summary>
    public void SelectMultiSelectionRange(InfoBaseViewModel target)
    {
        if (!IsSelectionMode)
        {
            IsSelectionMode = true;
        }

        var ordered = VisibleBasesInOrder();
        var targetIndex = ordered.FindIndex(b => SameBase(b, target));
        var anchorIndex = _multiSelectAnchorKey is { } anchorKey
            ? ordered.FindIndex(b => string.Equals(b.InfoBase.IdentityKey, anchorKey, StringComparison.OrdinalIgnoreCase))
            : -1;
        if (anchorIndex < 0 && SelectedInfoBase is { } selected)
        {
            anchorIndex = ordered.FindIndex(b => SameBase(b, selected));
        }

        if (targetIndex < 0 || anchorIndex < 0)
        {
            SetMultiSelected([target], true);
            _multiSelectAnchorKey = target.InfoBase.IdentityKey;
            return;
        }

        _multiSelectAnchorKey ??= ordered[anchorIndex].InfoBase.IdentityKey;
        var from = Math.Min(anchorIndex, targetIndex);
        var to = Math.Max(anchorIndex, targetIndex);
        SetMultiSelected(ordered.GetRange(from, to - from + 1), true);
    }

    private List<InfoBaseViewModel> VisibleBasesInOrder()
    {
        if (!ShowTree)
        {
            return ListItems.OfType<BaseListItemViewModel>().Select(i => i.Base).Distinct().ToList();
        }

        var result = new List<InfoBaseViewModel>();
        void Walk(IEnumerable<TreeNodeViewModel> nodes)
        {
            foreach (var node in nodes)
            {
                if (node is BaseNodeViewModel baseNode)
                {
                    result.Add(baseNode.Base);
                }
                else if (node is FolderNodeViewModel { IsExpanded: true } folder)
                {
                    Walk(folder.Children);
                }
            }
        }

        Walk(TreeItems);
        return result;
    }

    private static bool SameBase(InfoBaseViewModel left, InfoBaseViewModel right) =>
        ReferenceEquals(left, right)
        || string.Equals(left.InfoBase.IdentityKey, right.InfoBase.IdentityKey, StringComparison.OrdinalIgnoreCase);

    public int CheckedBaseCount => _bases.Count(b => b.IsMultiSelected);

    public bool HasCheckedBases => CheckedBaseCount > 0;

    public string SelectionSummary => $"Выбрано: {CheckedBaseCount}";

    public string SelectionFavoriteText =>
        CheckedBases() is { Count: > 0 } targets && targets.All(b => b.IsFavorite) ? "Из избранного" : "В избранное";

    public bool CanCopySelectedToPersonal => CheckedBases().Any(b => b.InfoBase.IsReadOnly);

    public bool CanDeleteSelected => CheckedBases().Any(b => !b.InfoBase.IsReadOnly);

    public bool CanChangeSelectedServer => CheckedBases().Any(b =>
        !b.InfoBase.IsReadOnly && b.InfoBase.ConnectionKind == ConnectionKind.Server);

    public bool CanChangeSelectedBaseServer => SelectedInfoBase is
    {
        InfoBase.IsReadOnly: false,
        InfoBase.ConnectionKind: ConnectionKind.Server,
    };

    public bool CanClearSelectedCache => CheckedBases().Any(b => b.HasCache);

    public bool CanClearSelectedTags => CheckedBases().Any(b => b.AssignedTags.Count > 0);

    private List<InfoBaseViewModel> CheckedBases() => [.. _bases.Where(b => b.IsMultiSelected)];

    /// <summary>Подхватить отмеченные базы после перечитывания каталога и подписаться на флажки.</summary>
    private void AttachMultiSelectionToBases()
    {
        var existing = _bases.Select(b => b.InfoBase.IdentityKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _multiSelectedKeys.IntersectWith(existing);
        _suppressMultiSelection = true;
        try
        {
            foreach (var infoBase in _bases)
            {
                infoBase.IsMultiSelected = _multiSelectedKeys.Contains(infoBase.InfoBase.IdentityKey);
                infoBase.PropertyChanged += OnInfoBasePropertyChanged;
            }
        }
        finally
        {
            _suppressMultiSelection = false;
        }

        NotifyMultiSelectionChanged();
    }

    private void OnInfoBasePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_suppressMultiSelection || e.PropertyName != nameof(InfoBaseViewModel.IsMultiSelected)
            || sender is not InfoBaseViewModel infoBase)
        {
            return;
        }

        _multiSelectAnchorKey = infoBase.InfoBase.IdentityKey;
        if (infoBase.IsMultiSelected)
        {
            _multiSelectedKeys.Add(infoBase.InfoBase.IdentityKey);
        }
        else
        {
            _multiSelectedKeys.Remove(infoBase.InfoBase.IdentityKey);
        }

        NotifyMultiSelectionChanged();
    }

    private void NotifyMultiSelectionChanged()
    {
        OnPropertyChanged(nameof(CheckedBaseCount));
        OnPropertyChanged(nameof(HasCheckedBases));
        OnPropertyChanged(nameof(SelectionSummary));
        OnPropertyChanged(nameof(SelectionFavoriteText));
        OnPropertyChanged(nameof(CanCopySelectedToPersonal));
        OnPropertyChanged(nameof(CanDeleteSelected));
        OnPropertyChanged(nameof(CanChangeSelectedServer));
        OnPropertyChanged(nameof(CanChangeSelectedBaseServer));
        OnPropertyChanged(nameof(CanClearSelectedCache));
        OnPropertyChanged(nameof(CanClearSelectedTags));
        OnPropertyChanged(nameof(HasTagTarget));
        OnPropertyChanged(nameof(TagMenuItems));
    }

    [RelayCommand]
    private void SelectAllBases()
    {
        var targets = ListItems.OfType<BaseListItemViewModel>().Select(i => i.Base).Distinct().ToList();
        SetMultiSelected(targets, true);
    }

    [RelayCommand]
    private void ClearMultiSelection()
    {
        SetMultiSelected([.. _bases], false);
        _multiSelectAnchorKey = null;
    }

    private void SetMultiSelected(IReadOnlyList<InfoBaseViewModel> targets, bool selected)
    {
        _suppressMultiSelection = true;
        try
        {
            foreach (var target in targets)
            {
                target.IsMultiSelected = selected;
                if (selected)
                {
                    _multiSelectedKeys.Add(target.InfoBase.IdentityKey);
                }
                else
                {
                    _multiSelectedKeys.Remove(target.InfoBase.IdentityKey);
                }
            }
        }
        finally
        {
            _suppressMultiSelection = false;
        }

        NotifyMultiSelectionChanged();
    }

    [RelayCommand]
    private Task LaunchSelectedDefaultAsync() => LaunchSelectedBasesAsync(forcedMode: null);

    [RelayCommand]
    private Task LaunchSelectedEnterpriseAsync() => LaunchSelectedBasesAsync(LaunchMode.Enterprise);

    [RelayCommand]
    private Task LaunchSelectedDesignerAsync() => LaunchSelectedBasesAsync(LaunchMode.Designer);

    private async Task LaunchSelectedBasesAsync(LaunchMode? forcedMode)
    {
        var targets = CheckedBases();
        if (targets.Count == 0)
        {
            return;
        }

        if (targets.Count > 5
            && !await _dialogs.ConfirmAsync("Запуск выбранных баз", $"Запустить выбранные базы: {targets.Count}? Откроется сразу {targets.Count} окон 1С.", "Запустить"))
        {
            return;
        }

        var launched = 0;
        var failed = 0;
        string? lastError = null;
        foreach (var target in targets)
        {
            var mode = forcedMode ?? _settings.UserData.DefaultLaunchMode(target.InfoBase);
            await LaunchAsync(target, mode);
            if (IsErrorToastVisible)
            {
                failed++;
                lastError = ErrorToastDetail;
            }
            else
            {
                launched++;
            }
        }

        if (failed > 0)
        {
            StatusText = $"Запущено выбранных баз: {launched}; с ошибкой: {failed}.";
            ShowErrorToast("Не удалось запустить часть баз", lastError ?? $"Не удалось запустить баз: {failed}.");
        }
        else
        {
            StatusText = $"Запущено выбранных баз: {launched}.";
        }
    }

    [RelayCommand]
    private void ToggleSelectedFavorite()
    {
        var targets = CheckedBases();
        if (targets.Count == 0)
        {
            return;
        }

        var add = !targets.All(b => b.IsFavorite);
        var key = CurrentSelectionKey();
        foreach (var target in targets)
        {
            _settings.UserData.SetFavorite(target.InfoBase, add);
            target.Refresh();
        }

        _settings.RequestSave();
        RebuildTree();
        RebuildList();
        Reselect(key);
        StatusText = add
            ? $"Добавлено в избранное: {TargetsText(targets)}."
            : $"Убрано из избранного: {TargetsText(targets)}.";
        NotifyMultiSelectionChanged();
    }

    [RelayCommand]
    private void ClearSelectedTags()
    {
        var targets = CheckedBases();
        if (targets.Count == 0)
        {
            return;
        }

        foreach (var target in targets)
        {
            _settings.UserData.SetTags(target.InfoBase, []);
            target.RefreshTags();
        }

        StatusText = $"Метки сняты: {TargetsText(targets)}.";
        AfterTagsChanged();
    }

    [RelayCommand]
    private async Task CopySelectedToPersonalAsync()
    {
        var targets = CheckedBases().Where(b => b.InfoBase.IsReadOnly).ToList();
        if (targets.Count == 0)
        {
            await _dialogs.ShowMessageAsync(ListTitle, "Среди выбранных нет баз из общих списков, которые нужно копировать в личный список.");
            return;
        }

        var copied = 0;
        var names = _bases.Select(b => b.Name).ToList();
        if (await EditListAsync(
                document =>
                {
                    foreach (var source in targets)
                    {
                        var copy = PersonalListEditor.CopyBase(document, source.InfoBase, names);
                        names.Add(copy.Name);
                        copied++;
                    }
                },
                () => $"Скопировано в личный список: {copied}.",
                () => null))
        {
            StatusText += " Отмеченные общие базы остались в списке.";
        }
    }

    [RelayCommand]
    private async Task DeleteSelectedAsync()
    {
        var selected = CheckedBases();
        var targets = selected.Where(b => !b.InfoBase.IsReadOnly).ToList();
        if (targets.Count == 0)
        {
            await _dialogs.ShowMessageAsync(ListTitle, "Среди выбранных нет личных баз, которые можно удалить из списка.");
            return;
        }

        var skipped = selected.Count - targets.Count;
        var question = $"Удалить из списка выбранные базы: {targets.Count}?\nСами базы 1С (их данные) не удаляются."
                       + (skipped > 0 ? $"\nОбщих баз пропущено: {skipped}." : string.Empty);
        if (!await _dialogs.ConfirmAsync(ListTitle, question, "Удалить"))
        {
            return;
        }

        await EditListAsync(
            document =>
            {
                foreach (var target in targets)
                {
                    PersonalListEditor.DeleteBase(document, EntryRef.Of(target.InfoBase));
                }
            },
            () => $"Удалено из списка: {targets.Count}." + (skipped > 0 ? $" Общих пропущено: {skipped}." : string.Empty),
            () => null);
    }

    [RelayCommand]
    private async Task ClearSelectedCacheAsync()
    {
        var targets = CheckedBases();
        if (targets.Count == 0)
        {
            return;
        }

        await CacheScanTask;
        var directories = targets
            .SelectMany(t => _cacheReport.For(t.InfoBase)?.In(local: true, roaming: _settings.Settings.Cache.IncludeRoaming).ToList() ?? [])
            .DistinctBy(d => d.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (directories.Count == 0)
        {
            StatusText = "У выбранных баз нет кэша.";
            return;
        }

        await CleanCacheAsync(directories, "кэш выбранных баз");
    }

    [RelayCommand]
    private Task ChangeSelectedServerAsync() => ChangeServerForAsync(CheckedBases());

    [RelayCommand]
    private Task ChangeServerForBaseAsync(InfoBaseViewModel? target) =>
        target is null ? Task.CompletedTask : ChangeServerForAsync([target]);

    private async Task ChangeServerForAsync(List<InfoBaseViewModel> selected)
    {
        var targets = selected.Where(b =>
            !b.InfoBase.IsReadOnly && b.InfoBase.ConnectionKind == ConnectionKind.Server).ToList();
        if (targets.Count == 0)
        {
            await _dialogs.ShowMessageAsync("Сменить сервер", "Среди выбранных нет личных клиент-серверных баз.");
            return;
        }

        var servers = targets
            .Select(t => t.InfoBase.Connection.Server ?? string.Empty)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var current = servers.Count == 1 ? servers[0] : string.Empty;
        var entered = await _dialogs.PromptAsync(
            "Сменить сервер",
            $"Кластер серверов 1С для выбранных баз ({targets.Count}):\nsrv1c или srv1c:1541",
            current);
        if (entered is null)
        {
            return;
        }

        var server = entered.Trim();
        if (server.Length == 0 || server.Contains(';', StringComparison.Ordinal) || server.Contains('"', StringComparison.Ordinal)
            || server.Any(char.IsControl))
        {
            await _dialogs.ShowMessageAsync("Сменить сервер", "Укажите сервер, например srv1c или srv1c:1541.");
            return;
        }

        if (targets.All(t => string.Equals(t.InfoBase.Connection.Server, server, StringComparison.OrdinalIgnoreCase)))
        {
            StatusText = "Сервер не изменился.";
            return;
        }

        var skipped = selected.Count - targets.Count;
        if (!await _dialogs.ConfirmAsync(
                "Сменить сервер",
                $"Сменить сервер на «{server}» у выбранных клиент-серверных баз: {targets.Count}?"
                + (skipped > 0 ? $"\nПропущено (файловые, веб или общие): {skipped}." : string.Empty),
                "Сменить"))
        {
            return;
        }

        await EditListAsync(
            document =>
            {
                foreach (var target in targets)
                {
                    PersonalListEditor.SetServer(document, EntryRef.Of(target.InfoBase), server);
                }
            },
            () => $"Сервер изменён у выбранных баз: {targets.Count}." + (skipped > 0 ? $" Пропущено: {skipped}." : string.Empty),
            CurrentSelectionKey);
    }

    /// <summary>Меню смены типа отладки доступно только в Windows.</summary>
    public bool IsDebuggerProfileEditingSupported => _debugProfiles.IsSupported;

    [RelayCommand]
    private Task ChangeSelectedDebuggerTypeAsync() => ChangeDebuggerTypeAsync(CheckedBases());

    [RelayCommand]
    private Task ChangeDebuggerTypeForBaseAsync(InfoBaseViewModel? target) =>
        target is null ? Task.CompletedTask : ChangeDebuggerTypeAsync([target]);

    private async Task ChangeDebuggerTypeAsync(List<InfoBaseViewModel> targets)
    {
        if (!IsDebuggerProfileEditingSupported || targets.Count == 0)
        {
            return;
        }

        var subject = targets.Count == 1
            ? $"базы «{targets[0].Name}»"
            : $"выбранных баз ({targets.Count})";
        var choice = await _dialogs.ChooseAsync(
            "Тип отладки 1С",
            $"Выберите тип отладки для {subject}.\nПеред изменением закройте конфигуратор 1С.",
            ["http", "tcp"]);
        if (choice is not (0 or 1))
        {
            return;
        }

        var target = choice == 0 ? "http" : "tcp";
        var (accepted, dryRun) = await _dialogs.ConfirmWithOptionAsync(
            "Тип отладки 1С",
            $"Установить тип отладки «{target}» для {subject}?\nПеред изменением закройте конфигуратор 1С.",
            "Применить",
            "Только показать изменения (dry-run)",
            false);
        if (!accepted)
        {
            return;
        }

        var changed = 0;
        var unchanged = 0;
        var previews = new List<string>();
        var errors = new List<string>();
        var backups = new List<string>();
        foreach (var item in targets.DistinctBy(t => t.InfoBase.IdentityKey))
        {
            var result = await _debugProfiles.UpdateAsync(item.InfoBase, target, dryRun);
            if (!result.Success)
            {
                errors.Add($"{item.Name}: {result.Error}");
                continue;
            }

            if (result.WouldChange)
            {
                if (dryRun)
                {
                    var oldValue = result.OldValue ?? "блок отладки пуст";
                    previews.Add($"{item.Name}: {oldValue} → {result.NewValue}");
                }
                else
                {
                    changed++;
                    if (result.BackupPath is { } backup)
                    {
                        backups.Add($"{item.Name}: {backup}");
                    }
                }
            }
            else
            {
                unchanged++;
            }
        }

        var totalChanged = dryRun ? previews.Count : changed;
        var summary = dryRun
            ? $"Предпросмотр (без записи): будет изменено {totalChanged}, уже установлено {unchanged}, ошибок {errors.Count}."
            : $"Изменено: {totalChanged}, уже установлено: {unchanged}, ошибок: {errors.Count}.";
        StatusText = summary;
        var lines = new List<string> { summary };
        if (dryRun && previews.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add("Будет изменено:");
            lines.AddRange(previews.Select(p => "  " + p));
        }

        if (!dryRun && backups.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add("Резервные копии:");
            if (backups.Count <= 5)
            {
                lines.AddRange(backups.Select(b => "  " + b));
            }
            else
            {
                lines.Add($"  {backups.Count} файлов рядом с профилями (1Cv8.pfl.bak.*).");
            }
        }

        if (errors.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add("Ошибки:");
            lines.AddRange(errors.Select(e => "  " + e));
        }

        await _dialogs.ShowMessageAsync(
            dryRun ? "Тип отладки 1С — предпросмотр" : "Тип отладки 1С",
            string.Join("\n", lines));
    }
}
