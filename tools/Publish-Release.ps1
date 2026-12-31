#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^v\d+\.\d+\.\d+$')]
    [string]$Tag,

    [Parameter(Mandatory)]
    [ValidateRange(1, [long]::MaxValue)]
    [long]$ReleaseId,

    [Parameter(Mandatory)]
    [string]$PublicKey,

    [switch]$Prerelease
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = Split-Path -Parent $PSScriptRoot
$repository = 'sanossan/Vietnam-War-Ru'
$repoUrl = '^(https://github\.com/|git@github\.com:|ssh://git@github\.com/)' + [regex]::Escape($repository) + '(\.git)?/?$'
$fetchUrls = @(git -C $repo remote get-url --all origin)
$pushUrls = @(git -C $repo remote get-url --push --all origin)
if ($fetchUrls.Count -ne 1 -or $pushUrls.Count -ne 1 -or $fetchUrls[0] -notmatch $repoUrl -or $pushUrls[0] -notmatch $repoUrl) {
    throw "origin должен указывать на $repository для чтения и отправки."
}

$tagRef = "refs/tags/$Tag"
$commit = git -C $repo rev-parse --verify "$tagRef^{commit}"
if ($LASTEXITCODE -ne 0) { throw "Локальный тег $Tag должен указывать на коммит проверенной сборки." }
$remoteTags = @(git -C $repo ls-remote --sort=refname origin $tagRef "$tagRef^{}")
if ($LASTEXITCODE -ne 0) { throw 'Не удалось проверить тег на GitHub.' }
# For annotated tags, ls-remote lists the peeled commit after the tag object.
$remoteCommit = ($remoteTags | Select-Object -Last 1) -split "`t" | Select-Object -First 1
if ($remoteCommit -ne $commit) { throw "Тег $Tag на GitHub должен указывать на $commit." }

if (-not $env:GH_TOKEN) { throw 'Укажите токен GitHub с правом Contents: write в переменной GH_TOKEN.' }
$headers = @{
    Authorization = "Bearer $env:GH_TOKEN"
    Accept = 'application/vnd.github+json'
    'X-GitHub-Api-Version' = '2022-11-28'
}
$releaseUrl = "https://api.github.com/repos/$repository/releases/$ReleaseId"
$release = Invoke-RestMethod -Uri $releaseUrl -Headers $headers
if ($release.tag_name -cne $Tag -or $release.prerelease -ne $Prerelease.IsPresent) {
    throw 'Тег или тип выпуска на GitHub отличается от ожидаемого.'
}

$manualName = "VietnamWar-ru-$Tag-Manual.zip"
$pluginName = "VietnamWar-ru-$Tag-Plugin.zip"
$expectedNames = @('VietnamWar-ru-Setup.exe', $manualName, $pluginName)
. "$PSScriptRoot/ReleaseVersion.ps1"
if ($Tag -cne "v$releaseVersion") { throw 'Версия исходников не совпадает с тегом.' }

$assets = @($release.assets)
if ($assets.Count -ne $expectedNames.Count) {
    throw "В выпуске должны быть ровно три вложения — $($expectedNames -join ', ')."
}
foreach ($name in $expectedNames) {
    $local = Get-Item -LiteralPath (Join-Path $repo "dist/$name")
    $digest = 'sha256:' + (Get-FileHash -LiteralPath $local.FullName -Algorithm SHA256).Hash
    $matchingAssets = @($assets | Where-Object name -CEQ $name)
    if ($matchingAssets.Count -ne 1 -or $matchingAssets[0].state -ne 'uploaded' -or
        $matchingAssets[0].size -ne $local.Length -or $matchingAssets[0].digest -ne $digest) {
        throw "Вложение GitHub $name не совпадает с проверенным файлом."
    }
}

# Verify the actual release assets against an independently supplied public key.
$checkDir = Join-Path $repo ('.work/release-check-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $checkDir | Out-Null
foreach ($name in 'update.json','update.sig') {
    Copy-Item -LiteralPath (Join-Path $repo "dist/$name") -Destination $checkDir
}
foreach ($name in $expectedNames) {
    $id = [long]($assets | Where-Object name -CEQ $name).id
    $downloadHeaders = $headers.Clone()
    $downloadHeaders.Accept = 'application/octet-stream'
    Invoke-WebRequest -Uri "https://api.github.com/repos/$repository/releases/assets/$id" -Headers $downloadHeaders -OutFile (Join-Path $checkDir $name)
    if ((Get-FileHash (Join-Path $checkDir $name)).Hash -ne (Get-FileHash (Join-Path $repo "dist/$name")).Hash) {
        throw "Полученный файл $name отличается от локального."
    }
}
& "$PSScriptRoot/Test-PluginArchive.ps1" -ManualArchive (Join-Path $checkDir $manualName) -PluginArchive (Join-Path $checkDir $pluginName)
$rsa = [Security.Cryptography.RSA]::Create()
try {
    $rsa.FromXmlString([IO.File]::ReadAllText((Resolve-Path $PublicKey).Path))
    $data = [IO.File]::ReadAllBytes((Join-Path $checkDir 'update.json'))
    $sig = [IO.File]::ReadAllBytes((Join-Path $checkDir 'update.sig'))
    if (!$rsa.VerifyData($data, $sig, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)) {
        throw 'Подпись не соответствует доверенному ключу.'
    }
} finally { $rsa.Dispose() }
$meta = [Text.Encoding]::UTF8.GetString($data) | ConvertFrom-Json
$exe = Get-Item (Join-Path $checkDir 'VietnamWar-ru-Setup.exe')
if ($meta.tag -cne $Tag -or $meta.name -cne $exe.Name -or $meta.size -ne $exe.Length -or
    $meta.sha256 -ne (Get-FileHash $exe.FullName).Hash -or $meta.schema -ne 1 -or $meta.minimumClient -ne 1) {
    throw 'Описание обновления не соответствует выпуску.'
}

$mainRefspec = "${commit}:refs/heads/main"
$refs = @($mainRefspec)
if (!$Prerelease) {
    $remote = git -C $repo ls-remote origin refs/heads/updates
    if ($LASTEXITCODE) { throw 'Не удалось проверить ветку updates.' }
    $parent = ''
    if ($remote) {
        $parent = ($remote -split "`t")[0]
        git -C $repo fetch --no-tags origin refs/heads/updates
        if ($LASTEXITCODE) { throw 'Не удалось получить историю updates.' }
    }
    $feed = & "$PSScriptRoot/New-UpdateCommit.ps1" -Directory $checkDir -Parent $parent -Tag $Tag
    $refs += "${feed}:refs/heads/updates"
}
git -C $repo push --atomic --dry-run --no-follow-tags origin @refs
if ($LASTEXITCODE -ne 0) { throw 'Проверка отправки веток завершилась ошибкой.' }

if ($release.draft) {
    $body = @{ draft = $false } | ConvertTo-Json -Compress
    $release = Invoke-RestMethod -Uri $releaseUrl -Headers $headers -Method Patch -ContentType 'application/json' -Body $body
    if ($release.draft -ne $false -or $release.tag_name -cne $Tag) { throw 'GitHub не подтвердил публикацию релиза.' }
}

git -C $repo push --atomic --no-follow-tags origin @refs
if ($LASTEXITCODE -ne 0) {
    throw "Релиз $Tag опубликован, обновление веток не удалось. Устраните причину ошибки Git и повторите запуск с теми же параметрами."
}
$release.html_url
