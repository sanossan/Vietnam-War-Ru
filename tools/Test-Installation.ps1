#requires -Version 7.0
[CmdletBinding()]
param(
    [string]$Archive,
    [string[]]$PreviousArchive = @(),
    [string]$GamePath = 'C:\Program Files (x86)\Steam\steamapps\common\VietnamWar',
    [string]$ManualArchive
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/ReleaseVersion.ps1"
if (!$Archive) { $Archive = "$PSScriptRoot/../dist/VietnamWar-ru-v$releaseVersion.zip" }
$repo = Split-Path -Parent $PSScriptRoot
$fixture = Join-Path $repo ('.work/installer-' + [guid]::NewGuid().ToString('N'))
$steamApps = Join-Path $fixture 'steamapps'
$copy = Join-Path $steamApps 'common/Игра Vietnam War'
$unpacked = Join-Path $fixture 'pack'
Expand-Archive -LiteralPath $Archive -DestinationPath $unpacked
$buildInfo = Get-Content -LiteralPath (Join-Path $repo 'package/build.json') -Raw | ConvertFrom-Json
$gameFiles = @($buildInfo.requiredFiles) + 'Vietnam War.exe'
foreach ($path in $gameFiles) {
    $destination = Join-Path $copy $path
    New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $GamePath $path) -Destination $destination
}
$steamManifest = Join-Path $steamApps "appmanifest_$($buildInfo.steamApp).acf"
function Set-TestBuild([int]$BuildId) {
    @"
"AppState"
{
    "appid" "$($buildInfo.steamApp)"
    "installdir" "Игра Vietnam War"
    "buildid" "$BuildId"
}
"@ | Set-Content -LiteralPath $steamManifest
}
Set-TestBuild $buildInfo.testedSteamBuild
$base = 'Vietnam War_BackUpThisFolder_ButDontShipItWithYourGame/Managed'
$libraries = Join-Path $copy $base
New-Item -ItemType Directory -Path $libraries -Force | Out-Null
Get-ChildItem -LiteralPath (Join-Path $GamePath $base) -Filter 'UnityEngine*.dll' -File | Copy-Item -Destination $libraries

$setup = Join-Path $unpacked 'VietnamWar-ru-Setup.exe'
$loader = Join-Path $copy 'winhttp.dll'
$marker = Join-Path $copy '.doorstop_version'
$ledgerPath = Join-Path $copy 'VietnamWar.Ru.install.json'
$custom = Join-Path $copy 'test-save.dat'
'isolated-sentinel' | Set-Content -LiteralPath $custom
$customHash = (Get-FileHash -LiteralPath $custom).Hash

if ($ManualArchive) {
    $originalFiles = @(Get-ChildItem -LiteralPath $copy -File -Force -Recurse | Select-Object -ExpandProperty FullName)
    Expand-Archive -LiteralPath $ManualArchive -DestinationPath $copy
    $manualEntry = 'BepInEx/core/VietnamWar.Manual.dll'
    $manualConfig = Get-Content -LiteralPath (Join-Path $copy 'doorstop_config.ini') -Raw
    if (!$manualConfig.Contains('target_assembly = BepInEx\core\VietnamWar.Manual.dll')) {
        throw 'В ручном архиве не подключён модуль подготовки библиотек.'
    }
    $assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $copy $manualEntry)))
    $prepare = $assembly.GetType('Doorstop.Entrypoint', $true).GetMethod('Prepare', [Reflection.BindingFlags]'Static,NonPublic')
    $loaderDirectory = Join-Path $copy 'BepInEx'
    $prepare.Invoke($null, [string[]]@($loaderDirectory))
    $coreLibrary = Join-Path $loaderDirectory 'unity-libs/UnityEngine.CoreModule.dll'
    [IO.File]::WriteAllBytes($coreLibrary, [byte[]]::new(1))
    $prepare.Invoke($null, [string[]]@($loaderDirectory))
    $manualFiles = Get-ChildItem -LiteralPath $copy -File -Force -Recurse |
        Where-Object { $_.FullName -notin $originalFiles }
    $manualHashes = @{}
    foreach ($file in $manualFiles) {
        $relative = [IO.Path]::GetRelativePath($copy, $file.FullName).Replace('\', '/')
        if ($relative -eq 'doorstop_config.ini') {
            $normalConfig = $manualConfig.Replace('VietnamWar.Manual.dll', 'BepInEx.Unity.IL2CPP.dll')
            $manualHashes[$relative] = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($normalConfig)))
        } elseif ($relative -ne $manualEntry) {
            $manualHashes[$relative] = (Get-FileHash -LiteralPath $file.FullName).Hash
        }
        Remove-Item -LiteralPath $file.FullName -Force
    }
}

function Invoke-Setup([string]$Operation, [int]$ExpectedExit = 0, [string]$Executable = $setup) {
    $output = (& $Executable $Operation $copy 2>&1 | Out-String).Trim()
    if ($LASTEXITCODE -ne $ExpectedExit) { throw "Установщик вернул код $LASTEXITCODE для $Operation. $output" }
    $output
}

Invoke-Setup --check
if ((Test-Path $loader) -or (Test-Path $ledgerPath)) { throw 'Проверка создала файлы.' }

$metadataPath = $buildInfo.requiredFiles | Where-Object { $_ -like '*/global-metadata.dat' }
$metadata = Join-Path $copy $metadataPath
Move-Item -LiteralPath $metadata -Destination "$metadata.bak"
if ((Invoke-Setup --install 1) -notmatch 'Отсутствует или пуст файл игры') { throw 'Не распознан отсутствующий файл игры.' }
[IO.File]::WriteAllBytes($metadata, [byte[]]::new(8))
if ((Invoke-Setup --install 1) -notmatch 'Не распознаны метаданные Unity IL2CPP') { throw 'Не распознан неверный формат метаданных.' }
Move-Item -LiteralPath "$metadata.bak" -Destination $metadata -Force

$gameExe = Join-Path $copy 'Vietnam War.exe'
$exeBytes = [IO.File]::ReadAllBytes($gameExe)
$machineOffset = [BitConverter]::ToInt32($exeBytes, 0x3C) + 4
$exeBytes[$machineOffset] = 0x4C
$exeBytes[$machineOffset + 1] = 0x01
[IO.File]::WriteAllBytes($gameExe, $exeBytes)
if ((Invoke-Setup --install 1) -notmatch 'Windows x64') { throw 'Установщик принял 32-битную игру.' }
Copy-Item -LiteralPath (Join-Path $GamePath 'Vietnam War.exe') -Destination $gameExe -Force

if ((Test-Path $loader) -or (Test-Path $ledgerPath)) { throw 'Отказ установки создал файлы.' }

Set-TestBuild ($buildInfo.testedSteamBuild + 1)
Invoke-Setup --check
foreach ($path in @('GameAssembly.dll', 'Vietnam War_Data/globalgamemanagers', $metadataPath)) {
    [IO.File]::AppendAllText((Join-Path $copy $path), 'simulated update')
}
$updatedGameHashes = @{}
foreach ($path in $gameFiles) {
    $updatedGameHashes[$path] = (Get-FileHash -LiteralPath (Join-Path $copy $path)).Hash
}

'existing-loader' | Set-Content -LiteralPath $loader
if ((Invoke-Setup --install 1) -notmatch 'другого загрузчика') { throw 'Не распознан конфликт загрузчика.' }
if ((Get-Content -Raw -LiteralPath $loader).Trim() -ne 'existing-loader') { throw 'Конфликтующий файл был изменён.' }
Remove-Item -LiteralPath $loader

Invoke-Setup --install
if (!(Test-Path -LiteralPath $loader -PathType Leaf)) { throw 'Загрузчик не установлен.' }
$doorstopConfig = Get-Content -LiteralPath (Join-Path $copy 'doorstop_config.ini') -Raw
if ($doorstopConfig -notmatch '(?m)^ignore_disable_switch = true(?=\r?$)') {
    throw 'Установленный Doorstop может отключиться из-за унаследованного от Steam флага.'
}
$markerBytes = [IO.File]::ReadAllBytes($marker)
$ledger = Get-Content -LiteralPath $ledgerPath -Raw | ConvertFrom-Json
if ($ledger.version -ne $releaseVersion) { throw 'Неверная версия в манифесте установки.' }
if ($ledger.files.path -notcontains 'BepInEx/plugins/VietnamWar.Ru/Update.exe') { throw 'В установке нет программы обновления.' }
$licenses = & "$PSScriptRoot/Get-LicenseFiles.ps1" -ManifestOnly
foreach ($document in $licenses) {
    $relative = "VietnamWar.Ru.Licenses/$($document.Name)"
    $record = @($ledger.files | Where-Object path -CEQ $relative)
    if ($record.Count -ne 1 -or $record[0].sha256 -ne $document.Sha256) {
        throw "Отсутствует или изменён файл лицензий $relative."
    }
}
Write-Output "Проверены лицензии, уведомления и архивы исходников ($($licenses.Count) файлов)."
if ($ManualArchive -and $manualHashes.Count -ne $ledger.files.Count) {
    throw 'Состав ручной установки отличается от автоматической.'
}
foreach ($file in $ledger.files) {
    if ((Get-FileHash -LiteralPath (Join-Path $copy $file.path)).Hash -ne $file.sha256) {
        throw "Не совпала контрольная сумма установленного файла $($file.path)."
    }
    if ($ManualArchive -and $manualHashes[$file.path] -ne $file.sha256) {
        throw "При ручной установке отсутствует или отличается файл $($file.path)."
    }
}
if ($ManualArchive) {
    Write-Output "Ручная установка проверена на изолированной копии. С учётом точки запуска совпали $($manualHashes.Count) файлов."
}
Invoke-Setup --check
if ((Invoke-Setup --install) -notmatch 'Русификатор обновлён') { throw 'Повторная установка не распознана.' }

$localePath = 'BepInEx/plugins/VietnamWar.Ru/ru'
$legacyNames = @(
    'subtitle-segments.tsv', 'subtitles-briefings.tsv', 'subtitles-cockpit.tsv',
    'subtitles-commands.tsv', 'subtitles-davis.tsv', 'subtitles-radio.tsv', 'subtitles.tsv'
)
foreach ($name in $legacyNames) {
    $path = "$localePath/$name"
    $target = Join-Path $copy $path
    'legacy subtitle test' | Set-Content -LiteralPath $target
    $ledger.files += @{ path = $path; sha256 = (Get-FileHash -LiteralPath $target).Hash }
}
$foreignPath = "$localePath/subtitles-custom.tsv"
$foreignSubtitle = Join-Path $copy $foreignPath
'user subtitle test' | Set-Content -LiteralPath $foreignSubtitle
$foreignHash = (Get-FileHash -LiteralPath $foreignSubtitle).Hash
$legacyFiles = $ledger.files
$ledger.files += @{ path = $foreignPath; sha256 = $foreignHash }
$ledger | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath $ledgerPath
if ((Invoke-Setup --install 1) -notmatch 'subtitles-custom\.tsv') { throw 'Обновление приняло неизвестный путь.' }
if ((Invoke-Setup --uninstall 1) -notmatch 'subtitles-custom\.tsv' -or !(Test-Path -LiteralPath $loader)) {
    throw 'Удаление началось с неизвестным путём в манифесте.'
}
$ledger.files = $legacyFiles
$ledger | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath $ledgerPath
$modifiedSubtitle = Join-Path $copy "$localePath/subtitle-segments.tsv"
[IO.File]::AppendAllText($modifiedSubtitle, 'local change')
$modifiedSubtitleHash = (Get-FileHash -LiteralPath $modifiedSubtitle).Hash
if ((Invoke-Setup --uninstall) -notmatch 'subtitle-segments\.tsv' -or
    (Get-FileHash -LiteralPath $modifiedSubtitle).Hash -ne $modifiedSubtitleHash -or
    !(Test-Path -LiteralPath $ledgerPath)) {
    throw 'Изменённый файл субтитров не был сохранён.'
}
Move-Item -LiteralPath $modifiedSubtitle -Destination $fixture
Invoke-Setup --uninstall
foreach ($file in $ledger.files) {
    if (Test-Path -LiteralPath (Join-Path $copy $file.path)) { throw "Остался файл $($file.path)." }
}
if (Test-Path -LiteralPath $ledgerPath) { throw 'Остался манифест.' }
if ((Get-FileHash -LiteralPath $foreignSubtitle).Hash -ne $foreignHash) { throw 'Посторонние субтитры изменились.' }
[IO.File]::WriteAllBytes($marker, $markerBytes)
$markerHash = (Get-FileHash -LiteralPath $marker).Hash
Invoke-Setup --install

$ledger = Get-Content -LiteralPath $ledgerPath -Raw | ConvertFrom-Json
$pluginRecord = $ledger.files | Where-Object path -eq 'BepInEx/plugins/VietnamWar.Ru/VietnamWar.Ru.dll'
$plugin = Join-Path $copy $pluginRecord.path
$newPluginHash = $pluginRecord.sha256
[IO.File]::AppendAllText($plugin, 'old plugin test')
if ((Invoke-Setup --install 1) -notmatch 'Файл русификатора изменён.*VietnamWar\.Ru\.dll') {
    throw 'Обновление приняло изменённый плагин.'
}
$pluginRecord.sha256 = (Get-FileHash -LiteralPath $plugin).Hash
$oldPluginHash = $pluginRecord.sha256
# Simulate an older installation that predates the license directory.
$licensePaths = @($licenses | ForEach-Object { "VietnamWar.Ru.Licenses/$($_.Name)" })
foreach ($relative in $licensePaths) {
    Remove-Item -LiteralPath (Join-Path $copy $relative)
}
$ledger.files = @($ledger.files | Where-Object path -NotIn $licensePaths)
$obsoletePath = "$localePath/$($legacyNames[0])"
$obsolete = Join-Path $copy $obsoletePath
'old subtitles test' | Set-Content -LiteralPath $obsolete
$obsoleteHash = (Get-FileHash -LiteralPath $obsolete).Hash
$ledger.files += @{ path = $obsoletePath; sha256 = $obsoleteHash }
$ledger | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath $ledgerPath
$oldLedgerHash = (Get-FileHash -LiteralPath $ledgerPath).Hash
Remove-Item -LiteralPath $loader
Invoke-Setup --check
if ((Test-Path -LiteralPath $loader) -or (Get-FileHash -LiteralPath $ledgerPath).Hash -ne $oldLedgerHash) {
    throw 'Проверка обновления изменила установку.'
}

# Deny moving the obsolete file after the new plugin and missing loader have been placed.
$locked = [IO.File]::Open($obsolete, 'Open', 'Read', 'Read')
try { $null = Invoke-Setup --install 1 }
finally { $locked.Dispose() }
if ((Get-FileHash -LiteralPath $plugin).Hash -ne $oldPluginHash -or
    (Get-FileHash -LiteralPath $ledgerPath).Hash -ne $oldLedgerHash -or
    (Get-FileHash -LiteralPath $obsolete).Hash -ne $obsoleteHash -or (Test-Path -LiteralPath $loader)) {
    throw 'После ошибки обновления не восстановлено исходное состояние.'
}
foreach ($relative in $licensePaths) {
    if (Test-Path -LiteralPath (Join-Path $copy $relative)) { throw "После отката остался $relative." }
}

if ((Invoke-Setup --install) -notmatch 'Русификатор обновлён' -or
    (Get-FileHash -LiteralPath $plugin).Hash -ne $newPluginHash -or
    (Test-Path -LiteralPath $obsolete) -or !(Test-Path -LiteralPath $loader)) {
    throw 'Повторная попытка обновления не заменила файлы русификатора.'
}
$updatedLedger = Get-Content -LiteralPath $ledgerPath -Raw | ConvertFrom-Json
foreach ($document in $licenses) {
    $relative = "VietnamWar.Ru.Licenses/$($document.Name)"
    if ($relative -cnotin $updatedLedger.files.path -or (Get-FileHash -LiteralPath (Join-Path $copy $relative)).Hash -ne $document.Sha256) {
        throw "При обновлении не восстановлен $relative."
    }
}
Write-Output 'Проверены откат и обновление тестовой установки без файлов лицензий.'
if ($updatedLedger.files.path -contains $obsoletePath) { throw 'Устаревший файл остался в манифесте.' }
if ((Get-FileHash -LiteralPath $foreignSubtitle).Hash -ne $foreignHash) { throw 'Обновление изменило посторонние субтитры.' }

$configPath = 'BepInEx/config/BepInEx.cfg'
$config = Join-Path $copy $configPath
[IO.File]::AppendAllText($config, '# local changes')
$configHash = (Get-FileHash -LiteralPath $config).Hash
Invoke-Setup --install
if ((Get-FileHash -LiteralPath $config).Hash -ne $configHash) { throw 'Обновление перезаписало настройки BepInEx.' }
if ((Invoke-Setup --uninstall) -notmatch 'Настройки BepInEx сохранены') { throw 'Не подтверждено сохранение настроек.' }
if ((Test-Path -LiteralPath $ledgerPath) -or (Test-Path -LiteralPath $loader)) {
    throw 'Изменённые настройки BepInEx помешали удалению.'
}
Invoke-Setup --check
Invoke-Setup --install
if ((Get-FileHash -LiteralPath $config).Hash -ne $configHash) { throw 'Настройки BepInEx были перезаписаны.' }
$reinstalled = Get-Content -LiteralPath $ledgerPath -Raw | ConvertFrom-Json
if ($reinstalled.files.path -contains $configPath) { throw 'Существующие настройки записаны в манифест установки.' }

$changed = Join-Path $copy 'doorstop_config.ini'
[IO.File]::AppendAllText($changed, '# local changes')
$changedHash = (Get-FileHash -LiteralPath $changed).Hash
if ((Invoke-Setup --uninstall) -notmatch 'doorstop_config\.ini') { throw 'Установщик не указал изменённый файл.' }
if ((Get-FileHash -LiteralPath $changed).Hash -ne $changedHash) { throw 'Изменённый файл был удалён или перезаписан.' }
if (!(Test-Path -LiteralPath $ledgerPath) -or (Test-Path -LiteralPath $loader)) { throw 'Манифест или загрузчик остались в неверном состоянии.' }
Move-Item -LiteralPath $changed -Destination (Join-Path $fixture 'saved-doorstop_config.ini')
Invoke-Setup --uninstall
if (Test-Path -LiteralPath $ledgerPath) { throw 'Остался манифест после повторного удаления.' }
if ((Get-FileHash -LiteralPath $config).Hash -ne $configHash) { throw 'Настройки BepInEx не пережили повторное удаление.' }
if ((Get-FileHash -LiteralPath $marker).Hash -ne $markerHash) { throw 'Существующий файл версии Doorstop был изменён.' }
foreach ($path in $gameFiles) {
    if ((Get-FileHash -LiteralPath (Join-Path $copy $path)).Hash -ne $updatedGameHashes[$path]) {
        throw "Изменился игровой файл $path."
    }
}
if ((Get-FileHash -LiteralPath $custom).Hash -ne $customHash) { throw 'Посторонний файл изменился.' }
Write-Output 'Установка, обновление поверх старой версии, откат при ошибке, повторная попытка и удаление прошли.'

$configBytes = [IO.File]::ReadAllBytes($config)
foreach ($oldArchive in $PreviousArchive) {
    $name = [IO.Path]::GetFileNameWithoutExtension($oldArchive)
    $oldPack = Join-Path $fixture $name
    Expand-Archive -LiteralPath $oldArchive -DestinationPath $oldPack
    $oldSetup = Join-Path $oldPack 'VietnamWar-ru-Setup.exe'
    Remove-Item -LiteralPath $config
    $null = Invoke-Setup --install -Executable $oldSetup
    [IO.File]::WriteAllBytes($config, $configBytes)
    $oldLedger = Get-Content -LiteralPath $ledgerPath -Raw | ConvertFrom-Json
    if ((Invoke-Setup --install) -notmatch 'Русификатор обновлён') { throw "Обновление $name не распознано." }
    if ((Get-FileHash -LiteralPath $config).Hash -ne $configHash) { throw "Настройки BepInEx изменились при обновлении $name." }
    $currentLedger = Get-Content -LiteralPath $ledgerPath -Raw | ConvertFrom-Json
    foreach ($file in $oldLedger.files) {
        if ($file.path -notin $currentLedger.files.path -and (Test-Path -LiteralPath (Join-Path $copy $file.path))) {
            throw "Файл старой версии остался после обновления $name ($($file.path))."
        }
    }
    foreach ($file in $currentLedger.files) {
        if ($file.path -eq $configPath) { continue }
        if ((Get-FileHash -LiteralPath (Join-Path $copy $file.path)).Hash -ne $file.sha256) {
            throw "Не совпала контрольная сумма после обновления $name ($($file.path))."
        }
    }
    $null = Invoke-Setup --uninstall
    if ((Test-Path -LiteralPath $ledgerPath) -or (Test-Path -LiteralPath $loader) -or
        (Get-FileHash -LiteralPath $config).Hash -ne $configHash) {
        throw "Удаление после обновления $name не прошло."
    }
    Write-Output "Проверено обновление $name и удаление после него."
}
