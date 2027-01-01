#requires -Version 7.0
# Send only Git objects. No branch or tag is created by this step.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{40}$')][string]$Parent,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{40}$')][string]$Tree,
    [Parameter(Mandatory)][hashtable]$Headers
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$api = 'https://api.github.com/repos/sanossan/Vietnam-War-Ru/git'
$utf8 = [Text.UTF8Encoding]::new($false, $true)

# Native PowerShell pipelines can change line endings. Read the actual blob bytes.
function Read-GitBytes([string[]]$Arguments) {
    $start = [Diagnostics.ProcessStartInfo]::new('git')
    $start.WorkingDirectory = $repo
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    foreach ($arg in $Arguments) { $start.ArgumentList.Add($arg) }
    $output = [IO.MemoryStream]::new()
    $process = [Diagnostics.Process]::Start($start)
    try {
        $process.StandardOutput.BaseStream.CopyTo($output)
        $process.WaitForExit()
        if ($process.ExitCode) { throw "Ошибка Git при чтении $($Arguments[0])." }
        return ,$output.ToArray()
    } finally { $process.Dispose(); $output.Dispose() }
}

$base = git -C $repo rev-parse --verify "$Parent^{tree}"
if ($LASTEXITCODE -or $base -eq $Tree) { throw 'Для выпуска требуется новое дерево исходников.' }
$diff = Read-GitBytes @('diff-tree','--raw','-z','--no-abbrev','--no-renames','-r',$base,$Tree)
$rows = $utf8.GetString($diff).TrimEnd([char]0).Split([char]0)
$entries = for ($i = 0; $i -lt $rows.Count; $i += 2) {
    if ($rows[$i] -cnotmatch '^:(\d{6}) (\d{6}) [0-9a-f]{40} ([0-9a-f]{40}) ([ADMT])$') {
        throw 'Не удалось разобрать дерево Git.'
    }
    $oldMode, $mode, $oid, $change = $Matches[1], $Matches[2], $Matches[3], $Matches[4]
    $entry = @{ path = $rows[$i+1]; type = 'blob'; mode = $mode }
    if ($change -eq 'D') {
        $entry.mode = $oldMode
        $entry.sha = $null
    } else {
        if ($mode -notin '100644','100755','120000') { throw "Неподдерживаемый тип файла $($entry.path)." }
        $bytes = Read-GitBytes @('cat-file','blob',$oid)
        try { $entry.content = $utf8.GetString($bytes) }
        catch [Text.DecoderFallbackException] {
            $body = @{ encoding = 'base64'; content = [Convert]::ToBase64String($bytes) } | ConvertTo-Json -Compress
            $blob = Invoke-RestMethod -Uri "$api/blobs" -Method Post -Headers $Headers -ContentType 'application/json' -Body $body
            if ($blob.sha -cne $oid) { throw "Не совпал файл $($entry.path)." }
            $entry.sha = $oid
        }
    }
    $entry
}
$body = @{ base_tree = $base; tree = @($entries) } | ConvertTo-Json -Depth 5 -Compress
$created = Invoke-RestMethod -Uri "$api/trees" -Method Post -Headers $Headers -ContentType 'application/json' -Body $utf8.GetBytes($body)
if ($created.sha -cne $Tree) { throw 'Дерево GitHub отличается от дерева сборки. Публикация остановлена.' }
