$versionSource = Join-Path $PSScriptRoot '../src/VietnamWar.Ru/ReleaseVersion.cs'
$versionText = Get-Content -LiteralPath $versionSource -Raw
if ($versionText -notmatch 'const string Current = "(\d+\.\d+\.\d+)"') { throw 'Не найдена версия плагина.' }
$releaseVersion = $Matches[1]
