using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YetAnotherOneCLauncher.Core.Editing;
using YetAnotherOneCLauncher.Core.Model;
using YetAnotherOneCLauncher.Core.Parsing;
using YetAnotherOneCLauncher.Core.Settings;

namespace YetAnotherOneCLauncher.App.ViewModels;

/// <summary>
/// Карточка перехода по ссылке из строки поиска: распознанная база, флаг добавления в список,
/// название, группа, метки и запуск. Показывается только для ссылки, которой нет в списках.
/// </summary>
public sealed partial class LinkBaseViewModel : ObservableObject
{
    private readonly Func<IEnumerable<string>> _takenNames;
    private readonly Func<IEnumerable<string>> _folders;
    private readonly Func<IReadOnlyList<TagDefinition>> _tagCatalog;
    private readonly Func<GroupPickerViewModel, Task<bool>> _groupChooser;
    private readonly Func<string, Task<string?>> _groupNamePrompt;
    private readonly List<string> _tags = [];

    public LinkBaseViewModel(
        DetectedConnection detection,
        Func<IEnumerable<string>> takenNames,
        Func<IEnumerable<string>> folders,
        Func<IReadOnlyList<TagDefinition>> tagCatalog,
        Func<GroupPickerViewModel, Task<bool>> groupChooser,
        Func<string, Task<string?>> groupNamePrompt)
    {
        Detection = detection ?? throw new ArgumentNullException(nameof(detection));
        _takenNames = takenNames ?? throw new ArgumentNullException(nameof(takenNames));
        _folders = folders ?? throw new ArgumentNullException(nameof(folders));
        _tagCatalog = tagCatalog ?? throw new ArgumentNullException(nameof(tagCatalog));
        _groupChooser = groupChooser ?? throw new ArgumentNullException(nameof(groupChooser));
        _groupNamePrompt = groupNamePrompt ?? throw new ArgumentNullException(nameof(groupNamePrompt));

        Name = detection.SuggestedName.Length > 0 ? detection.SuggestedName : "База по ссылке";
        Folder = FolderPaths.Root;
    }

    /// <summary>Что удалось определить по строке поиска.</summary>
    public DetectedConnection Detection { get; }

    public bool IsFile => Detection.Kind == ConnectionKind.File;

    public bool IsServer => Detection.Kind == ConnectionKind.Server;

    public bool IsWeb => Detection.Kind == ConnectionKind.Web;

    public string KindTitle => Detection.Kind switch
    {
        ConnectionKind.File => "Файловая база",
        ConnectionKind.Server => "База на сервере 1С",
        ConnectionKind.Web => "Веб-база",
        _ => string.Empty,
    };

    /// <summary>Разобранный адрес базы: путь, «сервер\база» или адрес публикации.</summary>
    public string Address => Detection.Kind switch
    {
        ConnectionKind.File => Detection.FilePath,
        ConnectionKind.Server => $"{Detection.Server}\\{Detection.InfobaseName}",
        ConnectionKind.Web => Detection.WebUrl,
        _ => string.Empty,
    };

    /// <summary>Флаг «Добавить базу в список»; снят — запуск по ссылке без изменения списка.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial bool AddToList { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameTakenHint), nameof(IsNameTakenHintVisible))]
    public partial string Name { get; set; }

    /// <summary>Название занято другой базой — сохранить такую базу нельзя.</summary>
    public string NameTakenHint => IsNameTaken
        ? $"База «{Name.Trim()}» уже есть в списке — укажите другое название."
        : string.Empty;

    public bool IsNameTakenHintVisible => NameTakenHint.Length > 0;

    private bool IsNameTaken =>
        Name.Trim() is { Length: > 0 } name
        && _takenNames().Any(existing => PersonalListEditor.NameComparer.Equals(existing.Trim(), name));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FolderText), nameof(FolderPathTip), nameof(HasGroup))]
    [NotifyCanExecuteChangedFor(nameof(ClearGroupCommand))]
    public partial string Folder { get; set; }

    /// <summary>Группа для показа в поле: только своя («Отчёты») или «Не выбрана».</summary>
    public string FolderText =>
        FolderPaths.Split(Folder) is { Length: > 0 } segments ? segments[^1] : GroupPickerViewModel.NoGroupText;

    /// <summary>Полный путь вложенной группы — подсказка к полю; иначе <c>null</c>.</summary>
    public string? FolderPathTip => FolderPaths.Split(Folder) is { Length: > 1 } segments ? string.Join(" / ", segments) : null;

    public bool HasGroup => FolderPaths.Normalize(Folder) != FolderPaths.Root;

    [RelayCommand(CanExecute = nameof(HasGroup))]
    private void ClearGroup()
    {
        Folder = FolderPaths.Root;
        ClearError();
    }

    [RelayCommand]
    private async Task ChooseGroupAsync()
    {
        var picker = new GroupPickerViewModel(_folders(), Folder, _groupNamePrompt);
        if (await _groupChooser(picker))
        {
            Folder = picker.SelectedPath;
            ClearError();
        }
    }

    /// <summary>Ошибка проверки карточки — показывается в карточке.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string Error { get; set; } = string.Empty;

    public bool HasError => Error.Length > 0;

    private void ClearError() => Error = string.Empty;

    public IReadOnlyList<string> Tags => _tags;

    /// <summary>Плашки меток: цвет — из каталога, новая метка — серая.</summary>
    public IReadOnlyList<TagChipViewModel> TagChips =>
    [
        .. _tags.Select(name => new TagChipViewModel(
            _tagCatalog().FirstOrDefault(t => TagNames.Same(t.Name, name)) ?? new TagDefinition { Name = name, Color = TagColor.Gray })),
    ];

    public bool HasTags => _tags.Count > 0;

    /// <summary>«+ Добавить»: имеющиеся метки и ввод новой.</summary>
    public TagPickerViewModel TagPicker => field ??= new TagPickerViewModel(_tagCatalog, () => _tags, AddTag);

    [RelayCommand]
    private void RemoveTag(string? name)
    {
        if (name is not null && _tags.RemoveAll(t => TagNames.Same(t, name)) > 0)
        {
            OnTagsChanged();
        }
    }

    private void AddTag(string name)
    {
        if (TagNames.Normalize(name) is { } tag && !_tags.Contains(tag, TagNames.Comparer))
        {
            _tags.Add(tag);
            OnTagsChanged();
        }
    }

    private void OnTagsChanged()
    {
        OnPropertyChanged(nameof(Tags));
        OnPropertyChanged(nameof(TagChips));
        OnPropertyChanged(nameof(HasTags));
    }

    partial void OnNameChanged(string value) => ClearError();

    partial void OnAddToListChanged(bool value) => ClearError();

    partial void OnFolderChanged(string value) => ClearError();

    /// <summary>Проверить данные формы перед добавлением в список; ошибка остаётся в <see cref="Error"/>.</summary>
    public bool Validate()
    {
        if (!AddToList)
        {
            ClearError();
            return true;
        }

        var errors = BuildDraft().Validate().ToList();
        if (Name.Trim().Length > 0 && IsNameTaken)
        {
            errors.Insert(0, $"В списке уже есть база «{Name.Trim()}». Укажите другое название.");
        }

        Error = string.Join(Environment.NewLine, errors);
        return !HasError;
    }

    /// <summary>Данные новой базы для личного списка.</summary>
    public InfoBaseDraft BuildDraft()
    {
        return new InfoBaseDraft
        {
            Name = Name.Trim(),
            Kind = Detection.Kind,
            FilePath = Detection.FilePath,
            Server = Detection.Server,
            InfobaseName = Detection.InfobaseName,
            WebUrl = Detection.WebUrl,
            FolderPath = FolderPaths.Normalize(Folder),
            // Дополнительные ключи вставленной строки подключения (например, wsn) сохраняются.
            OriginalConnection = Detection.BuildConnection() is { } connection
                ? ConnectionString.Parse(connection.ToString())
                : null,
        };
    }

    /// <summary>Временная база для запуска по ссылке без добавления в список.</summary>
    public InfoBase BuildTransientInfoBase()
    {
        var draft = BuildDraft();
        var section = new V8iSection(draft.Name.Length > 0 ? draft.Name : "База по ссылке");
        section.Set(V8iKeys.Connect, draft.BuildConnection().ToString());
        return new InfoBase(section, new ListSource(ListSourceKind.Personal, string.Empty));
    }
}
