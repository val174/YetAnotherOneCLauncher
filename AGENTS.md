# YetAnotherOneCLauncher

Альтернативное приложение для запуска информационных баз 1С:Предприятие 8.
Работает на Windows и Linux. Стек: .NET 10 и Avalonia 12.

## Состояние

Версия **0.6.1** (релиз 23.12.2026; предыдущий — 0.6.0 от 22.12.2026, Windows и Linux одним файлом). Сделаны этапы 0–7 и то, что появилось после 0.2 вне плана: метки баз, проекты 1C:EDT, обмен списками в JSON и резервные копии, настраиваемые горячие клавиши, оттенки темы, новый макет окна, рабочее место, пресеты интерфейса, массовые действия, профиль отладки 1С, профили настроек конфигуратора и переход по ссылке из строки поиска. Этап 8 выполнен частично: сборка одним файлом, автообновление и выпуск через GitHub Actions работают; установщика, portable-zip, AppImage/deb, `.desktop` и ассоциации `.v8i` нет. Журнал изменений — [CHANGELOG.md](CHANGELOG.md). Подробности — в [docs/ROADMAP.md](docs/ROADMAP.md).

- [x] Каркас решения (Core, Platform, App, тесты)
- [x] Чтение и запись `ibases.v8i` без потери данных (порядок секций, неизвестные ключи, комментарии, кодировка, переводы строк)
- [x] Чтение `1cestart.cfg` (UTF-16/UTF-8), объединение общего и пользовательского файла
- [x] Разбор строки подключения (`File`, `Srvr`+`Ref`, `ws`, экранирование `""`)
- [x] Загрузка всех списков: личный и общие (`CommonInfoBases`, с раскрытием `%ПЕРЕМЕННЫХ%`), таймаут на сетевые пути, дедупликация
- [x] Дерево папок и баз: по наименованию (по умолчанию) или свой порядок, как в штатном стартере; переключается щелчком по заголовку «Наименование». Перестановка при сортировке по наименованию записывает этот порядок в `ibases.v8i` и включает свой порядок. Отдельную папку можно упорядочить по наименованию из контекстного меню («Упорядочить папку по наименованию»)
- [x] «Недавние» — отдельный режим (кнопка с часами): только последние запуски, свежие сверху, поиск среди них; добавлять, удалять и переставлять здесь нельзя. «Все базы» — возврат к общему списку
- [x] «Избранное» — отдельный режим (звезда), как «Недавние»: только избранные, по наименованию. Режимы — переключатель (RadioButton с темой ToggleButton в Border.segmented), `MainWindowViewModel.ListFilter` (`BaseListFilter`: All, EdtProjects, Recent, Favorites); положения «Проекты 1C:EDT» нет, если проекты выключены или не найдены
- [x] Ширина колонок списка (платформа, режим, последний запуск) меняется перетаскиванием границы в заголовке (Border.columnGrip), двойной щелчок — по умолчанию; хранится в Ui.ColumnWidths
- [x] Место кнопок запуска в строке (Ui.RowLaunchPlacement: Right/Left): класс launchLeft у Grid.baseRow; DockPanel.Dock у Panel.rowLaunchCell задаётся только стилем. Слева — одна видимая всегда Button.rowLaunchMenu (▶), меню строит MainWindow.CreateRowLaunchMenu
- [x] Подсветка запущенных баз (Ui.HighlightRunningBases, MainWindowViewModel.Running.cs): ICacheUsageProbe.CurrentUserPlatformProcesses + PlatformCommandLine.Parse каждые 3 с и сразу после запуска; Ellipse.runningDot в Grid.nameWithDot (колонки «*,Auto», прижата влево — точка сразу за текстом)
- [x] Список баз в две строки (Ui.TwoLineRows, «Внешний вид»): класс twoLine у Grid.baseRow и заголовков — колонки скрыты, StackPanel.rowDetails во второй строке
- [x] Чередование цвета строк (Ui.RowStripes, «Внешний вид»): IsStripe у узлов дерева (MainWindowViewModel.UpdateTreeStripes — после перестройки и при сворачивании папки) и строк списка; Controls/RowStripe ставит контейнеру класс stripe, цвет — классы окна stripeSubtle/Moderate/Strong (Background у TreeViewItem/ListBoxItem — только строка, выделение поверх)
- [x] «Стиль 1» (IconStyle.Flat) по умолчанию, «Стиль 2» — Plate, различаются только значками, кнопки одинаковые (классы flatToolbar/flatButtons постоянные); прежний контурный Outline и Duotone убраны — читаются как Flat (SettingsStore) (docs/ICON-VARIANTS.md): плоская панель (класс flatToolbar), кнопки всех окон — класс flatButtons (стили в LauncherApplication.axaml, исключения: bare, columnHeader, sortHeader, rowLaunch, icon, statusIcon); строка заголовков списка — Border#ColumnHeadersBand на ListHeaderBrush
- [x] Заголовок окна в стиле приложения (фон окна, значок и название, системные кнопки поверх) — у главного окна и у всех форм и диалогов: `Controls/WindowTitleBar.Apply(window)` после InitializeComponent/задания Content; у вспомогательных окон только «Закрыть»: CanMinimize/CanMaximize = false и класс `auxiliary`, по которому стили LauncherApplication.axaml (`:is(Window).auxiliary chrome|WindowDrawnDecorations /template/ Button#PART_MinimizeButton`) убирают кнопки — запрет их только гасит, а :has-minimize его не отражает. Кнопки рисует Avalonia в WindowDrawnDecorations (в TopLevelHost рядом с окном), в headless их нет — проверять вживую, главное — `mainWindow: true`
- [x] Кнопка «Изменить» на панели (после «Добавить»); «Стартер 1С» — только справа под «Конфигуратором»: 1cestart из DefaultPlatformInstallRoots\common (StarterLocator), при нескольких — выбор (IDialogService.ChooseAsync)
- [x] Добавление базы: выбор варианта (существующая / из шаблона / без конфигурации) и создание 1cv8 CREATEINFOBASE (InfoBaseCreation, TemplateScanner по 1cv8.mft, IProcessLauncher.RunAsync, результат из /Out). Ключи строки соединения проверены по frntend.dll 8.3.27: DBMS, DBSrvr, DB, DBUID, DBPwd, SQLYOffs, CrSQLDB, SchJobDn, disstt, Locale; защищённое соединение — /SLevN. Шаги формы: Mode → Template (дерево конфигурация → версии, поиск, .cf/.dt одной версии — один шаблон с выбором) → Form; перед созданием — проверка, что названия нет в списках. Создание серверной базы на реальном кластере не проверялось
- [x] Поиск установленных платформ (`InstalledLocation` и стандартные каталоги; разрядность — по заголовку PE/ELF)
- [x] Разрядность клиента у базы (свойства базы → «Разрядность»): только 32 или 64 бита либо «предпочтительно»; хранится в `AppArch`, как у штатного стартера. Без неё — разрядность из настроек лаунчера
- [x] Выбор версии по `Version` базы и `DefaultVersion` стартера, замена из той же ветки с подтверждением
- [x] Запуск в режимах 1С: Предприятие (F3, Enter, двойной щелчок) и Конфигуратор (F4, контекстное меню); с параметрами — F6; веб-клиент — в браузере
- [x] Список переходов Windows (правый щелчок по значку на панели задач): 5 последних запущенных баз; щелчок запускает базу в уже открытом лаунчере или открывает его
- [x] Сворачивание в трей (настройка): свёрнутое окно убирается с панели задач, щелчок по значку в области уведомлений возвращает его
- [x] Запрет повторного запуска (настройка): второй запуск лаунчера показывает уже открытый, в том числе из трея
- [x] Колонки в дереве и списке: наименование, платформа (версия, на которой база запустится), режим запуска, дата последнего запуска
- [x] Главное окно: дерево или список, быстрый поиск (любая раскладка, начальные буквы слов, подсветка), избранное, недавние; справа — кнопки запуска (у каждой прикреплена «Запустить с параметрами») и свойства информационной базы; значки у пунктов контекстного меню — те же, что у кнопок
- [x] Выбор версии платформы в «Запустить с параметрами…» — разово или «Запомнить для этой базы», настройки лаунчера в `settings.json`, положение окна и тема
- [x] Редактирование личного списка: базы (форма и «как текст»), папки, порядок, перетаскивание, копия из общего списка, загрузка и выгрузка `.v8i`; защита от одновременной записи и резервная копия `ibases.v8i.bak`
- [x] Изменения `ibases.v8i` и `1cestart.cfg` другими программами подхватываются автоматически
- [x] Параметры запуска у базы и у папки, «Запустить с параметрами…», встроенные и свои шаблоны параметров (таблица «Параметр — Описание», свои добавляются и удаляются)
- [x] Средства администрирования (вкладка настроек, AdminToolsView/AdminToolsViewModel, LauncherSettings.AdminTools): таблица «Инструменты» — имя, строка запуска (http/https — веб-сервис, иначе программа: AdminToolTarget, AdminToolIconStore.ResolveProgram), значок. AdminTool.Icon: null — авто (значок программы через IFileIconReader/SHGetFileInfo — вызовы под замком, параллельные возвращают пустой значок; значок сайта — AdminToolTarget.FaviconCandidates, кэш в памяти), `builtin:<id>` (BuiltInToolIcon), `file:<имя>` (копия в tool-icons, неиспользуемые удаляются в ApplySettings). По умолчанию: сервис — глобус, программа — плашка «App»
- [x] Окно «Средства администрирования» (бывшая «Консоль кластера», ClusterConsoleWindow/ClusterConsoleViewModel; имена команд и классов прежние — от них зависят сохранённые горячие клавиши): инструменты (ClusterConsoleOption.ForTool, значок AdminToolIconView), черта, зарегистрированные консоли, черта, «Доступные к регистрации». Сервис — IProcessLauncher.OpenUrl, программа — AdminToolTarget.ResolveProgram + IProcessLauncher.OpenProgram (ShellExecute в Windows: .msc, ярлыки; не найдена — оболочке как есть). Настройка Network.PuskUrl читается только для переноса в AdminTools (LauncherSettings.MigratePuskUrl в конструкторе MainWindowViewModel)
- [x] Пользователь и пароль базы; пароль — в Credential Manager (Windows) или связке ключей через `secret-tool` (Linux)
- [x] Размер кэша у каждой базы, окно «Кэш баз» с кэшем удалённых баз, очистка насовсем (без корзины), «Очистить кэш и запустить»; кэш открытой базы не трогается; в контекстном меню — подменю «Перейти»: «Каталог базы» (файловые), «Каталог проекта» (1C:EDT), «Кэш» → «Программный кэш» (Local) и «Пользовательский кэш» (Roaming)
- [ ] Плотная проверка на Linux: запуск проверен вручную, ошибок нет, но поиск, платформы, кэш, пароли и `xdg-open` не гонялись
- [x] Веб-сервис списков (`InternetService`, `WebCommonInfoBases`) — проверен на тестовом сервере, не на настоящем сервисе 1С
- [x] Копии общих списков и списков с веб-сервиса: при недоступном источнике базы показываются из копии с датой
- [x] Постепенная загрузка: личный список сразу, общие — по мере чтения; чтение списков и поиск платформ начинаются в фоне при старте процесса, ещё до окна, платформы ищутся параллельно со списками
- [x] Фоновая проверка доступности баз (каталог, сервер 1С, веб-сервер), недоступные отмечены ⚠
- [x] Метки баз (`Settings/InfoBaseTags.cs`, `MainWindowViewModel.Tags.cs`, `TagsEditorViewModel`/`TagsWindow`, `Controls/TagChip.cs`): произвольные метки с цветом, у папки — всем её базам; строка меток с отбором «И», `#метка` в поиске, показ в строках; при отборе несовместимые метки скрываются, счётчики считаются по подходящим базам; порядок — перетаскиванием в строке меток и панели навигации, кнопками и сортировкой; хранятся в `settings.json`, список баз не меняется
- [x] Проекты 1C:EDT (`Core/Edt/EdtStart.cs`, `App/Services/EdtProjects.cs` — `IEdtProjects`, `MainWindowViewModel.Edt.cs`, `InfoBaseEditorViewModel.Edt.cs`): чтение `projects.json`/`products.json` из EDT Start, Java из `1cedt.ini` и компонентов 1С, запуск `1cedt.exe -data … -vm …`, режим `Ctrl+Shift+E`, привязка базы (`EdtProjectId`/`EdtWorkspace`), значок EDT из установленного EDT; всё выключается `Edt.ShowProjects`, файлы EDT только читаются
- [x] Обмен списками (`Core/Exchange`: `InfoBaseListExchange`, `InfoBaseListFile`, `ListBackupStore`; `ImportListWindow`/`RestoreListWindow`): экспорт всего списка, базы или папки в JSON формата `YetAnotherOneCLauncher.InfoBaseList` v1, импорт «добавить»/«заменить», загрузка `.v8i`; перед импортом и восстановлением — копия в `list-backups` (последние 10), полоса «Вернуть прежний список»
- [x] Дублирование базы и уникальность имён: «Дублировать»/Ctrl+перетаскивание — новая строка `Имя_копия` с новым `ID`; имена баз не повторяются во всех списках (без регистра и пробелов по краям), импорт такие пропускает
- [x] Кэш шаблонов конфигураций (`Platforms/TemplateCache.cs`): `templates-cache.json` в данных лаунчера, просмотр каталогов только по кнопке «Обновить» в фоне, «Список обновлён … назад»
- [x] Настраиваемые горячие клавиши (`App/Services/HotKeys.cs` — `HotKeyMap`/`HotKeyCommand`, `Ui.HotKeys`): переназначение в «Настройки → Горячие клавиши», проверка занятости и запрет мешать набору (без Ctrl/Alt — только F1–F24, Del — командам списка)
- [x] Тема и макет: оттенки светлой и тёмной темы (`LightShade`/`DarkShade`, `Services/ThemeShades.cs`), «Панель команд» сверху или слева с меню «…» для не поместившихся кнопок (`MainWindow.ToolbarOverflow.cs`), объединённая строка заголовка, два стиля значков (`IconStyle.Flat`/`Plate`); светлые темы с белыми карточками/полями и более тёмными панелями, выделенная строка — мягкий тинт + акцентная полоска слева, «Новая база» в рабочем месте нейтральная
- [x] Обновления (`Core/Updates`: `GitHubReleaseClient`, `UpdateChecker`, `ReleaseVersion`; `App/Services/UpdateService.cs`): режимы «Не использовать»/«Только проверка»/«Автообновление», проверка раз в сутки, баннеры «Доступна новая версия»/«Лаунчер обновлён», «Пропустить эту версию», скачивание рядом с exe, проверка размера и SHA-256, замена файла (`.old`/`.download` убираются при следующем запуске), в Linux — право на выполнение
- [x] Распознавание строки подключения (`Parsing/ConnectionStringDetector.cs`): строка 1С, `/F`, `/S`, `/WS`, путь к каталогу или `1Cv8.1CD`, адрес из браузера, `srv\buh`
- [x] Переход по ссылке из строки поиска (`LinkBaseViewModel`, `MainWindowViewModel.Link.cs`): распознанная ссылка ищет базу по нормализованной строке подключения — существующая база отбирается в списке без отдельной карточки; для новой показывается карточка с форматом, флагом «Добавить в список», названием, группой, метками и запуском в «1С: Предприятии» / «Конфигураторе»; без флага запуск по ссылке не меняет список
- [x] «Сколько прошло» (`Formatting/RelativeTime.cs`): «5 минут назад» в колонке, второй строке и свойствах, точное время — в подсказке; пересчёт раз в минуту
- [x] Значок приложения: вектор `assets/icon/app-icon.svg` и `make-icon.cs`, все размеры 16–256
- [x] Порядок инструментов администрирования: ↑/↓, Alt+↑/↓, перетаскивание и разовая сортировка «Упорядочить»
- [x] Рабочее место (`ToolbarPlacement.Left` + `NavigationCollapsed`): панель навигации с разделами «Список», «Папки», «Метки», «Источники» (`MainWindowViewModel.Navigation.cs`), сворачиваемые заголовки, поиск по центру шапки с динамическим сдвигом при сужении (`MainWindow.FitSearchBox`), свойства и кнопки запуска в правой панели; пресет «Рабочее место» по умолчанию — без кнопок запуска в строках
- [x] Массовый выбор и массовые действия (`MainWindowViewModel.MultiSelect.cs`, `SelectionBar`): чекбоксы в режиме выбора, Ctrl/Shift+щелчок, «Запустить», «В избранное», «Метки», «Ещё» (копирование, смена сервера, очистка кэша/меток, удаление, тип отладки 1С)
- [x] Пресеты интерфейса (`Settings/UiPresets.cs`, `Exchange/UiPresetExchange.cs`, `SettingsViewModel.Presets.cs`): встроенные «Классический» и «Рабочее место», свои пресеты, импорт/экспорт JSON, применение в черновике настроек; вкладка «Внешний вид» — «Оформление» перед «Пресетами»
- [x] Резервные копии (`Backup/SettingsBackup.cs`, `BackupsViewModel`, вкладка «Резервные копии»): настройки/пресеты/метки/горячие клавиши, личный список, средства администрирования и значки; архив `.yaocl-backup.zip` с SHA-256, восстановление, автоматические копии
- [x] Профиль отладки 1С (`Debugging/DebuggerProfileEditor.cs`, `Services/DebuggerProfileService.cs`): `1Cv8.pfl`, смена `debuggerType`/`debugServerType` (Windows), dry-run, резервная копия, атомарная запись, реальный структурированный формат, заполнение пустого и добавление отсутствующего блока `debug`; на Linux скрыто
- [x] Профили настроек конфигуратора 1С (`Core/Profiles/ConfiguratorProfileStore.cs`, `ViewModels/ConfiguratorProfilesViewModel.cs`, вкладка «Настройки → Профили 1С»): снимок общих `1cv8.pfl` и `1cv8cmn.pfl` одним ZIP-архивом (`manifest.json`, `files/`, `templates/`, SHA-256), копии подключённых шаблонов текста `*.st` из `TxtEdt`, обновление снимка с историей рядом отдельными файлами (не более трёх), применение с резервной копией и переносом ссылок `file://` на `yaocl-templates`; старые снимки-каталоги поддерживаются только для восстановления; профили баз и отладка не включаются; при открытых процессах 1С сохранение и обновление снимка предупреждают и продолжаются только по подтверждению пользователя, применение обязательно требует закрытых окон 1С

## Сборка и запуск

Нужен .NET SDK 10.

```powershell
dotnet build
dotnet test
dotnet run --project src/YetAnotherOneCLauncher.App
```

Один исполняемый файл без установленного .NET (профили в `src/YetAnotherOneCLauncher.App/Properties/PublishProfiles`):

```powershell
powershell -File scripts/publish.ps1                                       # оба: Windows и Linux
dotnet publish src/YetAnotherOneCLauncher.App -p:PublishProfile=win-x64    # artifacts/publish/win-x64/YetAnotherOneCLauncher.exe
dotnet publish src/YetAnotherOneCLauncher.App -p:PublishProfile=linux-x64  # artifacts/publish/linux-x64/YetAnotherOneCLauncher (собирается и на Windows)
```

Файл около 65 МБ (68 532 520 байт в сборке 0.5.0, 68 003 964 байт в релизе 0.4.0): внутри .NET, библиотеки отрисовки и заранее скомпилированный код (`PublishReadyToRun`), сборки сжаты (`EnableCompressionInSingleFile`). Замер на Windows: окно через ~1,5 с (без ReadyToRun ~2,1 с; вариант без сжатия, ~144 МБ, открывался за ~0,9 с — убран по решению пользователя). Библиотеки отрисовки лаунчер при первом запуске распаковывает в `%TEMP%\.net\YetAnotherOneCLauncher` (Linux: `~/.net`), поэтому первый старт новой версии дольше (~7–8 с со сжатием). Настройки и логи — в каталоге настроек пользователя, не рядом с файлом. Время открытия пишется в лог: «Окно открыто через …», «Список баз показан через …», «Платформы найдены …».

`scripts/publish.ps1 -Version 0.6.1` задаёт версию программы (иначе — `<Version>` из `Directory.Build.props`; сейчас там 0.6.1).

**Скриншоты для страницы GitHub** — `docs/screenshots` (светлый набор) и `docs/screenshots/dark` (тёмный, оттенок «Графит»). Тесты интерфейса сохраняют кадры в PNG, если задан `YAOCL_SCREENSHOTS`; `YAOCL_SCREENSHOTS_THEME=dark` делает их тёмными. `powershell -File scripts/screenshots.ps1 [-Theme dark]` снимает набор заново и раскладывает под именами из README. Кадры headless — строки заголовка окна на них нет, это ожидаемо.

**Релиз и обновления.** Лаунчер обновляется из релизов GitHub (`Core/Updates`: `GitHubReleaseClient`, `UpdateChecker`; установка — `App/Services/UpdateService`): берётся самый новый опубликованный (не черновик, не prerelease) релиз с `target_commitish == main`, версия из тега, файл `YetAnotherOneCLauncher.exe` (Windows) или `YetAnotherOneCLauncher` (Linux), проверка SHA-256 по полю `digest`. Выпуск: поднять `<Version>` в `Directory.Build.props`, влить в `main`, поставить на коммит из `main` тег версии (`0.6.1` или `v0.6.1`) и отправить его — `.github/workflows/release.yml` прогонит тесты, соберёт оба файла с версией из тега и создаст релиз (`--target main`) с обоими файлами. Релиз можно запустить и вручную (`workflow_dispatch` с тегом).

Предупреждения компилятора и анализаторов считаются ошибками (`TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`), стиль из `.editorconfig` проверяется при сборке.
Тесты: 508 тестов Core и 341 тест App (xUnit; с учётом `InlineData` — больше). Тесты окон и разметки — Avalonia.Headless со Skia; если задан `YAOCL_SCREENSHOTS`, кадры сохраняются в PNG.
CI (GitHub Actions, `.github/workflows/ci.yml`) собирает решение и запускает тесты на Windows и Linux; прогоны на `main` зелёные (последний — 30.10.2026). Релизы — `.github/workflows/release.yml` (см. «Релиз и обновления»).

Лог приложения: `<каталог настроек>/logs/launcher-<дата>.log`, то есть `%APPDATA%\YetAnotherOneCLauncher\logs` в Windows и `~/.config/YetAnotherOneCLauncher/logs` в Linux. В отладочной сборке пишутся и сообщения уровня Debug.

## Структура

```
src/
  YetAnotherOneCLauncher.Core/       логика без UI; ОС — только через BCL
    Text/        TextFileCodec: определение кодировки (BOM, UTF-16 без BOM, UTF-8, Windows-1251)
    Parsing/     V8iDocument/V8iSection/V8iParser/V8iWriter, IniLine, StarterConfig,
                 ConnectionString, ConnectionStringDetector
    Model/       InfoBase, InfoBaseFolder, CatalogEntry, ListSource, FolderPaths, V8iKeys, AppArchitecture
    Catalog/     InfoBaseCatalogLoader, InfoBaseCatalog, CatalogTree, CatalogSources, CatalogWarning,
                 ListCache (копии списков), WebInfoBaseListClient
    Availability/ AvailabilityChecker (каталог, TCP к серверу 1С и веб-серверу)
    Platforms/   PlatformVersion (маски), PlatformScanner, PlatformSelector, PlatformInstallation,
                 ExecutableHeader, StarterLocator, TemplateScanner, TemplateCache
    Launching/   LaunchPlanner, LaunchRequest, OneCCommandLine, PlatformCommandLine, ParameterTemplate
    Search/      InfoBaseSearch, KeyboardLayout
    Cache/       CacheScanner, CacheReport, CacheCleaner, CacheModels
    Debugging/   DebuggerProfileEditor: 1Cv8.pfl (debuggerType/debugServerType, dry-run, резервная копия)
    Profiles/    ConfiguratorProfileStore: снимок общих профилей конфигуратора 1С и шаблонов текста
    Settings/    LauncherSettings, SettingsStore (settings.json), LauncherUserData,
                 AdminTools, EdtSettings, InfoBaseTags, UpdateSettings, UiPresets
    Editing/     PersonalListEditor, PersonalListStore, InfoBaseDraft, InfoBaseCreation, EntryRef
    Exchange/    InfoBaseListExchange (JSON), InfoBaseListFile, ListBackupStore (list-backups),
                 UiPresetExchange
    Backup/      SettingsBackup (архив .yaocl-backup.zip с manifest.json и SHA-256)
    Edt/         EdtStart: проекты EDT Start, Java, строка запуска, привязки
    Formatting/  RelativeTime
    Updates/     GitHubReleaseClient, UpdateChecker, ReleaseVersion
    IO/          AtomicFileWriter
  YetAnotherOneCLauncher.Platform/   всё, что зависит от ОС
    Abstractions/  IPlatformPaths, IPlatformLocator, IProcessLauncher, ICredentialStore,
                   ICacheUsageProbe, ICacheServices, IJumpList, IClusterConsole, IFileIconReader
    PlatformLocator, ProcessLauncher, PlatformProcesses, PlatformServices
    Windows/       WindowsPlatformPaths, WindowsCredentialStore, WindowsCacheUsageProbe,
                   WindowsJumpList, WindowsClusterConsole, WindowsFileIconReader,
                   WindowsForeground, WindowsElevation, WindowCaption
    Linux/         LinuxPlatformPaths, SecretToolCredentialStore, LinuxCacheServices
  YetAnotherOneCLauncher.App/        Avalonia UI; AppServices — DI и лог (Serilog)
    ViewModels/    MainWindowViewModel (+ .Editing, .Launching, .Running, .Cache, .Network, .Tags,
                   .Edt, .Exchange, .Backups, .Settings, .Layout, .Creation, .JumpList, .ClusterConsole,
                   .Updates), InfoBaseViewModel, InfoBaseEditorViewModel (+ .Creation, .Templates,
                   .ConnectionString, .Edt, .Tags), SettingsViewModel, LaunchParametersViewModel,
                   AdminToolsViewModel, CacheManagerViewModel, ClusterConsoleViewModel,
                   TagsEditorViewModel, TagPickerViewModel, NewTagViewModel, ImportListViewModel,
                   RestoreListViewModel, GroupPickerViewModel, ParameterTemplatesViewModel,
                   BackupsViewModel, PresetCardViewModel и др.
    Services/      LaunchCoordinator, LaunchRequestChannel, UserSettingsService, StartupCatalog
                   (CatalogLoad), ListChangeWatcher, InstanceLock, HotKeys, ThemeShades, UiServices
                   (диалоги, окна, буфер, тема), EdtProjects, AdminToolIconStore, UpdateService,
                   DebuggerProfileService
    Controls/      HighlightTextBlock, RowStripe, TagChip, TagReordering, WindowTitleBar, ToolIcon,
                   AdminToolIconView, FitPanel, ToolbarConverters
    Окна:          MainWindow (+ Tray, ToolbarOverflow), InfoBaseEditorWindow, SettingsWindow,
                   LaunchParametersWindow, CacheManagerWindow, ClusterConsoleWindow, TagsWindow,
                   NewTagWindow, GroupPickerWindow, ImportListWindow, RestoreListWindow,
                   AboutWindow, MessageDialog, InputDialog
    Вкладки:       AdminToolsView, ParameterTemplatesView, TagPickerView (в окне настроек)
tests/
  YetAnotherOneCLauncher.Core.Tests/ xUnit; синтетические образцы в Fixtures/
  YetAnotherOneCLauncher.App.Tests/  xUnit v3 + Avalonia.Headless: ViewModel, окно, клавиатура
docs/
  ROADMAP.md, ICON-VARIANTS.md, screenshots/ — снимки окон для README (в dark/ — тёмный набор)
```

Правило: **Core не знает об UI и не зависит от проекта `Platform`**. Пути 1С и всё, что требует ОС, передаются в ядро из `Platform`. Из инфраструктуры Core зависит только от `Microsoft.Extensions.Logging.Abstractions`; классы Core работают и без логгера. Сейчас в Core остаются точечные проверки ОС через BCL (`OperatingSystem`, `Environment.SpecialFolder`) — сравнение путей, нормализация ключа, каталоги JDK в `Core/Edt`; новые ОС-зависимости лучше добавлять в `IPlatformPaths`.

## Клавиши

Значения по умолчанию; сочетания, кроме Enter, двойного щелчка, Esc, Ins и ↓ из поиска, переназначаются в «Настройки → Горячие клавиши».

| Клавиши | Действие |
|---|---|
| набор текста | поиск (фокус в поле поиска при открытии; набор в списке тоже уходит в поиск) |
| F3, Enter, двойной щелчок | запуск в режиме 1С: Предприятие |
| F4 | Конфигуратор |
| F6 | запустить с параметрами (разово: параметры, пользователь, клиент) |
| ↓ | из поиска — к списку |
| Esc, Ctrl+Q | очистить поиск |
| Ctrl+F | к полю поиска |
| Ctrl+D | избранное |
| Ctrl+Shift+E | режим «Проекты 1C:EDT»; повторно — все базы |
| Ctrl+Shift+S | сохранить список в файл JSON |
| Ctrl+Shift+O | загрузить список из файла JSON |
| F5 | перечитать списки и платформы |
| Ctrl+N, Ins | новая база |
| Ctrl+Shift+N | новая папка |
| F2 | изменить базу, переименовать папку |
| Del | удалить из списка (сама база не удаляется) |
| Alt+↑, Alt+↓ | порядок в папке |

## Принятые решения

- **Записи хранят исходную секцию файла.** Свойства `InfoBase` читаются из `V8iSection`, изменения пишутся в неё же. Так при сохранении не теряются неизвестные ключи, а неизменённые строки остаются байт в байт.
- **Запись файлов атомарная.** Сначала пишется временный файл рядом, затем он заменяет оригинал. Можно сохранить резервную копию.
- **Дубликаты** определяются по `ID`, а если его нет, то по нормализованной строке подключения. Побеждает первая запись: сначала личный список, затем общие в порядке следования в cfg.
- **Секция без `Connect`** считается папкой. Папки, которые есть только в путях `Folder` у баз, создаются в дереве автоматически.
- **Отсутствующий личный список** считается пустым. Он будет создан при первом добавлении базы.
- **Недоступный общий список** (сеть, права, таймаут 5 с) не прерывает загрузку и не задерживает ни окно, ни запуск баз: личный список показывается сразу, общие — по мере чтения, платформы ищутся параллельно (`CatalogLoad`) и применяются, как только найдены. Первая загрузка начинается в `Program` до создания окна (`StartupCatalog`). Если источник недоступен, базы берутся из последней удачной копии (`<каталог настроек>/list-cache`) с пометкой даты.

- **Платформа ищется по каталогам с именем-версией** (`8.3.24.1548`) не глубже двух уровней от корня, с `1cv8`/`1cv8c` в `bin` или прямо в каталоге. Так подходят раскладки Windows и Linux. Разрядность берётся из заголовка исполняемого файла, а не из пути.
- **Выбор версии:** маска `Version` базы, иначе `DefaultVersion` стартера, иначе самая новая; при равных версиях — x64. Если маски нет среди установленных, лаунчер не запускает молча другую версию, а спрашивает, предлагая ближайшую из той же ветки.
- **Клиент:** Конфигуратор — всегда `1cv8`; `App=Auto` — тонкий клиент, а если его нет в подходящей версии — толстый; явный `ThinClient` на толстый не заменяется.
- **Командная строка в Windows** собирается по правилам 1С: кавычки внутри значения удваиваются. Экранирование .NET (`\"`) 1С не понимает. `AdditionalParameters` дописываются как есть, как у штатного стартера. Пароль в логах и на экране скрыт.
- **Запуск не блокирует лаунчер:** процесс платформы запускается отдельно, его завершения не ждём.
- **Настройки лаунчера — отдельно от файлов 1С**, в `<каталог настроек>/settings.json`: избранное, история, выбранная версия платформы, вид окна. Списки баз лаунчер ради этого не меняет. Записи хранят и `ID` базы, и строку подключения: если `ID` пропадёт, запись найдётся по подключению. Повреждённый файл откладывается в `settings.json.bad`, лаунчер стартует с настройками по умолчанию.
- **Поиск:** все слова запроса должны найтись; порядок — по точности совпадения (начало имени, начало слова, начальные буквы, подстрока, затем прочие поля), избранное и частота запусков только уточняют порядок внутри одного уровня точности.
- **Общие списки, списки с веб-сервиса и `1cestart.cfg` только читаются.** Список баз пишется в одном месте — `PersonalListStore`, и только в личный `ibases.v8i` (путь задаётся при запуске). Базы и папки из общих списков — «только чтение» (`ListSource.IsReadOnly`): изменить можно лишь их копию в личном списке. «Сохранить ссылку в файл» отказывается писать поверх общего списка. Копии общих списков — в `<каталог настроек>/list-cache`. Проверяет тест `Common_list_file_is_never_changed`.
- **Правка личного списка не теряет чужих изменений.** Каждая правка применяется к заново прочитанному `ibases.v8i`; запись ищется по `ID` (без него — по подключению и имени). Если нужную запись изменили после загрузки — конфликт: лаунчер сообщает и перечитывает список. Перед записью файл сверяется ещё раз; если его успели изменить, правка повторяется. Первая запись за сеанс сохраняет прежнюю версию в `ibases.v8i.bak`.
- **Новые записи — как у штатного стартера:** те же ключи в том же порядке, `ID` — новый GUID, порядок — с шагом 16384. Меняются только затронутые строки.
- **Параметры запуска** применяются по порядку: `AdditionalParameters` из списка, параметры папок (от верхней к вложенной), параметры базы, разовые. Хранятся в настройках лаунчера, список баз не меняется.
- **Пароли — только в хранилище ОС.** В `settings.json` лежит ключ записи, в логе и на экране — `/P ***`. Если пароль не прочитался, база всё равно запускается, и 1С спрашивает пароль сама.
- **Кэш удаляется только целыми каталогами баз** (имя — GUID); служебные каталоги платформы не трогаются. Перед очисткой лаунчер смотрит процессы `1cv8`/`1cv8c` только текущего пользователя и их командные строки (`/S`, `/F`, `/WS`, `/IBConnectionString`, `/IBName`): база, которая открыта, не очищается. Каталог, файлы которого открыты, пропускается целиком, а не удаляется наполовину. Удаление — насовсем, без корзины; по умолчанию только кэш, без локальных настроек пользователя (Roaming).
- **ViewModel не зависят от Avalonia:** окна, диалоги, буфер обмена и тема — за интерфейсами, поэтому логика окна проверяется обычными тестами, а разметка и клавиатура — headless-тестами.
- **Метки хранятся в настройках лаунчера** (`Tags`, `InfoBaseTags`), список баз не меняется; отбор по нескольким меткам — «И»; `#метка` в поиске; у папки метка ставится всем её базам; порядок меток общий для строки меток и окна «Метки».
- **Проекты 1C:EDT только читаются** из EDT Start (`projects.json`, `products.json`); связь базы с проектом — в настройках (`EdtProjectId`, `EdtWorkspace`), файлы EDT лаунчер не меняет; выключение `Edt.ShowProjects` не удаляет связи.
- **Обмен списками** — свой JSON-формат `YetAnotherOneCLauncher.InfoBaseList` версии 1; ключи `.v8i` переносятся без потерь, пароли не экспортируются никогда; перед импортом и восстановлением — копия в `list-backups` (последние 10) и возможность вернуть прежний список.
- **Имена баз уникальны во всех списках** (без учёта регистра и пробелов по краям): форма не даёт сохранить занятое имя, импорт такие базы пропускает; копия из общего списка получает «Имя (копия)», дубликат — «Имя_копия».
- **Горячие клавиши** — `Ui.HotKeys` (хранятся только отличия от значений по умолчанию); без Ctrl/Alt разрешены F1–F24, Del — только командам списка; одно сочетание не может быть у двух команд.
- **Тема** — одна тема Fluent с палитрами `ThemeShades` (4 светлых и 4 тёмных оттенка); смена применяется к открытым окнам без перезапуска.
- **Оформление** — у светлых оттенков белые карточки/поля и более тёмные панели, у выделенной строки мягкий тинт и акцентная полоска слева; «Новая база» в рабочем месте без синего акцента. Тёмные поверхности не меняются, выделение — общий токен `RowSelectionBrush` для обеих тем.
- **Пресеты интерфейса** — полный снимок настроек внешнего вида (`UiPresets`): встроенные «Классический» и «Рабочее место» плюс свои; обмен JSON (`UiPresetExchange`), импорт предлагает заменить пресет или добавить копию.
- **Резервные копии** — ZIP `.yaocl-backup.zip` с `manifest.json` и SHA-256 файлов; настройки/пресеты/метки/горячие клавиши, личный список, средства администрирования и значки. Пароли ОС не включаются никогда; перед восстановлением создаётся страховая копия.
- **Профиль отладки 1С** — меняется только строковое значение `debuggerType` (или `debugServerType`) в блоке `debug` профиля `1Cv8.pfl`; числовой `debugServerType` не трогается, пустой блок `debug` заполняется, отсутствующий — добавляется целиком по образцу 8.3.27, непустой без типа — ошибка. Запись атомарная, с резервной копией и dry-run; на Linux возможность скрыта.
- **Профили настроек конфигуратора 1С** — переносятся только общие `1cv8.pfl` и `1cv8cmn.pfl` (без профилей баз и `debug`) и приложенные к `TxtEdt` пользовательские шаблоны `*.st`. Снимок — один ZIP-архив (расширение `.zip`, имя по умолчанию `onec-user-profile.zip`) с `manifest.json`, `files/`, `templates/` и SHA-256, версия формата 2; обновление сохраняет прежнюю версию рядом отдельным файлом `<имя>.history-<дата>.zip`, хранятся не более трёх последних версий. Старые снимки-каталоги (версия манифеста 1) поддерживаются только для восстановления. Применение заменяет общие профили, копирует шаблоны в `%APPDATA%\1C\1cv8\yaocl-templates\<Id>\` и переписывает ссылки `file://`, предварительно сохраняя текущие профили в `%APPDATA%\YetAnotherOneCLauncher\configurator-profile-backups\`. При открытых процессах 1С сохранение и обновление снимка показывают предупреждение с выбором «Продолжить»/отмена, а применение обязательно требует закрытых окон 1С; чужие файлы в целевом каталоге не удаляются.
- **Обновления** — только опубликованные релизы `main`; режим по умолчанию — «Только проверка», интервал — сутки; файл проверяется по размеру и SHA-256 и заменяет exe; если каталог недоступен для записи, лаунчер предлагает скачать вручную.
- **Кэш шаблонов** — `templates-cache.json`; каталоги шаблонов просматриваются только по кнопке «Обновить» в фоне; пропавший шаблон не даёт создать базу.
- **Переход по ссылке** — строка поиска принимает адрес из браузера, строку подключения, путь или «сервер\база» (`ConnectionStringDetector.BuildConnection`); существующая база находится по нормализованному ключу подключения независимо от раздела и отбора, для новой показывается карточка вместо списка; без флага запуск по ссылке не меняет список.
- **«Сколько прошло»** (`RelativeTime`) считается по календарю, обновляется раз в минуту и только когда окно не свёрнуто.

## Известные ограничения

- **Linux:** сборка и тесты в CI есть, запуск проверен вручную (ошибок нет), но плотного прогона не было: `secret-tool`, старая раскладка `/opt/1C/v8.3/<arch>`, `xdg-open`, кэш.
- **Настоящий `InternetService` 1С** не проверялся — только совместимый тестовый сервер и реализация `klimenko-1c/infobases`.
- **Создание серверной базы** на реальном кластере не проверялось.
- **Упаковки для пользователя нет:** только один файл; нет установщика, portable-zip, AppImage/deb, `.desktop` и ассоциации `.v8i`.
- **Реальных образцов в Fixtures нет** — только синтетические `ibases_sample.v8i`, `1cestart_sample.cfg`, `github_releases.json`.
- **Строки не вынесены в ресурсы** — интерфейс только русский, локализация запланирована.

## Образцы файлов для тестов

`tests/YetAnotherOneCLauncher.Core.Tests/Fixtures/` содержит синтетические образцы. Настоящие файлы с рабочих машин (`ibases.v8i`, `1cestart.cfg`) полезно добавить туда же, предварительно обезличив имена серверов и баз. Для каждого стоит добавить тест, что файл читается и записывается обратно без изменений (как `Round_trip_of_real_sample_is_byte_exact`).

## План дальше

Установщик пока отложен (сначала доработки); из этапа 8 остаются portable-zip, AppImage/deb, `.desktop` и ассоциация `.v8i`, плюс плотная проверка Linux. Полный план с критериями готовности и вехами выпусков — в [docs/ROADMAP.md](docs/ROADMAP.md).
