#requires -Version 7.0
[CmdletBinding()]
param([switch]$Download, [string]$LoaderZip, [switch]$ManifestOnly)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$spec = Get-Content -Raw -LiteralPath "$root/package/licenses.json" | ConvertFrom-Json -AsHashtable
if ($LoaderZip -and (Get-FileHash -LiteralPath $LoaderZip).Hash -ne $spec.loaderSha256) {
    throw 'Не совпала контрольная сумма BepInEx 6.0.0-pre.2 для IL2CPP x64. Проверьте состав и лицензии загрузчика.'
}

function Get-LicenseFile([string]$Name, [string]$Path, [string]$Sha256) {
    if (!$ManifestOnly -or !$Sha256) {
        $actual = (Get-FileHash -LiteralPath $Path).Hash
        if ($Sha256 -and $actual -ne $Sha256) { throw "Неверная контрольная сумма $Name." }
        $Sha256 = $actual
    }
    [pscustomobject]@{ Name = $Name; Path = $Path; Sha256 = $Sha256 }
}

foreach ($name in 'LICENSE', 'LICENSE.ru.md') {
    Get-LicenseFile $name "$root/$name"
}
Get-LicenseFile 'README.txt' "$root/package/licenses/README.txt"
foreach ($item in $spec.notices.GetEnumerator()) {
    Get-LicenseFile $item.Key "$root/package/licenses/$($item.Key)" $item.Value
}

$cache = Join-Path $root '.work/license-sources'
foreach ($item in $spec.sources.GetEnumerator()) {
    $path = Join-Path $cache $item.Key
    if (!$ManifestOnly -and !(Test-Path -LiteralPath $path -PathType Leaf)) {
        if (!$Download) { throw "Нет $path. Выполните ./tools/Get-LicenseFiles.ps1 -Download." }
        New-Item -ItemType Directory -Force -Path $cache | Out-Null
        $temporary = Join-Path $cache ([guid]::NewGuid().ToString('N') + '.tmp')
        try {
            Invoke-WebRequest -Uri $item.Value.url -OutFile $temporary -TimeoutSec 120
            if ((Get-FileHash -LiteralPath $temporary).Hash -ne $item.Value.sha256) {
                throw "Содержимое $($item.Key) изменилось. Сверьте архив с исходниками указанной ревизии."
            }
            Move-Item -LiteralPath $temporary -Destination $path
        } finally {
            if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary }
        }
    }
    Get-LicenseFile "sources/$($item.Key)" $path $item.Value.sha256
}
