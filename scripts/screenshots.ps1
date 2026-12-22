# Скриншоты интерфейса для страницы GitHub (README) — docs/screenshots.
# Тесты окон сохраняют кадры в PNG, если задан YAOCL_SCREENSHOTS.
#   powershell -File scripts/screenshots.ps1                     # светлый набор в docs/screenshots
#   powershell -File scripts/screenshots.ps1 -Theme dark         # тёмный набор в docs/screenshots/dark
#   powershell -File scripts/screenshots.ps1 -Raw                # только снять в artifacts/screenshots-raw[-dark]
#   powershell -File scripts/screenshots.ps1 -SkipBuild          # взять уже собранные тесты
# Тёмный набор — оттенок «Графит», как по умолчанию в приложении: включает YAOCL_SCREENSHOTS_THEME=dark.
# Кадры headless: строки заголовка окна на них нет — это ожидаемо.
param(
    [switch] $Raw,
    [switch] $SkipBuild,
    [ValidateSet('light', 'dark')]
    [string] $Theme = 'light'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$tests = Join-Path $root 'tests\YetAnotherOneCLauncher.App.Tests\YetAnotherOneCLauncher.App.Tests.csproj'
$binary = Join-Path $root 'tests\YetAnotherOneCLauncher.App.Tests\bin\Debug\net10.0\YetAnotherOneCLauncher.App.Tests.exe'
$dark = $Theme -eq 'dark'
$rawDir = if ($dark) { Join-Path $root 'artifacts\screenshots-raw-dark' } else { Join-Path $root 'artifacts\screenshots-raw' }
$out = if ($dark) { Join-Path $root 'docs\screenshots\dark' } else { Join-Path $root 'docs\screenshots' }

$env:YAOCL_SCREENSHOTS = $rawDir
$env:AVALONIA_TELEMETRY_OPTOUT = '1'  # иначе сборка пишет телеметрию в профиль пользователя
if ($dark) {
    $env:YAOCL_SCREENSHOTS_THEME = 'dark'
}
else {
    Remove-Item -Path Env:YAOCL_SCREENSHOTS_THEME -ErrorAction SilentlyContinue
}

Push-Location $root
try {
    if (-not $SkipBuild) {
        # Один узел и без общих серверов MSBuild/Roslyn: сборка не зависит от именованных каналов
        # и проходит в изолированной среде.
        dotnet build $tests -m:1 /nr:false -p:UseSharedCompilation=false -v minimal --nologo
        if ($LASTEXITCODE -ne 0) { throw "Сборка тестов не удалась (код $LASTEXITCODE)." }
    }

    if (-not (Test-Path $binary)) { throw "Нет $binary — запустите скрипт без -SkipBuild." }

    # xUnit v3: тестовый проект — консольное приложение, тесты идут без vstest.
    & $binary
    if ($LASTEXITCODE -ne 0) { Write-Warning "Часть тестов упала (код $LASTEXITCODE); снимки всё равно сохранены." }

    if ($Raw) { return }

    $names = [ordered]@{
        '01-tree.png'                 = 'main-window.png'
        '02-search.png'               = 'search.png'
        '03-favorites-and-recent.png' = 'favorites-recent.png'
        '04-dark-list.png'            = 'dark-theme.png'
        '06-launch-parameters.png'    = 'launch-parameters.png'
        '07-cache-manager.png'        = 'cache.png'
        '11-settings-general.png'     = 'settings.png'
        '18b-two-line-rows.png'       = 'two-line-rows.png'
        '21-add-base-variants.png'    = 'add-base.png'
        '48-edt-project-light.png'    = 'edt-projects.png'
        '52-tags-tree.png'            = 'tags.png'
        '57-navigation-expanded.png' = 'workspace-navigation.png'
        '62-multi-select.png'        = 'multi-select.png'
        '70-link-card.png'           = 'link-search.png'
        'settings-design.png'        = 'settings-appearance.png'
        'settings-presets.png'       = 'settings-presets.png'
        'settings-ConfiguratorProfilesTab.png' = 'settings-configurator-profiles.png'
        'settings-data.png'          = 'settings-backups.png'
    }

    New-Item -ItemType Directory -Force -Path $out | Out-Null
    foreach ($source in $names.Keys) {
        $file = Join-Path $rawDir $source
        if (-not (Test-Path $file)) { throw "Тесты не сохранили $source." }
        Copy-Item $file (Join-Path $out $names[$source]) -Force
    }

    Write-Host "Обновлено: $out"
}
finally {
    Pop-Location
}
