#requires -Version 7.0
[CmdletBinding()]
param(
    [string]$BepInEx = (Join-Path $PSScriptRoot '../.work/lab/BepInEx'),
    [string]$Output = (Join-Path $PSScriptRoot '../.work/VietnamWar.Ru.dll'),
    [string]$LabProbe
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '../src/VietnamWar.Ru'
. "$PSScriptRoot/ReleaseVersion.ps1"
$sdk = Split-Path -Parent (Get-Command dotnet).Source
$sdkVersion = (& dotnet --version).Trim()
$compiler = Join-Path $sdk "sdk/$sdkVersion/Roslyn/bincore/csc.dll"
$runtime = Get-ChildItem -Directory (Join-Path $sdk 'shared/Microsoft.NETCore.App') |
    Where-Object Name -like '6.*' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$runtime) { throw 'Для сборки требуется среда .NET 6.' }

$references = @(Get-ChildItem -LiteralPath $runtime.FullName -Filter '*.dll' | ForEach-Object {
    try {
        [void][Reflection.AssemblyName]::GetAssemblyName($_.FullName)
        "/r:$($_.FullName)"
    }
    catch [BadImageFormatException] {}
})
[xml]$properties = Get-Content -LiteralPath (Join-Path $project 'VietnamWar.Ru.csproj') -Raw
$references += $properties.Project.ItemGroup.Reference.Include | ForEach-Object {
    $reference = $_.Replace('$(BepInExDir)', [IO.Path]::GetFullPath($BepInEx))
    if (!(Test-Path -LiteralPath $reference -PathType Leaf)) { throw "Не найден файл $reference" }
    "/r:$reference"
}

$outputPath = [IO.Path]::GetFullPath($Output)
$outputDirectory = Split-Path -Parent $outputPath
New-Item -ItemType Directory -Force -Path $outputDirectory | Out-Null
$globalUsings = Join-Path $outputDirectory 'Plugin.GlobalUsings.cs'
@('System', 'System.IO', 'System.Linq', 'System.Collections.Generic') | ForEach-Object { "global using $_;" } |
    Set-Content -LiteralPath $globalUsings -Encoding utf8NoBOM
$files = @(Get-ChildItem -LiteralPath $project -Filter '*.cs' | Select-Object -ExpandProperty FullName)
if ($LabProbe) {
    $files += (Resolve-Path -LiteralPath $LabProbe).Path
}
& dotnet $compiler /nologo /target:library /nullable:enable /optimize+ /deterministic+ "/out:$outputPath" $references $globalUsings $files
if ($LASTEXITCODE) { throw "Компилятор завершился с кодом $LASTEXITCODE." }
if ([Reflection.AssemblyName]::GetAssemblyName($outputPath).Version.ToString(3) -ne $releaseVersion) {
    throw 'Версия собранного плагина не совпадает с версией выпуска.'
}
Get-Item -LiteralPath $outputPath
