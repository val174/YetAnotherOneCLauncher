using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using YetAnotherOneCLauncher.App.Controls;

namespace YetAnotherOneCLauncher.App;

/// <summary>Простое модальное окно с вопросом или сообщением. Во Avalonia стандартного MessageBox нет.</summary>
internal sealed class MessageDialog : Window
{
    private readonly CheckBox? _option;
    private readonly ListBox? _options;

    private MessageDialog(string title, string text, string acceptText, string? cancelText, string? optionText = null, bool optionChecked = false)
    {
        Title = title;
        Width = 460;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var accept = new Button { Content = acceptText, IsDefault = true, MinWidth = 90 };
        accept.Click += (_, _) => Close(true);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { accept },
        };

        if (cancelText is not null)
        {
            var cancel = new Button { Content = cancelText, IsCancel = true, MinWidth = 90 };
            cancel.Click += (_, _) => Close(false);
            buttons.Children.Add(cancel);
        }

        var content = new StackPanel
        {
            Margin = new Avalonia.Thickness(16),
            Spacing = 16,
            Children = { new SelectableTextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap } },
        };
        if (optionText is not null)
        {
            _option = new CheckBox
            {
                Name = "OptionCheckBox",
                IsChecked = optionChecked,
                Content = new TextBlock { Text = optionText, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
            };
            content.Children.Add(_option);
        }

        content.Children.Add(buttons);
        Content = content;
        WindowTitleBar.Apply(this);

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close(false);
            }
        };
    }

    private MessageDialog(string title, string text, IReadOnlyList<string> options)
    {
        Title = title;
        Width = 460;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var list = new ListBox
        {
            Name = "ChoiceList",
            ItemsSource = options,
            SelectedIndex = 0,
            MaxHeight = 280,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        list.DoubleTapped += (_, _) => Close(true);
        _options = list;

        var accept = new Button { Content = "Выбрать", IsDefault = true, MinWidth = 90 };
        accept.Classes.Add("accent");
        accept.Click += (_, _) => Close(true);

        var cancel = new Button { Content = "Отмена", IsCancel = true, MinWidth = 90 };
        cancel.Click += (_, _) => Close(false);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { accept, cancel },
        };
        Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(16),
            Spacing = 12,
            Children =
            {
                new SelectableTextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                list,
                buttons,
            },
        };
        WindowTitleBar.Apply(this);
        Opened += (_, _) => list.Focus();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close(false);
            }
        };
    }

    public static Task<bool> AskAsync(Window owner, string title, string question, string acceptText) =>
        new MessageDialog(title, question, acceptText, "Отмена").ShowDialog<bool>(owner);

    public static Task ShowAsync(Window owner, string title, string text) =>
        new MessageDialog(title, text, "OK", cancelText: null).ShowDialog<bool>(owner);

    /// <summary>Вопрос с флажком; возвращает ответ и состояние флажка.</summary>
    public static async Task<(bool Accepted, bool Option)> AskWithOptionAsync(
        Window owner, string title, string question, string acceptText, string optionText, bool optionChecked)
    {
        var dialog = new MessageDialog(title, question, acceptText, "Отмена", optionText, optionChecked);
        var accepted = await dialog.ShowDialog<bool>(owner);
        return (accepted, dialog._option?.IsChecked == true);
    }
    /// <summary>Выбор одного из вариантов вертикальным списком; <c>null</c> — отмена.</summary>
    public static async Task<int?> ChooseAsync(Window owner, string title, string question, IReadOnlyList<string> options)
    {
        if (options.Count == 0)
        {
            return null;
        }

        var dialog = new MessageDialog(title, question, options);
        return await dialog.ShowDialog<bool>(owner) ? dialog._options?.SelectedIndex : null;
    }
}
