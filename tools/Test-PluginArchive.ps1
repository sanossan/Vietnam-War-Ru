#requires -Version 7.0
<#
.SYNOPSIS
Сверяет ZIP для установленного BepInEx с полным ручным ZIP без распаковки и запуска игры.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ManualArchive,
    [Parameter(Mandatory)][string]$PluginArchive
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$prefix = 'BepInEx/plugins/VietnamWar.Ru/'

function Get-EntryHash([IO.Compression.ZipArchive]$Archive, [string]$Name) {
    $entry = $Archive.GetEntry($Name)
    if (!$entry -or !$entry.Length) { throw "В архиве отсутствует или пуст файл $Name." }
    $stream = $entry.Open()
    try { (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
    finally { $stream.Dispose() }
}

# Require the complete locale and each atlas slot. No other paths or duplicate entries are allowed.
$files = @('VietnamWar.Ru.dll')
$files += Get-ChildItem -LiteralPath "$repo/locale/ru" -File -Filter '*.tsv' | ForEach-Object { "ru/$($_.Name)" }
$slots = @{}
foreach ($table in 'issues', 'magazines') {
    $suffix = if ($table -eq 'issues') { 'gray' } else { 'rgba' }
    $files += "ru/newspapers/$table.tsv"
    foreach ($row in (Import-Csv -LiteralPath "$repo/locale/ru/newspapers/$table.tsv" -Delimiter "`t")) {
        $slot = [int]$row.slot
        if ($slot -lt 0 -or $slot -ge 64 -or $slots.ContainsKey($slot)) { throw "Неверная ячейка атласа $slot." }
        $slots[$slot] = $true
        $files += 'ru/newspapers/{0:D2}.{1}.gz' -f $slot, $suffix
    }
}
if ($slots.Count -ne 64) { throw 'Неполный атлас газет и журналов.' }

$manual = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $ManualArchive).Path)
try {
    $plugin = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $PluginArchive).Path)
    try {
        $licenses = 'LICENSE', 'LICENSE.ru.md'
        if ($plugin.Entries.Count -ne ($files.Count + $licenses.Count + 1)) {
            throw 'В ZIP для установленного BepInEx есть лишние файлы или не хватает обязательных.'
        }
        foreach ($name in $files + $licenses) {
            $source = if ($name -in $licenses) { "VietnamWar.Ru.Licenses/$name" } else { "$prefix$name" }
            if ((Get-EntryHash $plugin "$prefix$name") -ne (Get-EntryHash $manual $source)) {
                throw "Файл $name отличается от полного ручного ZIP."
            }
        }
        if ((Get-EntryHash $plugin "${prefix}README.txt") -ne (Get-FileHash -LiteralPath "$repo/package/Manual/Plugin.txt").Hash) {
            throw 'Неверная инструкция в ZIP для установленного BepInEx.'
        }
    } finally { $plugin.Dispose() }
} finally { $manual.Dispose() }
