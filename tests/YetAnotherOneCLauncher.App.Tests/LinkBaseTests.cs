using YetAnotherOneCLauncher.App.ViewModels;

namespace YetAnotherOneCLauncher.App.Tests;

/// <summary>Переход по ссылке из строки поиска: карточка новой базы, фильтр существующей, запуск и добавление.</summary>
public class LinkBaseTests
{
    [Fact]
    public async Task New_web_link_in_search_shows_card_and_recognizes_format()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        var vm = fixture.ViewModel;

        vm.SearchText = "https://web.example/new/ru_RU/#e1cib/app";

        Assert.True(vm.ShowLinkCard);
        Assert.False(vm.ShowList);
        Assert.False(vm.ShowTree);
        Assert.Empty(vm.ListItems);
        Assert.Equal(string.Empty, vm.SearchCounterText);
        Assert.Null(vm.SelectedInfoBase);
        Assert.True(vm.Link.IsWeb);
        Assert.Equal("Веб-база", vm.Link.KindTitle);
        Assert.Equal("https://web.example/new", vm.Link.Address);
        Assert.Equal("new", vm.Link.Name);
        Assert.True(vm.Link.AddToList);
        Assert.False(vm.AddBaseCommand.CanExecute(null));
        Assert.True(vm.LaunchLinkEnterpriseCommand.CanExecute(null));

        // Обычный текст карточку не показывает и ищется как раньше.
        vm.SearchText = "зуп";
        Assert.False(vm.ShowLinkCard);
        Assert.Equal("Зарплата и управление персоналом", Assert.Single(vm.ListItems).Base.Name);
    }

    [Fact]
    public async Task Existing_link_filters_list_without_card()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        var vm = fixture.ViewModel;

        // В браузерной ссылке лишние /ru_RU/ и #e1cib — база находится по адресу публикации.
        vm.SearchText = "https://web.example/retail/ru_RU/#e1cib/app";
        Assert.False(vm.ShowLinkCard);
        Assert.True(vm.ShowList);
        Assert.Equal("Розница (тест)", Assert.Single(vm.ListItems).Base.Name);
        Assert.Equal("Розница (тест)", vm.SelectedInfoBase?.Name);
        Assert.Equal("1 из 4", vm.SearchCounterText);

        // Фильтр по ссылке не зависит от выбранного раздела: найденная база показывается и в «Избранном».
        vm.SearchText = string.Empty;
        vm.ShowFavoritesCommand.Execute(null);
        vm.SearchText = "https://web.example/retail";
        Assert.False(vm.ShowLinkCard);
        Assert.Equal("Розница (тест)", Assert.Single(vm.ListItems).Base.Name);

        // Очистка поиска возвращает обычный режим.
        vm.SearchText = string.Empty;
        Assert.False(vm.ShowLinkCard);
        Assert.Empty(vm.ListItems);
    }

    [Theory]
    [InlineData(@"C:\Bases\BuhCopy", "Копия бухгалтерии")]
    [InlineData(@"srv-1c\buh_prod", "Бухгалтерия предприятия")]
    public async Task Existing_file_and_server_links_filter_list(string link, string expected)
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        var vm = fixture.ViewModel;

        vm.SearchText = link;

        Assert.False(vm.ShowLinkCard);
        Assert.Equal(expected, Assert.Single(vm.ListItems).Base.Name);
    }

    [Fact]
    public async Task Launching_link_without_flag_does_not_change_list()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        var vm = fixture.ViewModel;
        var before = await File.ReadAllBytesAsync(fixture.ListPath, TestContext.Current.CancellationToken);

        vm.SearchText = "Srvr=\"srv-1c\";Ref=\"temp_db\";";
        Assert.True(vm.ShowLinkCard);
        Assert.Equal("temp_db", vm.Link.Name);
        vm.Link.AddToList = false;
        await vm.LaunchLinkEnterpriseCommand.ExecuteAsync(null);

        Assert.True(vm.ShowLinkCard);
        Assert.Equal(before, await File.ReadAllBytesAsync(fixture.ListPath, TestContext.Current.CancellationToken));
        Assert.Empty(vm.Link.Tags);
        var command = Assert.Single(fixture.Processes.Started);
        Assert.Equal("ENTERPRISE", command.Arguments[0]);
        Assert.Contains("/S", command.Arguments);
        Assert.Contains(@"srv-1c\temp_db", command.Arguments);
    }

    [Fact]
    public async Task Launching_link_with_flag_adds_base_with_group_and_tags()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        var vm = fixture.ViewModel;

        vm.SearchText = "Srvr=\"srv-1c\";Ref=\"new_db\";";
        vm.Link.Name = "Новая база";
        vm.Link.AddToList = true;
        fixture.Dialogs.GroupChooser = picker =>
        {
            picker.SelectedGroup = picker.Root.Children.Single(child => child.Name == "Рабочие");
            return Task.FromResult(true);
        };
        await vm.Link.ChooseGroupCommand.ExecuteAsync(null);
        Assert.Equal("/Рабочие", vm.Link.Folder);
        vm.Link.TagPicker.PickCommand.Execute("бух");
        vm.Link.TagPicker.PickCommand.Execute("новая");
        Assert.Equal(["бух", "новая"], vm.Link.Tags);

        await vm.LaunchLinkEnterpriseCommand.ExecuteAsync(null);

        var saved = fixture.SavedList();
        var section = saved.Sections.Single(s => s.Name == "Новая база");
        Assert.Equal("Srvr=\"srv-1c\";Ref=\"new_db\";", section.Get("Connect"));
        Assert.Equal("/Рабочие", section.Get("Folder"));
        var added = fixture.Base("Новая база");
        Assert.Equal(["бух", "новая"], fixture.Settings.UserData.TagsOf(added.InfoBase));
        Assert.False(vm.ShowLinkCard);
        Assert.Equal("Новая база", Assert.Single(vm.ListItems).Base.Name);
        var command = Assert.Single(fixture.Processes.Started);
        Assert.Equal("ENTERPRISE", command.Arguments[0]);
        Assert.Contains("/S", command.Arguments);
        Assert.Contains(@"srv-1c\new_db", command.Arguments);
    }

    [Fact]
    public async Task Taken_name_stops_adding_and_shows_error()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        var vm = fixture.ViewModel;
        var before = await File.ReadAllBytesAsync(fixture.ListPath, TestContext.Current.CancellationToken);

        vm.SearchText = "https://web.example/new";
        vm.Link.Name = "Бухгалтерия предприятия";
        Assert.True(vm.Link.IsNameTakenHintVisible);
        await vm.LaunchLinkEnterpriseCommand.ExecuteAsync(null);

        Assert.True(vm.ShowLinkCard);
        Assert.True(vm.Link.HasError);
        Assert.Contains("Бухгалтерия предприятия", vm.Link.Error, StringComparison.Ordinal);
        Assert.Empty(fixture.Processes.Started);
        Assert.Equal(before, await File.ReadAllBytesAsync(fixture.ListPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Designer_button_adds_and_launches_designer()
    {
        using var fixture = new ViewModelFixture();
        await fixture.LoadAsync();
        var vm = fixture.ViewModel;
        vm.SearchText = "File=\"C:\\Bases\\NewBase\";";

        Assert.True(vm.ShowLinkCard);
        Assert.True(vm.Link.IsFile);
        vm.Link.Name = "Новая файловая";
        await vm.LaunchLinkDesignerCommand.ExecuteAsync(null);

        var command = Assert.Single(fixture.Processes.Started);
        Assert.Equal("DESIGNER", command.Arguments[0]);
        Assert.Contains("/F", command.Arguments);
        Assert.Contains(@"C:\Bases\NewBase", command.Arguments);
        Assert.Equal("Новая файловая", Assert.Single(vm.ListItems).Base.Name);
    }
}
