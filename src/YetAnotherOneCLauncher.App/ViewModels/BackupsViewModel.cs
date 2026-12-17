using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YetAnotherOneCLauncher.App.Services;
using YetAnotherOneCLauncher.Core.Backup;
using YetAnotherOneCLauncher.Core.IO;
using YetAnotherOneCLauncher.Core.Parsing;
using YetAnotherOneCLauncher.Core.Settings;
using YetAnotherOneCLauncher.Platform.Abstractions;

namespace YetAnotherOneCLauncher.App.ViewModels;

/// <summary>Строка списка резервных копий на вкладке «Данные».</summary>
public sealed record BackupItemViewModel(string Path, string When, string SizeText, string What, string FileName);

/// <summary>Резервные копии: создание, список последних, восстановление и автоматические копии.</summary>
public sealed partial class BackupsViewModel : ObservableObject
{
    private const string BackupExtension = "zip";
    private const string BackupFolder = "settings-backups";
    private const int DefaultKeep = 10;

    private readonly IPlatformPaths? _paths;
    private readonly UserSettingsService _settings;
    private readonly IDialogService _dialogs;
    private readonly IFileDialogService _files;
    private readonly IProcessLauncher _processLauncher;
    private bool _includePersonalList = true;
    private bool _includeAdminIcons = true;
    private bool _beforeRestore = true;
    private bool _weekly;
    private int _keepCount = DefaultKeep;
    private string? _statusText;

    public BackupsViewModel(
        IPlatformPaths? paths,
        UserSettingsService settings,
        IDialogService dialogs,
        IFileDialogService files,
        IProcessLauncher processLauncher)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(processLauncher);
        _paths = paths;
        _settings = settings;
        _dialogs = dialogs;
        _files = files;
        _processLauncher = processLauncher;
        _beforeRestore = settings.Settings.Backups.BeforeRestore;
        _weekly = settings.Settings.Backups.Weekly;
        _keepCount = Math.Clamp(settings.Settings.Backups.Keep, 1, 50);
        Refresh();
    }

    /// <summary>Последние копии из папки «settings-backups», новые сверху.</summary>
    public ObservableCollection<BackupItemViewModel> Items { get; } = [];

    public bool HasItems => Items.Count > 0;

    public bool IsEmpty => !HasItems;

    public string Header => Items.Count == 0 ? "Последние копии" : $"Последние копии · {Items.Count}";

    public string? DirectoryPath => _paths is null ? null : Path.Combine(_paths.AppDataDirectory, BackupFolder);

    public bool IncludePersonalList
    {
        get => _includePersonalList;
        set => SetProperty(ref _includePersonalList, value);
    }

    public bool IncludeAdminIcons
    {
        get => _includeAdminIcons;
        set => SetProperty(ref _includeAdminIcons, value);
    }

    public bool BeforeRestore
    {
        get => _beforeRestore;
        set
        {
            if (!SetProperty(ref _beforeRestore, value))
            {
                return;
            }

            _settings.Settings.Backups.BeforeRestore = value;
            _settings.RequestSave();
        }
    }

    public bool Weekly
    {
        get => _weekly;
        set
        {
            if (!SetProperty(ref _weekly, value))
            {
                return;
            }

            _settings.Settings.Backups.Weekly = value;
            _settings.RequestSave();
        }
    }

    public IReadOnlyList<int> KeepChoices { get; } = [5, 10, 20, 50];

    public int KeepCount
    {
        get => _keepCount;
        set
        {
            var clamped = Math.Clamp(value, 1, 50);
            if (!SetProperty(ref _keepCount, clamped))
            {
                return;
            }

            _settings.Settings.Backups.Keep = clamped;
            _settings.RequestSave();
            Prune();
            Refresh();
        }
    }

    public string? StatusText
    {
        get => _statusText;
        set
        {
            if (SetProperty(ref _statusText, value))
            {
                OnPropertyChanged(nameof(HasStatus));
            }
        }
    }

    public bool HasStatus => !string.IsNullOrWhiteSpace(StatusText);

    /// <summary>Перечитать список копий из папки.</summary>
    public void Refresh()
    {
        Items.Clear();
        var directory = DirectoryPath;
        if (directory is not null && Directory.Exists(directory))
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(directory, "*." + BackupExtension)
                             .OrderByDescending(File.GetLastWriteTimeUtc))
                {
                    try
                    {
                        var bytes = File.ReadAllBytes(file);
                        var read = SettingsBackup.Read(bytes);
                        if (read.Ok)
                        {
                            Items.Add(CreateItem(file, read.Payload!));
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Файл исчез или не читается — пропускаем.
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Папка недоступна — список будет пустым.
            }
        }

        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(Header));
    }

    /// <summary>Создать копию в папке «settings-backups» с выбранным составом.</summary>
    [RelayCommand]
    private async Task CreateBackupAsync()
    {
        if (_paths is null)
        {
            return;
        }

        try
        {
            await _settings.FlushAsync().ConfigureAwait(true);
            var archive = await BuildArchiveAsync(IncludePersonalList, IncludeAdminIcons, "вручную").ConfigureAwait(true);
            var directory = DirectoryPath!;
            Directory.CreateDirectory(directory);
            var path = UniquePath(directory, "yaocl-backup", DateTime.Now);
            await AtomicFileWriter.WriteAllBytesAsync(path, archive).ConfigureAwait(true);
            Prune();
            Refresh();
            StatusText = "Копия создана: " + Path.GetFileName(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            await _dialogs.ShowMessageAsync("Резервная копия", "Не удалось создать копию: " + ex.Message).ConfigureAwait(true);
        }
    }

    /// <summary>Восстановить из выбранной строки списка.</summary>
    [RelayCommand]
    private async Task RestoreItemAsync(BackupItemViewModel? item)
    {
        if (item is null || _paths is null)
        {
            return;
        }

        var bytes = await ReadArchiveFileAsync(item.Path).ConfigureAwait(true);
        if (bytes is not null)
        {
            await RestoreArchiveAsync(bytes).ConfigureAwait(true);
        }
    }

    /// <summary>Восстановить из произвольного файла.</summary>
    [RelayCommand]
    private async Task RestoreFileAsync()
    {
        if (_paths is null)
        {
            return;
        }

        var path = await _files
            .OpenFileAsync("Восстановить из копии", "Резервная копия", ["*.yaocl-backup.zip", "*.zip"])
            .ConfigureAwait(true);
        if (path is null)
        {
            return;
        }

        var bytes = await ReadArchiveFileAsync(path).ConfigureAwait(true);
        if (bytes is not null)
        {
            await RestoreArchiveAsync(bytes).ConfigureAwait(true);
        }
    }

    /// <summary>Открыть папку с копиями в проводнике.</summary>
    [RelayCommand]
    private async Task OpenFolderAsync()
    {
        if (_paths is null)
        {
            return;
        }

        try
        {
            var directory = DirectoryPath!;
            Directory.CreateDirectory(directory);
            _processLauncher.OpenFolder(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or LaunchFailedException)
        {
            await _dialogs.ShowMessageAsync("Резервные копии", "Не удалось открыть папку: " + ex.Message).ConfigureAwait(true);
        }
    }

    /// <summary>Создать еженедельную копию, если она включена и прошла неделя.</summary>
    public async Task EnsureWeeklyAsync()
    {
        if (_paths is null || !Weekly)
        {
            return;
        }

        try
        {
            var directory = DirectoryPath!;
            Directory.CreateDirectory(directory);
            var latest = Directory.EnumerateFiles(directory, "weekly-*." + BackupExtension)
                .Select(File.GetLastWriteTimeUtc)
                .DefaultIfEmpty(DateTime.MinValue)
                .Max();
            if (DateTime.UtcNow - latest < TimeSpan.FromDays(7))
            {
                return;
            }

            await _settings.FlushAsync().ConfigureAwait(true);
            var archive = await BuildArchiveAsync(true, true, "еженедельно").ConfigureAwait(true);
            var path = UniquePath(directory, "weekly", DateTime.Now);
            await AtomicFileWriter.WriteAllBytesAsync(path, archive).ConfigureAwait(true);
            Prune();
            Refresh();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Автоматическая копия не должна мешать запуску лаунчера.
        }
    }

    private async Task RestoreArchiveAsync(byte[] archiveBytes)
    {
        if (_paths is null)
        {
            return;
        }

        var read = SettingsBackup.Read(archiveBytes);
        if (!read.Ok)
        {
            await _dialogs.ShowMessageAsync("Восстановление", read.Error!).ConfigureAwait(true);
            return;
        }

        var payload = read.Payload!;
        if (!await _dialogs
                .ConfirmAsync("Восстановление", $"{Describe(payload)} Заменить текущие настройки?", "Восстановить")
                .ConfigureAwait(true))
        {
            return;
        }

        await _settings.FlushAsync().ConfigureAwait(true);
        try
        {
            var directory = DirectoryPath!;
            Directory.CreateDirectory(directory);
            if (BeforeRestore)
            {
                var current = await BuildArchiveAsync(true, true, "перед восстановлением").ConfigureAwait(true);
                var autoPath = UniquePath(directory, "auto-before-restore", DateTime.Now);
                await AtomicFileWriter.WriteAllBytesAsync(autoPath, current).ConfigureAwait(true);
            }

            // Сначала список и значки, настройки — последними: это «точка фиксации».
            if (payload.PersonalList is not null)
            {
                await AtomicFileWriter.WriteAllBytesAsync(_paths.PersonalInfoBaseListPath, payload.PersonalList).ConfigureAwait(true);
            }

            if (payload.AdminToolIcons.Count > 0)
            {
                var iconsDirectory = Path.Combine(_paths.AppDataDirectory, "tool-icons");
                Directory.CreateDirectory(iconsDirectory);
                foreach (var (name, bytes) in payload.AdminToolIcons)
                {
                    await AtomicFileWriter.WriteAllBytesAsync(Path.Combine(iconsDirectory, name), bytes).ConfigureAwait(true);
                }
            }

            var settingsPath = Path.Combine(_paths.AppDataDirectory, SettingsStore.FileName);
            await AtomicFileWriter.WriteAllBytesAsync(settingsPath, payload.SettingsJson).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            await _dialogs.ShowMessageAsync("Восстановление", "Не удалось записать копию: " + ex.Message).ConfigureAwait(true);
            return;
        }

        // Настройки в памяти — прежние; без этого выход перезапишет восстановленный файл.
        _settings.SuppressSaves();
        StatusText = "Настройки восстановлены. Перезапустите лаунчер.";
        Prune();
        Refresh();
        await _dialogs
            .ShowMessageAsync("Восстановление", "Настройки и список восстановлены. Закройте и откройте лаунчер, чтобы применить их полностью.")
            .ConfigureAwait(true);
    }

    private async Task<byte[]?> ReadArchiveFileAsync(string path)
    {
        try
        {
            if (new FileInfo(path).Length > SettingsBackup.MaxArchiveBytes)
            {
                await _dialogs.ShowMessageAsync("Восстановление", "Файл копии слишком большой.").ConfigureAwait(true);
                return null;
            }

            return await File.ReadAllBytesAsync(path).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowMessageAsync("Восстановление", "Не удалось прочитать файл: " + ex.Message).ConfigureAwait(true);
            return null;
        }
    }

    private async Task<byte[]> BuildArchiveAsync(bool includeList, bool includeIcons, string note)
    {
        var paths = _paths!;
        var list = includeList ? await ReadPersonalListAsync(paths.PersonalInfoBaseListPath).ConfigureAwait(true) : null;
        var icons = includeIcons
            ? ReadAdminToolIcons(paths.AppDataDirectory, _settings.Settings.AdminTools)
            : new Dictionary<string, byte[]>();
        return SettingsBackup.Create(
            SettingsStore.Serialize(_settings.Settings),
            list,
            icons,
            typeof(BackupsViewModel).Assembly.GetName().Version?.ToString(),
            DateTimeOffset.Now,
            note);
    }

    private void Prune()
    {
        var directory = DirectoryPath;
        if (directory is null || !Directory.Exists(directory))
        {
            return;
        }

        try
        {
            foreach (var old in Directory.EnumerateFiles(directory, "*." + BackupExtension)
                         .OrderByDescending(File.GetLastWriteTimeUtc)
                         .Skip(Math.Max(1, KeepCount)))
            {
                File.Delete(old);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Старые копии уберутся в следующий раз.
        }
    }

    private static BackupItemViewModel CreateItem(string path, BackupPayload payload)
    {
        var manifest = payload.Manifest;
        var parts = new List<string> { "настройки" };
        if (payload.PersonalList is not null)
        {
            var count = CountBases(payload.PersonalList);
            parts.Add(count is { } n ? $"список ({n} {Plural(n, "база", "базы", "баз")})" : "список");
        }

        if (payload.AdminToolIcons.Count > 0)
        {
            var n = payload.AdminToolIcons.Count;
            parts.Add($"{n} {Plural(n, "значок", "значка", "значков")}");
        }

        var what = string.Join(" · ", parts);
        if (!string.IsNullOrWhiteSpace(manifest.Note))
        {
            what += $" ({manifest.Note})";
        }

        return new BackupItemViewModel(
            path,
            manifest.CreatedAt.ToLocalTime().ToString("dd.MM.yyyy, HH:mm", CultureInfo.InvariantCulture),
            FormatSize(new FileInfo(path).Length),
            what,
            Path.GetFileName(path));
    }

    private static int? CountBases(byte[] list)
    {
        try
        {
            return V8iDocument.Parse(list).Sections.Count(s => s.Get("Connect") is not null);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string FormatSize(long bytes) => bytes < 1024
        ? $"{bytes} Б"
        : $"{bytes / 1024.0:0.#} КБ";

    private static string Plural(int n, string one, string few, string many)
    {
        var mod10 = n % 10;
        var mod100 = n % 100;
        if (mod10 == 1 && mod100 != 11)
        {
            return one;
        }

        return mod10 is >= 2 and <= 4 && mod100 is (< 12 or > 14) ? few : many;
    }

    private static string UniquePath(string directory, string prefix, DateTime when)
    {
        var baseName = $"{prefix}-{when:yyyy-MM-dd_HH-mm-ss}";
        var path = Path.Combine(directory, baseName + "." + BackupExtension);
        var index = 2;
        while (File.Exists(path))
        {
            path = Path.Combine(directory, $"{baseName}-{index++}." + BackupExtension);
        }

        return path;
    }

    private static async Task<byte[]?> ReadPersonalListAsync(string path) =>
        File.Exists(path) ? await File.ReadAllBytesAsync(path).ConfigureAwait(false) : null;

    private static Dictionary<string, byte[]> ReadAdminToolIcons(string appDataDirectory, IEnumerable<AdminTool> tools)
    {
        var directory = Path.Combine(appDataDirectory, "tool-icons");
        var icons = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var tool in tools)
        {
            var name = AdminToolIcon.FileName(tool.Icon);
            if (name is null || icons.ContainsKey(name))
            {
                continue;
            }

            var file = Path.Combine(directory, name);
            if (!File.Exists(file))
            {
                continue;
            }

            try
            {
                icons[name] = File.ReadAllBytes(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Значок не прочитался — копия обойдётся без него.
            }
        }

        return icons;
    }

    private static string Describe(BackupPayload payload)
    {
        var manifest = payload.Manifest;
        var parts = new List<string> { $"Копия от {manifest.CreatedAt.LocalDateTime:dd.MM.yyyy HH:mm}" };
        if (!string.IsNullOrWhiteSpace(manifest.AppVersion))
        {
            parts.Add($"версия {manifest.AppVersion}");
        }

        if (payload.PersonalList is not null)
        {
            parts.Add("личный список баз");
        }

        if (payload.AdminToolIcons.Count > 0)
        {
            parts.Add($"значков инструментов: {payload.AdminToolIcons.Count}");
        }

        if (!string.IsNullOrWhiteSpace(manifest.Note))
        {
            parts.Add(manifest.Note);
        }

        return string.Join(" · ", parts) + ".";
    }
}
