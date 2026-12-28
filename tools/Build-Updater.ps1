# Called from Pack.ps1. Embed only public parameters.
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$updater = Join-Path $pluginDirectory 'Update.exe'
$appId = [int](Get-Content (Join-Path $repo 'package/build.json') -Raw | ConvertFrom-Json).steamApp
$buildSource = Join-Path $stage 'Build.cs'
"internal static class Build { internal const int SteamApp = $appId; }" | Set-Content $buildSource
$sources = (Get-ChildItem (Join-Path $repo 'package/Updater/*.cs')).FullName
$keyArgs = @()
if ($SigningKey) {
    if ($SigningKey.KeySize -lt 2048 -or !$Notes.Trim() -or $Notes.Length -gt 8000) { throw 'Проверьте ключ и описание.' }
    $public = Join-Path $stage 'key.xml'
    [IO.File]::WriteAllText($public, $SigningKey.ToXmlString($false))
    $keyArgs += "/resource:$public,key.xml"
}
& $compiler /nologo /target:exe /platform:x64 /optimize+ /codepage:65001 "/out:$updater" /r:System.Web.Extensions.dll $keyArgs $versionSource $buildSource $sources
if ($LASTEXITCODE) { throw 'Ошибка сборки программы обновления.' }
