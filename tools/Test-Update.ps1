#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Directory,
    [Parameter(Mandatory)][string]$ManualArchive,
    [string]$OlderVersion = '0.9.0'
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
. "$PSScriptRoot/ReleaseVersion.ps1"
$fixture = Join-Path $PSScriptRoot ('../.work/update-test-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $fixture | Out-Null
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$test = Join-Path $fixture 'Test-GitHubChanges.exe'
& $compiler /nologo /codepage:65001 /r:System.Web.Extensions.dll "/out:$test" (Resolve-Path "$PSScriptRoot/Test-GitHubChanges.cs").Path (Resolve-Path "$PSScriptRoot/../package/Updater/GitHubChanges.cs").Path
if ($LASTEXITCODE) { throw 'Ошибка сборки теста GitHub Releases.' }
& $test
if ($LASTEXITCODE) { throw 'Ошибка проверки списка изменений GitHub.' }
$client = Join-Path $fixture 'Update.exe'
$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path $ManualArchive).Path)
try {
    $entry = $zip.GetEntry('BepInEx/plugins/VietnamWar.Ru/Update.exe')
    [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $client)
} finally { $zip.Dispose() }
$files = 'update.json','update.sig','VietnamWar-ru-Setup.exe'
foreach ($name in $files) { Copy-Item -LiteralPath (Join-Path $Directory $name) -Destination $fixture }
function Assert-UpdateResult([string]$Current, [int]$Expected) {
    $encoded = & $client --verify $fixture $Current
    if ($Expected -eq 0 -and $LASTEXITCODE -eq 0) {
        $actual = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($encoded))
        $wanted = $meta.notes
        foreach ($item in $meta.history) {
            $number = $item.tag.Substring(1)
            if ([version]$number -gt [version]$Current) {
                $wanted += "`n`nВерсия $number`n`n$($item.notes)"
            }
        }
        if ($actual -cne $wanted) { throw "Неверный список изменений для $Current." }
    }
    if ($LASTEXITCODE -ne $Expected) { throw "Для $Current получен $LASTEXITCODE, ожидался $Expected." }
}
$meta = Get-Content (Join-Path $fixture 'update.json') -Raw | ConvertFrom-Json
if ($meta.tag -cne "v$releaseVersion") { throw 'Неверный тег.' }
Assert-UpdateResult $OlderVersion 0
foreach ($item in $meta.history) { Assert-UpdateResult $item.tag.Substring(1) 0 }
Assert-UpdateResult '0.1.0' 0
Assert-UpdateResult $releaseVersion 2
Assert-UpdateResult '999.0.0' 2
foreach ($name in $files) {
    $path = Join-Path $fixture $name
    $stream = [IO.File]::Open($path, 'Open', 'ReadWrite')
    try {
        $byte = $stream.ReadByte()
        $stream.Position = 0
        $stream.WriteByte($byte -bxor 1)
    } finally { $stream.Dispose() }
    Assert-UpdateResult $OlderVersion 1
    Copy-Item -LiteralPath (Join-Path $Directory $name) -Destination $fixture -Force
}
$stream = [IO.File]::OpenWrite((Join-Path $fixture 'VietnamWar-ru-Setup.exe'))
try { $stream.SetLength(1024) } finally { $stream.Dispose() }
Assert-UpdateResult $OlderVersion 1
"Проверены подпись, версии, пропуск выпуска, подмена описания, подписи и EXE, неполная загрузка. $fixture"
