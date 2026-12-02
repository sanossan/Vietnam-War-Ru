#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^v\d+\.\d+\.\d+$')]
    [string]$Tag,

    [Parameter(Mandatory)]
    [ValidateRange(1, [long]::MaxValue)]
    [long]$ReleaseId,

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

$expectedNames = @('VietnamWar-ru-Setup.exe', "VietnamWar-ru-$Tag-Manual.zip")
$assets = @($release.assets)
if ($assets.Count -ne $expectedNames.Count) {
    throw 'В релизе должны быть два вложения: установщик и ZIP для ручной установки.'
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

$mainRefspec = "${commit}:refs/heads/main"
git -C $repo push --dry-run --no-follow-tags origin $mainRefspec
if ($LASTEXITCODE -ne 0) { throw 'Проверка отправки в main завершилась ошибкой.' }

if ($release.draft) {
    $body = @{ draft = $false } | ConvertTo-Json -Compress
    $release = Invoke-RestMethod -Uri $releaseUrl -Headers $headers -Method Patch -ContentType 'application/json' -Body $body
    if ($release.draft -ne $false -or $release.tag_name -cne $Tag) { throw 'GitHub не подтвердил публикацию релиза.' }
}

git -C $repo push --no-follow-tags origin $mainRefspec
if ($LASTEXITCODE -ne 0) {
    throw "Релиз $Tag опубликован, обновление main не удалось. Устраните причину ошибки Git и повторите запуск с теми же параметрами."
}
$release.html_url
