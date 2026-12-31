#requires -Version 7.0
[CmdletBinding()]
param(
    [string]$LoaderZip = (Join-Path $PSScriptRoot '../.work/bepinex.zip'),
    [string]$Plugin = (Join-Path $PSScriptRoot '../.work/VietnamWar.Ru.dll'),
    [string]$Destination,
    [Security.Cryptography.RSA]$SigningKey,
    [string]$Notes = '',
    [string]$Python = 'python',
    [string]$PreviousRelease
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/ReleaseVersion.ps1"
if (!$Destination) { $Destination = "$PSScriptRoot/../dist/VietnamWar-ru-v$releaseVersion.zip" }
if ([Reflection.AssemblyName]::GetAssemblyName([IO.Path]::GetFullPath($Plugin)).Version.ToString(3) -ne $releaseVersion) { throw 'Версия DLL не совпадает с исходниками.' }
if ([IO.Path]::GetFileName($Destination) -match '^VietnamWar-ru-v(.+)\.zip$' -and $Matches[1] -ne $releaseVersion) { throw 'Неверная версия архива.' }
$history = @()
if ($SigningKey) {
    if (!$PreviousRelease -and [version]$releaseVersion -gt [version]'0.10.0') {
        throw 'Укажите каталог предыдущего подписанного выпуска через -PreviousRelease.'
    }
    if ($PreviousRelease) {
        $data = [IO.File]::ReadAllBytes((Join-Path $PreviousRelease 'update.json'))
        $sig = [IO.File]::ReadAllBytes((Join-Path $PreviousRelease 'update.sig'))
        if (!$SigningKey.VerifyData($data, $sig, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)) {
            throw 'Неверная подпись предыдущего выпуска.'
        }
        $prior = [Text.Encoding]::UTF8.GetString($data) | ConvertFrom-Json
        if ($prior.schema -ne 1 -or $prior.tag -cnotmatch '^v(\d+\.\d+\.\d+)$' -or [version]$Matches[1] -ge [version]$releaseVersion) {
            throw 'Ожидался более ранний выпуск.'
        }
        $history += [ordered]@{ tag = $prior.tag; notes = $prior.notes }
        if ($prior.history) { $history += $prior.history }
    }
}
$repo = Split-Path -Parent $PSScriptRoot
$licenseFiles = & "$PSScriptRoot/Get-LicenseFiles.ps1" -LoaderZip $LoaderZip

$stage = Join-Path $repo ('.work/package-' + [guid]::NewGuid().ToString('N'))
$payload = Join-Path $stage 'payload'
$pluginPath = 'BepInEx/plugins/VietnamWar.Ru'
$pluginDirectory = Join-Path $payload $pluginPath
Expand-Archive -LiteralPath $LoaderZip -DestinationPath $payload
$licenseDirectory = Join-Path $payload 'VietnamWar.Ru.Licenses'
New-Item -ItemType Directory -Path "$licenseDirectory/sources" | Out-Null
foreach ($file in $licenseFiles) {
    Copy-Item -LiteralPath $file.Path -Destination (Join-Path $licenseDirectory $file.Name)
}
# Steam can inherit DOORSTOP_DISABLE when the game starts the Steam client.
$doorstopConfig = Join-Path $payload 'doorstop_config.ini'
$config = [IO.File]::ReadAllText($doorstopConfig)
$disableSwitch = '(?m)^ignore_disable_switch = false(?=\r?$)'
if ([regex]::Matches($config, $disableSwitch).Count -ne 1) {
    throw 'В конфигурации Doorstop не найден ожидаемый параметр ignore_disable_switch.'
}
$config = [regex]::Replace($config, $disableSwitch, 'ignore_disable_switch = true')
[IO.File]::WriteAllText($doorstopConfig, $config)
New-Item -ItemType Directory -Force -Path $pluginDirectory | Out-Null
Copy-Item -LiteralPath $Plugin -Destination (Join-Path $pluginDirectory 'VietnamWar.Ru.dll')
Copy-Item -Recurse -LiteralPath (Join-Path $repo 'locale/ru') -Destination $pluginDirectory
& $Python (Join-Path $PSScriptRoot 'Newspapers.py') (Join-Path $pluginDirectory 'ru/newspapers')
if ($LASTEXITCODE) { throw 'Не удалось сверстать газетные полосы.' }

# Existing BepInEx installations only need our plugin. Snapshot it before adding Update.exe.
$pluginRoot = Join-Path $stage 'plugin-only'
$standalone = Join-Path $pluginRoot $pluginPath
New-Item -ItemType Directory -Path $standalone | Out-Null
foreach ($name in 'VietnamWar.Ru.dll', 'ru') {
    Copy-Item -LiteralPath (Join-Path $pluginDirectory $name) -Destination $standalone -Recurse
}
foreach ($name in 'LICENSE', 'LICENSE.ru.md') {
    Copy-Item -LiteralPath (Join-Path $licenseDirectory $name) -Destination $standalone
}
Copy-Item -LiteralPath (Join-Path $repo 'package/Manual/Plugin.txt') -Destination (Join-Path $standalone 'README.txt')
$pluginZip = Join-Path $stage 'plugin.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($pluginRoot, $pluginZip, [IO.Compression.CompressionLevel]::Optimal, $false)

$configDirectory = Join-Path $payload 'BepInEx/config'
New-Item -ItemType Directory -Force -Path $configDirectory | Out-Null
@('[IL2CPP]', 'UnityBaseLibrariesSource =', '', '[Logging.Console]', 'Enabled = false') |
    Set-Content -LiteralPath (Join-Path $configDirectory 'BepInEx.cfg') -Encoding utf8NoBOM

. "$PSScriptRoot/Build-Updater.ps1"
$manifest = Get-ChildItem -LiteralPath $payload -File -Force -Recurse | Sort-Object FullName | ForEach-Object {
    [ordered]@{
        path = [IO.Path]::GetRelativePath($payload, $_.FullName).Replace('\', '/')
        sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
    }
}
$manifestPath = Join-Path $stage 'payload.json'
@{ files = @($manifest) } | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath $manifestPath -Encoding utf8NoBOM
$payloadZip = Join-Path $stage 'payload.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($payload, $payloadZip, [IO.Compression.CompressionLevel]::Optimal, $false)

$framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$release = Join-Path $stage 'release'
New-Item -ItemType Directory -Path $release | Out-Null
$setupName = 'VietnamWar-ru-Setup.exe'
$setup = Join-Path $release $setupName
$build = Join-Path $repo 'package/build.json'
$source = @(Get-ChildItem -LiteralPath (Join-Path $repo 'package') -Filter '*.cs' -File | Select-Object -ExpandProperty FullName)
& $compiler /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 "/out:$setup" `
    /r:System.IO.Compression.dll /r:System.Web.Extensions.dll "/resource:$build,build.json" `
    "/resource:$manifestPath,payload.json" "/resource:$payloadZip,payload.zip" $source $versionSource
if ($LASTEXITCODE) { throw "Не удалось собрать установщик. Код компилятора $LASTEXITCODE." }

Copy-Item -LiteralPath (Join-Path $repo 'README.md') -Destination $release
foreach ($name in 'LICENSE', 'LICENSE.ru.md') {
    Copy-Item -LiteralPath (Join-Path $repo $name) -Destination $release
}
$archive = Join-Path $stage 'release.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($release, $archive, [IO.Compression.CompressionLevel]::Optimal, $false)
$target = [IO.Path]::GetFullPath($Destination)
$targetDirectory = Split-Path -Parent $target
New-Item -ItemType Directory -Force -Path $targetDirectory | Out-Null
$setupTarget = Join-Path $targetDirectory $setupName
$baseName = [IO.Path]::GetFileNameWithoutExtension($target)
$manualTarget = Join-Path $targetDirectory "$baseName-Manual.zip"
$pluginTarget = Join-Path $targetDirectory "$baseName-Plugin.zip"
# The EXE already embeds the original payload and handles Unity libraries itself.
$bootstrap = Join-Path $payload 'BepInEx/core/VietnamWar.Manual.dll'
& $compiler /nologo /target:library /platform:x64 /optimize+ "/out:$bootstrap" (Join-Path $repo 'package/Manual/Entrypoint.cs')
if ($LASTEXITCODE) { throw 'Не удалось собрать модуль ручной установки.' }
$originalTarget = 'target_assembly = BepInEx\core\BepInEx.Unity.IL2CPP.dll'
if (!$config.Contains($originalTarget)) { throw 'Не найден путь запуска BepInEx.' }
[IO.File]::WriteAllText($doorstopConfig, $config.Replace($originalTarget, 'target_assembly = BepInEx\core\VietnamWar.Manual.dll'))
$manualZip = Join-Path $stage 'manual.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($payload, $manualZip, [IO.Compression.CompressionLevel]::Optimal, $false)
& "$PSScriptRoot/Test-PluginArchive.ps1" -ManualArchive $manualZip -PluginArchive $pluginZip
Copy-Item -LiteralPath $setup -Destination $setupTarget -Force
Copy-Item -LiteralPath $manualZip -Destination $manualTarget -Force
Copy-Item -LiteralPath $pluginZip -Destination $pluginTarget -Force
Move-Item -LiteralPath $archive -Destination $target -Force
Get-Item -LiteralPath $setupTarget, $target, $manualTarget, $pluginTarget
if ($SigningKey) {
    $metadata = [ordered]@{
        schema = 1; minimumClient = 1; tag = "v$releaseVersion"; name = $setupName
        size = (Get-Item $setupTarget).Length; sha256 = (Get-FileHash $setupTarget).Hash; notes = $Notes; history = $history
    }
    $bytes = [Text.Encoding]::UTF8.GetBytes(($metadata | ConvertTo-Json -Depth 5 -Compress))
    if ($bytes.Length -gt 1048576) { throw 'История превышает 1 МиБ.' }
    $signature = $SigningKey.SignData($bytes, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)
    [IO.File]::WriteAllBytes((Join-Path $targetDirectory 'update.json'), $bytes)
    [IO.File]::WriteAllBytes((Join-Path $targetDirectory 'update.sig'), $signature)
    & $updater --verify $targetDirectory 0.0.0 | Out-Null
    if ($LASTEXITCODE) { throw 'Ошибка проверки подписи пакета.' }
}
