using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YetAnotherOneCLauncher.Core.Formatting;

namespace YetAnotherOneCLauncher.App.ViewModels;

/// <summary>Карточка ошибки запуска и отметка обновления каталога.</summary>
public sealed partial class MainWindowViewModel
{
    private DateTimeOffset? _catalogUpdatedAt;

    [ObservableProperty]
    public partial bool IsErrorToastVisible { get; private set; }

    [ObservableProperty]
    public partial string ErrorToastTitle { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ErrorToastDetail { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string CatalogUpdatedText { get; private set; } = string.Empty;

    /// <summary>Показать ошибку в правом верхнем углу окна; успешный запуск карточку не показывает.</summary>
    private void ShowErrorToast(string title, string detail)
    {
        ErrorToastTitle = title;
        ErrorToastDetail = detail;
        IsErrorToastVisible = true;
    }

    [RelayCommand]
    private void DismissErrorToast() => IsErrorToastVisible = false;

    private void MarkCatalogUpdated()
    {
        _catalogUpdatedAt = _settings.UserData.Time.GetUtcNow();
        UpdateCatalogUpdatedText();
    }

    private void UpdateCatalogUpdatedText()
    {
        if (_catalogUpdatedAt is not { } at)
        {
            CatalogUpdatedText = string.Empty;
            return;
        }

        var now = _settings.UserData.Time.GetUtcNow();
        CatalogUpdatedText = "обновлено " + RelativeTime.Format(at, now);
    }
}
