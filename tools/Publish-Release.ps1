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

    [Parameter(Mandatory)]
    [ValidatePattern('^[0-9a-f]{40}$')]
    [string]$ExpectedTree,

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
function Get-ReleaseRefs {
    $rows = git -C $repo ls-remote --refs origin refs/heads/main refs/heads/updates $tagRef
    if ($LASTEXITCODE) { throw 'Не удалось получить ссылки GitHub.' }
    $result = @{}
    foreach ($row in $rows) {
        $sha, $ref = $row -split "`t"
        $result[$ref] = $sha
    }
    if (!$result['refs/heads/main']) { throw 'Не найдена удалённая ветка main.' }
    $result
}

function Assert-ReleaseIndex {
    $actual = git -C $repo write-tree
    if ($LASTEXITCODE -or $actual -cne $ExpectedTree) { throw 'Индекс отличается от дерева сборки.' }
    git -C $repo diff --quiet
    if ($LASTEXITCODE) { throw 'Обнаружены изменения вне индекса.' }
    $extra = git -C $repo ls-files --others --exclude-standard
    if ($LASTEXITCODE -or $extra) { throw 'Проверьте неотслеживаемые файлы.' }
    if ((git -C $repo symbolic-ref -q HEAD) -cne 'refs/heads/main' -or
        (git -C $repo rev-parse HEAD) -cne $localHead) { throw 'Изменилась локальная ветка main.' }
}

if (-not $env:GH_TOKEN) { throw 'Укажите токен GitHub с правом Contents: write в переменной GH_TOKEN.' }
$headers = @{
    Authorization = "Bearer $env:GH_TOKEN"
    Accept = 'application/vnd.github+json'
    'X-GitHub-Api-Version' = '2022-11-28'
}
$api = "https://api.github.com/repos/$repository"
$releaseUrl = "$api/releases/$ReleaseId"
$release = Invoke-RestMethod -Uri $releaseUrl -Headers $headers
if ($release.tag_name -cne $Tag -or $release.prerelease -ne $Prerelease.IsPresent) {
    throw 'Тег или тип выпуска на GitHub отличается от ожидаемого.'
}
$localHead = git -C $repo rev-parse --verify HEAD
if ($LASTEXITCODE) { throw 'Не определён HEAD.' }
Assert-ReleaseIndex
$remote = Get-ReleaseRefs
$main = $remote['refs/heads/main']
if ($release.draft) {
    if ($remote[$tagRef] -or (git -C $repo tag --list $Tag)) {
        throw "Тег $Tag уже существует. Новый тег должен создать GitHub при публикации черновика."
    }
    if ($main -ne $localHead) { throw 'Подготовьте выпуск на актуальной main.' }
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

$otherRefs = @()
if (!$Prerelease) {
    $parent = [string]$remote['refs/heads/updates']
    if ($parent) {
        git -C $repo fetch --no-tags origin refs/heads/updates
        if ($LASTEXITCODE -or (git -C $repo rev-parse FETCH_HEAD) -ne $parent) { throw 'Проверьте историю updates.' }
    }
    $feed = & "$PSScriptRoot/New-UpdateCommit.ps1" -Directory $checkDir -Parent $parent -Tag $Tag
    $otherRefs += "${feed}:refs/heads/updates"
}

if ($release.draft) {
    # Finish transfers and preflight before starting the release commit's clock.
    & "$PSScriptRoot/New-ReleaseTree.ps1" -Parent $main -Tree $ExpectedTree -Headers $headers
    git -C $repo push --atomic --dry-run --no-follow-tags origin "${main}:refs/heads/main" @otherRefs
    if ($LASTEXITCODE) { throw 'Не удалось проверить доступ к веткам.' }
    $current = Invoke-RestMethod -Uri $releaseUrl -Headers $headers
    if (!$current.draft -or $current.tag_name -cne $Tag -or $current.prerelease -ne $Prerelease.IsPresent -or
        $current.name -cne $release.name -or $current.body -cne $release.body -or
        (Compare-Object @($assets.id) @($current.assets.id))) { throw 'Черновик изменился во время подготовки.' }
    $now = Get-ReleaseRefs
    if ($now[$tagRef] -or $now['refs/heads/main'] -ne $main -or
        (!$Prerelease -and $now['refs/heads/updates'] -ne $remote['refs/heads/updates'])) {
        throw 'Тег или ветки изменились до публикации.'
    }
    Assert-ReleaseIndex
    $identity = git -C $repo var GIT_AUTHOR_IDENT
    if ($LASTEXITCODE -or $identity -notmatch '^(.+) <([^<>]+)> \d+ [+-]\d{4}$') { throw 'Не определён автор коммита.' }
    $author = @{ name = $Matches[1]; email = $Matches[2] }
    $payload = @{
        tree = $ExpectedTree; parents = @($main); author = $author; committer = $author
        message = "Подготовлен выпуск русификатора $releaseVersion"
    } | ConvertTo-Json -Depth 4 -Compress
    # The commit is an unreferenced object until GitHub publishes the draft and creates its tag.
    $created = Invoke-RestMethod -Uri "$api/git/commits" -Headers $headers -Method Post `
        -ContentType 'application/json' -Body ([Text.Encoding]::UTF8.GetBytes($payload))
    if ($created.sha -cnotmatch '^[0-9a-f]{40}$' -or $created.tree.sha -cne $ExpectedTree -or
        $created.parents.Count -ne 1 -or $created.parents[0].sha -cne $main) { throw 'Неверный коммит выпуска.' }
    $commit = $created.sha
    $body = @{ draft = $false; tag_name = $Tag; target_commitish = $commit } | ConvertTo-Json -Compress
    $release = Invoke-RestMethod -Uri $releaseUrl -Headers $headers -Method Patch -ContentType 'application/json' -Body $body
    if ($release.draft -ne $false -or $release.tag_name -cne $Tag -or $release.prerelease -ne $Prerelease.IsPresent) {
        throw 'GitHub не подтвердил публикацию релиза.'
    }
    Write-Output "Коммит $commit — $($created.committer.date). Публикация $Tag — $($release.published_at)."
} else {
    # Resume a published release after an interrupted branch push. Never issue another PATCH.
    $commit = $remote[$tagRef]
    if (!$commit) { throw "У опубликованного выпуска отсутствует тег $Tag." }
}

$published = Get-ReleaseRefs
if ($published[$tagRef] -cne $commit -or $published['refs/heads/main'] -ne $main -or
    (!$Prerelease -and $published['refs/heads/updates'] -ne $remote['refs/heads/updates'])) {
    throw 'Проверьте опубликованный тег и ветки. Отправка веток остановлена.'
}
git -C $repo fetch --no-tags origin "${tagRef}:${tagRef}"
if ($LASTEXITCODE -or (git -C $repo rev-parse $tagRef) -cne $commit -or
    (git -C $repo rev-parse "$commit^{tree}") -cne $ExpectedTree) { throw 'Тег не соответствует сборке.' }
$base = git -C $repo show -s --format=%P $commit
if ($LASTEXITCODE -or $main -notin $base,$commit -or $localHead -notin $base,$commit) {
    throw 'Ветка main не соответствует выпуску. Отправка остановлена.'
}
$refs = @("${commit}:refs/heads/main") + $otherRefs
git -C $repo push --atomic --dry-run --no-follow-tags origin @refs
if ($LASTEXITCODE -ne 0) { throw 'Проверка отправки веток завершилась ошибкой.' }

git -C $repo push --atomic --no-follow-tags origin @refs
if ($LASTEXITCODE -ne 0) {
    throw "Релиз $Tag опубликован, обновление веток не удалось. Устраните причину ошибки Git и повторите запуск с теми же параметрами."
}
if ($localHead -ne $commit) {
    Assert-ReleaseIndex
    # The index already contains the exact published tree. Keep the worktree intact.
    git -C $repo update-ref -m "Выпуск $Tag" refs/heads/main $commit $localHead
    if ($LASTEXITCODE) { throw 'Выпуск опубликован. Отдельно синхронизируйте локальную main.' }
}
$release.html_url
