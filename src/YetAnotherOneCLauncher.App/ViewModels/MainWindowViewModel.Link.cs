using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YetAnotherOneCLauncher.Core.Editing;
using YetAnotherOneCLauncher.Core.Launching;
using YetAnotherOneCLauncher.Core.Model;
using YetAnotherOneCLauncher.Core.Parsing;
using YetAnotherOneCLauncher.Core.Settings;

namespace YetAnotherOneCLauncher.App.ViewModels;

/// <summary>
/// Переход по ссылке из строки поиска: распознанная ссылка либо фильтрует список (база уже есть),
/// либо показывает карточку новой базы; текст, не похожий на ссылку, ищется как обычно.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private string? _linkKey;
    private List<InfoBaseViewModel> _linkMatches = [];

    /// <summary>В поиске распознана ссылка, которой нет в списках: вместо списка показывается карточка.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTree), nameof(ShowList), nameof(EmptyListText), nameof(CanEditList),
        nameof(CanSwitchTreeView), nameof(IsTreeViewActive), nameof(IsListViewActive), nameof(CanLaunchLink))]
    [NotifyCanExecuteChangedFor(
        nameof(AddBaseCommand), nameof(AddFolderCommand), nameof(ImportCommand),
        nameof(LaunchEnterpriseCommand), nameof(LaunchDesignerCommand),
        nameof(LaunchLinkEnterpriseCommand), nameof(LaunchLinkDesignerCommand))]
    public partial bool ShowLinkCard { get; private set; }

    /// <summary>Данные карточки для распознанной ссылки; при скрытой карточке — пустая заготовка.</summary>
    [ObservableProperty]
    public partial LinkBaseViewModel Link { get; private set; }

    public bool CanLaunchLink => ShowLinkCard && !IsLaunching && Link is not null;

    [RelayCommand(CanExecute = nameof(CanLaunchLink))]
    private Task LaunchLinkEnterpriseAsync() => LaunchLinkAsync(LaunchMode.Enterprise);

    [RelayCommand(CanExecute = nameof(CanLaunchLink))]
    private Task LaunchLinkDesignerAsync() => LaunchLinkAsync(LaunchMode.Designer);

    private async Task LaunchLinkAsync(LaunchMode mode)
    {
        if (!ShowLinkCard || IsLaunching)
        {
            return;
        }

        var link = Link;
        if (!link.AddToList)
        {
            // Без флага база запускается по ссылке, список не меняется.
            await LaunchAsync(new InfoBaseViewModel(link.BuildTransientInfoBase(), _settings.UserData), mode);
            return;
        }

        if (!link.Validate())
        {
            return;
        }

        var draft = link.BuildDraft();
        string? key = null;
        if (!await EditListAsync(
                document => key = SelectionKeyOf(PersonalListEditor.AddBase(document, draft)),
                $"База «{draft.Name}» добавлена.",
                () => key))
        {
            return;
        }

        var target = _bases.FirstOrDefault(b => key is not null && b.InfoBase.IdentityKey == key);
        if (target is null)
        {
            return;
        }

        if (link.Tags.Count > 0)
        {
            _settings.UserData.SetTags(target.InfoBase, link.Tags);
            target.RefreshTags();
            AfterTagsChanged();
        }

        await LaunchAsync(target, mode);
    }

    /// <summary>Пересчитать распознанную ссылку и совпадение с базами перед перестройкой списка.</summary>
    private void UpdateLinkState()
    {
        var detected = ConnectionStringDetector.Detect(SearchText);
        if (!detected.IsRecognized || detected.IsIncomplete || detected.BuildConnection() is not { } connection)
        {
            _linkKey = null;
            _linkMatches = [];
            ShowLinkCard = false;
            return;
        }

        var key = connection.ToNormalizedKey();
        _linkMatches =
        [
            .. _bases.Where(b => string.Equals(b.InfoBase.Connection.ToNormalizedKey(), key, StringComparison.Ordinal)),
        ];
        if (_linkMatches.Count > 0)
        {
            // База уже есть в списке — обычный фильтр по ней, без отдельной карточки.
            ShowLinkCard = false;
            return;
        }

        if (!string.Equals(_linkKey, key, StringComparison.Ordinal))
        {
            _linkKey = key;
            Link = CreateLinkModel(detected);
        }

        ShowLinkCard = true;
    }

    private LinkBaseViewModel CreateLinkModel(DetectedConnection detection) => new(
        detection,
        () => _bases.Select(b => b.Name),
        AllFolderPaths,
        () => _settings.UserData.TagCatalog(),
        _dialogs.ChooseGroupAsync,
        parent => _dialogs.PromptAsync(
            "Новая группа",
            parent == FolderPaths.Root ? "Имя группы:" : $"Имя группы внутри «{parent.TrimStart('/')}»:",
            string.Empty));
}
