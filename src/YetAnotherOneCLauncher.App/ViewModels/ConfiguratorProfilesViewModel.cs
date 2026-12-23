using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YetAnotherOneCLauncher.App.Services;
using YetAnotherOneCLauncher.Core.Profiles;
using YetAnotherOneCLauncher.Platform.Abstractions;

namespace YetAnotherOneCLauncher.App.ViewModels;

/// <summary>
/// Вкладка «Профили 1С»: снимок общих пользовательских настроек конфигуратора
/// (<c>1cv8.pfl</c>, <c>1cv8cmn.pfl</c> и подключённые шаблоны текста) в один ZIP-архив,
/// обновление снимка из текущих настроек и применение снимка к текущему окружению.
/// </summary>
public sealed partial class ConfiguratorProfilesViewModel : ObservableObject
{
    private const string Title = "Профиль конфигуратора";

    private readonly IPlatformPaths? _paths;
    private readonly ICacheUsageProbe? _cacheUsage;
    private readonly IDialogService _dialogs;
    private readonly IFileDialogService _files;
    private readonly IProcessLauncher _processLauncher;
    private string? _statusText;

    public ConfiguratorProfilesViewModel(
        IPlatformPaths? paths,
        ICacheUsageProbe? cacheUsage,
        IDialogService dialogs,
        IFileDialogService files,
        IProcessLauncher processLauncher)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(processLauncher);
        _paths = paths;
        _cacheUsage = cacheUsage;
        _dialogs = dialogs;
        _files = files;
        _processLauncher = processLauncher;
    }

    public bool IsAvailable => _paths is not null;

    public string BackupsDirectory => _paths is null
        ? string.Empty
        : Path.Combine(_paths.AppDataDirectory, "configurator-profile-backups");

    public string? StatusText
    {
        get => _statusText;
        private set
        {
            if (SetProperty(ref _statusText, value))
            {
                OnPropertyChanged(nameof(HasStatus));
            }
        }
    }

    public bool HasStatus => !string.IsNullOrWhiteSpace(StatusText);

    /// <summary>Сохранить текущие общие профили конфигуратора в ZIP-архив.</summary>
    [RelayCommand]
    private async Task SaveCurrentAsync()
    {
        if (_paths is null)
        {
            return;
        }

        var file = await _files.SaveFileAsync(
            "Сохранить профиль конфигуратора 1С",
            ConfiguratorProfileStore.DefaultArchiveFileName,
            "Архив профиля конфигуратора 1С",
            "zip").ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(file))
        {
            return;
        }

        var existing = ConfiguratorProfileStore.IsSnapshot(file);
        if (existing)
        {
            var read = ConfiguratorProfileStore.Read(file);
            var existingName = read.Manifest?.Name ?? SnapshotName(file);
            if (!await _dialogs.ConfirmAsync(
                    Title,
                    $"В файле уже есть сохранённый профиль «{existingName}». Перезаписать его текущими настройками конфигуратора? Прежняя версия сохранится рядом отдельным файлом.",
                    "Перезаписать").ConfigureAwait(true))
            {
                return;
            }
        }

        if (!await ConfirmContinueWithRunningProcessesAsync("сохранение профиля").ConfigureAwait(true))
        {
            return;
        }

        var result = await ConfiguratorProfileStore
            .SaveAsync(
                _paths.ConfiguratorProfilesDirectory,
                file,
                overwriteExisting: File.Exists(file),
                appVersion: AppVersion)
            .ConfigureAwait(true);
        await CompleteSaveAsync(result, "сохранён", "обновлён").ConfigureAwait(true);
    }

    /// <summary>Перезаписать ранее сохранённый профиль текущими настройками конфигуратора.</summary>
    [RelayCommand]
    private async Task UpdateSavedAsync()
    {
        if (_paths is null)
        {
            return;
        }

        var file = await _files.OpenFileAsync(
            "Выберите сохранённый профиль конфигуратора 1С для обновления",
            "Архив профиля конфигуратора 1С",
            ["*.zip"]).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(file))
        {
            return;
        }

        if (!ConfiguratorProfileStore.IsSnapshot(file))
        {
            await ShowErrorAsync("В выбранном файле нет сохранённого профиля конфигуратора 1С (нужен архив .zip).").ConfigureAwait(true);
            return;
        }

        var read = ConfiguratorProfileStore.Read(file);
        var profileName = read.Manifest?.Name ?? SnapshotName(file);
        if (!await _dialogs.ConfirmAsync(
                Title,
                $"Перезаписать сохранённый профиль «{profileName}» текущими настройками конфигуратора 1С?",
                "Перезаписать").ConfigureAwait(true))
        {
            return;
        }

        if (!await ConfirmContinueWithRunningProcessesAsync("обновление сохранённого профиля").ConfigureAwait(true))
        {
            return;
        }

        var result = await ConfiguratorProfileStore
            .SaveAsync(
                _paths.ConfiguratorProfilesDirectory,
                file,
                overwriteExisting: true,
                appVersion: AppVersion)
            .ConfigureAwait(true);
        await CompleteSaveAsync(result, "сохранён", "обновлён").ConfigureAwait(true);
    }

    /// <summary>Применить сохранённый профиль к текущему окружению с резервной копией текущих файлов.</summary>
    [RelayCommand]
    private async Task ApplySavedAsync()
    {
        if (_paths is null || !await EnsurePlatformClosedAsync("применения профиля").ConfigureAwait(true))
        {
            return;
        }

        var file = await _files.OpenFileAsync(
            "Выберите сохранённый профиль конфигуратора 1С для применения",
            "Архив профиля конфигуратора 1С",
            ["*.zip"]).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(file))
        {
            return;
        }

        await ApplySnapshotAsync(file).ConfigureAwait(true);
    }

    /// <summary>Применить снимок старого формата (каталог с manifest.json) — только восстановление.</summary>
    [RelayCommand]
    private async Task ApplyLegacySavedAsync()
    {
        if (_paths is null || !await EnsurePlatformClosedAsync("применения профиля").ConfigureAwait(true))
        {
            return;
        }

        var folder = await _files.PickFolderAsync("Выберите старый каталог сохранённого профиля конфигуратора 1С").ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        await ApplySnapshotAsync(folder).ConfigureAwait(true);
    }

    private async Task ApplySnapshotAsync(string snapshotPath)
    {
        if (_paths is null)
        {
            return;
        }

        var read = ConfiguratorProfileStore.Read(snapshotPath);
        if (!read.Ok)
        {
            await ShowErrorAsync(read.Error!).ConfigureAwait(true);
            return;
        }

        var manifest = read.Manifest!;
        var parts = new List<string>
        {
            $"Профиль «{manifest.Name}» от {manifest.UpdatedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)}",
            "Файлы: " + string.Join(", ", manifest.Files.Select(f => f.Name)),
        };
        if (manifest.Templates.Count > 0)
        {
            parts.Add($"шаблонов текста: {manifest.Templates.Count.ToString(CultureInfo.InvariantCulture)}");
        }

        var question = string.Join(" · ", parts)
            + ".\nЗаменить текущие общие настройки конфигуратора 1С сохранёнными?"
            + "\nПеред изменением закройте все окна 1С. Текущие файлы профилей будут сохранены в резервную копию.";
        if (!await _dialogs.ConfirmAsync(Title, question, "Применить").ConfigureAwait(true))
        {
            return;
        }

        var result = await ConfiguratorProfileStore
            .ApplyAsync(snapshotPath, _paths.ConfiguratorProfilesDirectory, UniqueBackupDirectory())
            .ConfigureAwait(true);
        if (!result.Success)
        {
            await ShowErrorAsync(result.Error!).ConfigureAwait(true);
            return;
        }

        var lines = new List<string>
        {
            $"Профиль «{result.Manifest?.Name ?? manifest.Name}» применён. Откройте конфигуратор заново, чтобы настройки вступили в силу.",
        };
        if (result.AppliedTemplates.Count > 0)
        {
            lines.Add($"Файлов шаблонов текста: {result.AppliedTemplates.Count.ToString(CultureInfo.InvariantCulture)}.");
        }

        lines.Add(result.BackupPath is null
            ? "Прежних файлов общих профилей не было — резервная копия не понадобилась."
            : "Резервная копия прежних настроек: " + result.BackupPath);
        var message = string.Join("\n", lines);
        StatusText = message;
        await _dialogs.ShowMessageAsync(Title, message).ConfigureAwait(true);
    }

    /// <summary>Открыть папку автоматических резервных копий профилей конфигуратора.</summary>
    [RelayCommand]
    private async Task OpenBackupsFolderAsync()
    {
        if (_paths is null)
        {
            return;
        }

        try
        {
            var directory = BackupsDirectory;
            Directory.CreateDirectory(directory);
            _processLauncher.OpenFolder(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or LaunchFailedException)
        {
            await ShowErrorAsync("Не удалось открыть папку резервных копий: " + ex.Message).ConfigureAwait(true);
        }
    }

    private async Task CompleteSaveAsync(
        ConfiguratorProfileSaveResult result,
        string createdVerb,
        string updatedVerb)
    {
        if (!result.Success)
        {
            await ShowErrorAsync(result.Error!).ConfigureAwait(true);
            return;
        }

        var verb = result.Overwritten ? updatedVerb : createdVerb;
        var message = $"Профиль «{result.Manifest?.Name}» {verb}: {result.SnapshotPath}";
        if (result.PreviousVersionPath is not null)
        {
            message += "\nПрежняя версия профиля: " + result.PreviousVersionPath;
        }

        if (result.HasWarnings)
        {
            message += "\n\n" + string.Join("\n", result.Warnings);
        }

        StatusText = message;
        await _dialogs.ShowMessageAsync(Title, message).ConfigureAwait(true);
    }

    private async Task<bool> EnsurePlatformClosedAsync(string action)
    {
        var running = _cacheUsage?.CurrentUserPlatformProcesses() ?? [];
        if (running.Count == 0)
        {
            return true;
        }

        var processes = string.Join(", ", running.Select(p => p.ToString()));
        var message = $"Закройте все окна 1С перед {action}: найдены запущенные процессы ({processes})."
            + "\nПрименение сохранённого профиля при открытом конфигураторе невозможно: профили записываются при его штатном завершении.";
        StatusText = message;
        await _dialogs.ShowMessageAsync(Title, message).ConfigureAwait(true);
        return false;
    }

    /// <summary>
    /// Перед сохранением открытые окна 1С не запрещены: предупреждаем, что профили могут быть неполными,
    /// и продолжаем только по явному согласию пользователя.
    /// </summary>
    private async Task<bool> ConfirmContinueWithRunningProcessesAsync(string action)
    {
        var running = _cacheUsage?.CurrentUserPlatformProcesses() ?? [];
        if (running.Count == 0)
        {
            return true;
        }

        var processes = string.Join(", ", running.Select(p => p.ToString()));
        var message = $"Обнаружены запущенные окна 1С: {processes}."
            + "\nКонфигуратор записывает профили при штатном завершении, поэтому сохранённые настройки могут не содержать последних изменений."
            + $"\n\nПродолжить {action}?";
        return await _dialogs.ConfirmAsync(Title, message, "Продолжить").ConfigureAwait(true);
    }

    private async Task ShowErrorAsync(string message)
    {
        StatusText = message;
        await _dialogs.ShowMessageAsync(Title, message).ConfigureAwait(true);
    }

    private string UniqueBackupDirectory()
    {
        var root = BackupsDirectory;
        var stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
        var path = Path.Combine(root, stamp);
        var index = 2;
        while (Directory.Exists(path) || File.Exists(path))
        {
            path = Path.Combine(root, $"{stamp}-{index++}");
        }

        return path;
    }

    private static string SnapshotName(string path)
    {
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = File.Exists(path)
            ? Path.GetFileNameWithoutExtension(trimmed)
            : Path.GetFileName(trimmed);
        return string.IsNullOrWhiteSpace(name) ? "Профиль конфигуратора" : name;
    }

    private static string? AppVersion => typeof(ConfiguratorProfilesViewModel).Assembly.GetName().Version?.ToString();
}
