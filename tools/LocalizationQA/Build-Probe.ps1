#requires -Version 7.0
param([Parameter(Mandatory)][string]$BepInEx, [Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
# Compile the observer separately. It must never enter the distributed plugin.
$sdk = Split-Path -Parent (Get-Command dotnet).Source
$compiler = Join-Path $sdk "sdk/$((& dotnet --version).Trim())/Roslyn/bincore/csc.dll"
$runtime = Get-ChildItem (Join-Path $sdk 'shared/Microsoft.NETCore.App') -Directory -Filter '6.*' |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$runtime) { throw 'Для сборки требуется среда .NET 6.' }
$references = @(Get-ChildItem -LiteralPath $runtime.FullName -Filter '*.dll' | ForEach-Object {
    try {
        [void][Reflection.AssemblyName]::GetAssemblyName($_.FullName)
        "/r:$($_.FullName)"
    } catch [BadImageFormatException] {}
})
[xml]$project = Get-Content "$PSScriptRoot/../../src/VietnamWar.Ru/VietnamWar.Ru.csproj" -Raw
$references += $project.Project.ItemGroup.Reference.Include | ForEach-Object {
    '/r:' + $_.Replace('$(BepInExDir)', [IO.Path]::GetFullPath($BepInEx))
}
$references += "/r:$BepInEx/interop/UnityEngine.PhysicsModule.dll"
New-Item $Output -ItemType Directory -Force | Out-Null
$includes = Join-Path $Output 'Imports.cs'
'global using System; global using System.IO; global using System.Linq; global using System.Collections.Generic;' |
    Set-Content -LiteralPath $includes -Encoding utf8NoBOM
$files = 'Probe','Menu','World','CampaignQA','Guide','OrdersQA','SupplyQA','TransportQA','LiveOrders','LiveSupply','LiveTransport','FieldService','BaseDelivery','Gunshop' |
    ForEach-Object { "$PSScriptRoot/$_.cs" }
& dotnet $compiler /nologo /target:library /nullable:enable /optimize+ /deterministic+ "/out:$Output/LocalizationQA.dll" $references $includes $files
if ($LASTEXITCODE) { throw "Не удалось собрать модуль проверок ($LASTEXITCODE)" }
