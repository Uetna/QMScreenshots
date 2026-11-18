<#
    Сборка установщика QM Screenshots (QMScreenshots.msi).
    Установщик не входит в сборку решения и собирается отдельно; перед упаковкой
    автоматически публикуется самодостаточная сборка приложения win-x64.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

# WixToolset.Sdk — это NuGet-SDK. На машинах с несколькими SDK резолвер рабочих нагрузок
# может падать при разрешении такого SDK (см. Directory.Build.props), поэтому отключаем его.
$env:MSBuildEnableWorkloadResolver = 'false'

$project = Join-Path $PSScriptRoot 'QMScreenshots.Installer.wixproj'
dotnet build $project -c $Configuration

if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$msi = Join-Path $PSScriptRoot "bin\x64\$Configuration\QMScreenshots.msi"
Write-Host "Готово: $msi"
