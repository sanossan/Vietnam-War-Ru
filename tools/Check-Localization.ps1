<#
.SYNOPSIS
Проверяет локализацию Vietnam War в отдельной копии игры за обе стороны.
.DESCRIPTION
Без параметров выполняет все сценарии. Первый запуск создаёт постоянную лабораторию
в .work/qa/<BuildID> и тестовые сохранения. Отчёт report.md разделяет проверенные
экраны, диагностику и действия, оставшиеся для кампании. Игра должна быть закрыта.
.PARAMETER Group
menu, career, slots, guide, save, player, combat, equipment, world, missions, hud или all.
Для отдельной диагностики счётчиков оружия используйте -Group hud.
.PARAMETER Changed
Пропускает уже проверенные группы с совпадающими входными данными.
.PARAMETER Plan
Показывает план без запуска игры и без записи файлов.
.PARAMETER StaticOnly
Проверяет только покрытие локали.
.PARAMETER WaitForArmourer
В группе equipment дождаться доступности приказа об отходе, чтобы заработать репутацию
для платной доработки. Увеличивает время проверки до нескольких минут на сторону.
.PARAMETER WaitForDelivery
В группе equipment доставить материалы к новой базе, построить площадки и дождаться
подкрепления и топлива. Проверить заявки на вертолёт и машину до их прибытия.
.PARAMETER CheckGunshop
После проверки equipment за США дополнительно проверить магазин в диагностической
гражданской кампании. В Update 63 кнопка выбора этой кампании скрыта.
.PARAMETER TransportCareer
После equipment за США дополнительно проверить технику в речной флотилии
(river), авиации (air) или построить мастерскую у припаркованной машины (service).
Можно указать несколько сценариев через запятую.
.PARAMETER Runtime
Корень доверенной тестовой копии той же сборки с BepInEx и interop для первого запуска.
.EXAMPLE
./tools/Check-Localization.ps1 -Changed -Plan
.EXAMPLE
./tools/Check-Localization.ps1 -Group menu,career,slots
#>

#requires -Version 7.0
[CmdletBinding()]
param(
    [string[]]$Group = @('all'),
    [ValidateSet('both','us','vc')][string]$Side = 'both',
    [switch]$Changed,
    [switch]$Plan,
    [switch]$StaticOnly,
    [switch]$ForceCoverage,
    [switch]$WaitForArmourer,
    [switch]$WaitForDelivery,
    [switch]$CheckGunshop,
    [ValidateSet('river','air','service')][string[]]$TransportCareer = @(),
    [string]$GamePath = "${env:ProgramFiles(x86)}\Steam\steamapps\common\VietnamWar",
    [string]$Runtime,
    [string]$Inventory,
    [string]$Python
)
$ErrorActionPreference = 'Stop'
if (!$Python) {
    $cmd = Get-Command python -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    $fallback = "$HOME/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe"
    if ($cmd -and $cmd.Source -notlike '*WindowsApps*') { $Python = $cmd.Source }
    elseif (Test-Path -LiteralPath $fallback) { $Python = $fallback }
    else { throw 'Укажите Python 3.10 или новее через -Python.' }
}
$parameters = @('-B', "$PSScriptRoot/LocalizationQA/run.py", '--groups', ($Group -join ','),
    '--side', $Side.ToLowerInvariant(), '--game', $GamePath)
if ($Changed) { $parameters += '--changed' }
if ($Plan) { $parameters += '--plan' }
if ($StaticOnly) { $parameters += '--static' }
if ($ForceCoverage) { $parameters += '--force-coverage' }
if ($WaitForArmourer) { $parameters += '--wait-for-armourer' }
if ($WaitForDelivery) { $parameters += '--wait-for-delivery' }
if ($CheckGunshop) { $parameters += '--check-gunshop' }
foreach ($career in $TransportCareer) { $parameters += '--transport-career', $career.ToLowerInvariant() }
if ($Runtime) { $parameters += @('--runtime', $Runtime) }
if ($Inventory) { $parameters += @('--inventory', $Inventory) }
& $Python @parameters
if ($LASTEXITCODE) { throw "Проверка локализации завершилась с ошибкой ($LASTEXITCODE)." }
