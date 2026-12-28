#requires -Version 7.0
# Build the metadata tree without checking out updates or touching the source index.
param(
    [Parameter(Mandatory)][string]$Directory,
    [Parameter(Mandatory)][ValidatePattern('^v\d+\.\d+\.\d+$')][string]$Tag,
    [ValidatePattern('^([0-9a-f]{40})?$')][string]$Parent = ''
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$files = 'update.json','update.sig'
$entries = foreach ($name in $files) {
    # Never normalize line endings in signed data.
    $blob = git -C $repo hash-object -w --no-filters -- (Join-Path $Directory $name)
    if ($LASTEXITCODE) { throw "Не удалось записать $name." }
    "100644 blob $blob`t$name"
}
# PowerShell adds CRLF to native pipelines on Windows. Git treats CR as part of the name.
$start = [Diagnostics.ProcessStartInfo]::new('git', 'mktree')
$start.WorkingDirectory = $repo
$start.UseShellExecute = $false
$start.RedirectStandardInput = $start.RedirectStandardOutput = $true
$start.StandardInputEncoding = [Text.UTF8Encoding]::new($false)
$process = [Diagnostics.Process]::Start($start)
try {
    $process.StandardInput.Write(($entries -join "`n") + "`n")
    $process.StandardInput.Close()
    $tree = $process.StandardOutput.ReadToEnd().Trim()
    $process.WaitForExit()
    $failed = $process.ExitCode
} finally { $process.Dispose() }
if ($failed) { throw 'Не удалось создать дерево updates.' }
$parents = @()
if ($Parent) {
    $oldTree = git -C $repo rev-parse --verify "$Parent^{tree}"
    if ($LASTEXITCODE) { throw 'Не найден предыдущий коммит updates.' }
    if ($tree -eq $oldTree) { return $Parent }
    $names = @(git -C $repo ls-tree --name-only $Parent)
    if ($LASTEXITCODE -or (Compare-Object $files $names -CaseSensitive)) {
        throw 'Неожиданное содержимое ветки updates.'
    }
    $prior = git -C $repo show "${Parent}:update.json" | ConvertFrom-Json
    if ($LASTEXITCODE -or $prior.tag -cnotmatch '^v(\d+\.\d+\.\d+)$' -or
        [version]$Matches[1] -ge [version]$Tag.Substring(1)) {
        throw 'Версия обновления должна быть новее опубликованной.'
    }
    $parents = @('-p', $Parent)
}
# Reuse a locally prepared commit only when both tree and ancestry match.
$local = git -C $repo rev-parse --verify --quiet refs/heads/updates
if ($local) {
    $info = git -C $repo log -1 '--format=%T %P' $local
    if (!$LASTEXITCODE -and $info.Trim() -eq "$tree $Parent".Trim()) { return $local }
}
$result = git -C $repo commit-tree $tree @parents -m "Обновлены данные автообновления для $Tag"
if ($LASTEXITCODE) { throw 'Не удалось создать коммит updates.' }
$result
