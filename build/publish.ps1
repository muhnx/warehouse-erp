<#
.SYNOPSIS
    Публикува „Складова информационна система“ и създава инсталационния пакет.

.DESCRIPTION
    1. Изпълнява всички тестове (освен с -SkipTests).
    2. Публикува приложението self-contained за Windows x64 (профил win-x64) в artifacts\publish\win-x64.
    3. Създава инсталатора с NSIS: artifacts\installer\WarehouseErp-Setup-<версия>-win-x64.exe.
    4. Създава преносим архив (без инсталиране): artifacts\installer\WarehouseErp-<версия>-win-x64-portable.zip.
    5. Записва SHA-256 сумите на файловете в artifacts\installer\SHA256SUMS.txt.

.PARAMETER Version
    Версия във формат X.Y.Z. По подразбиране се взема от Directory.Build.props.

.PARAMETER SkipTests
    Пропуска тестовете (например в CI, където вече са изпълнени).

.EXAMPLE
    pwsh -File build/publish.ps1
.EXAMPLE
    pwsh -File build/publish.ps1 -Version 1.0.1 -SkipTests
#>
[CmdletBinding()]
param(
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string] $Version,
    [switch] $SkipTests
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Invoke-Native {
    param([string] $Description, [scriptblock] $Command)
    Write-Host "==> $Description" -ForegroundColor Cyan
    & $Command
    if ($LASTEXITCODE -ne 0) {
        throw "$Description завърши с код $LASTEXITCODE."
    }
}

function Find-MakeNsis {
    $command = Get-Command 'makensis' -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }

    $candidates = @()
    if (${env:ProgramFiles(x86)}) { $candidates += Join-Path ${env:ProgramFiles(x86)} 'NSIS\makensis.exe' }
    if ($env:ProgramFiles) { $candidates += Join-Path $env:ProgramFiles 'NSIS\makensis.exe' }
    foreach ($candidate in $candidates) {
        if (Test-Path $candidate) { return $candidate }
    }

    throw 'Не е намерен NSIS (makensis). Инсталирайте го с "winget install NSIS.NSIS" или от https://nsis.sourceforge.io и стартирайте отново.'
}

$root = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $root 'WarehouseErp.sln'
$desktopProject = Join-Path $root 'src/Warehouse.Desktop/Warehouse.Desktop.csproj'
$publishDir = Join-Path $root 'artifacts/publish/win-x64'
$outputDir = Join-Path $root 'artifacts/installer'
$nsisScript = Join-Path $root 'installer/WarehouseErp.nsi'

if (-not $Version) {
    [xml] $props = Get-Content (Join-Path $root 'Directory.Build.props') -Raw
    $Version = ($props.Project.PropertyGroup | Where-Object { $_['Version'] } | Select-Object -First 1).Version
    if ($Version -notmatch '^\d+\.\d+\.\d+$') {
        throw "Версията в Directory.Build.props трябва да е във формат X.Y.Z, а е '$Version'."
    }
}
Write-Host "Версия: $Version"

$makensis = Find-MakeNsis

if (-not $SkipTests) {
    Invoke-Native 'Тестове' { dotnet test --solution $solution --configuration Release }
}

if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
Invoke-Native 'Публикуване (self-contained, win-x64)' {
    dotnet publish $desktopProject -p:PublishProfile=win-x64 -p:Version=$Version
}
if (-not (Test-Path (Join-Path $publishDir 'WarehouseErp.exe'))) {
    throw "Публикуването не създаде $publishDir\WarehouseErp.exe."
}

New-Item -ItemType Directory -Path $outputDir -Force | Out-Null
Get-ChildItem $outputDir -File | Remove-Item -Force

Invoke-Native 'Инсталатор (NSIS)' {
    & $makensis -INPUTCHARSET UTF8 "-DVERSION=$Version" "-DPUBLISH_DIR=$publishDir" "-DOUTPUT_DIR=$outputDir" $nsisScript
}

$installer = Join-Path $outputDir "WarehouseErp-Setup-$Version-win-x64.exe"
$portable = Join-Path $outputDir "WarehouseErp-$Version-win-x64-portable.zip"

Write-Host '==> Преносим архив' -ForegroundColor Cyan
Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $portable -CompressionLevel Optimal

Write-Host '==> SHA-256' -ForegroundColor Cyan
$sums = foreach ($file in @($installer, $portable)) {
    $hash = (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $(Split-Path $file -Leaf)"
}
$sums | Set-Content (Join-Path $outputDir 'SHA256SUMS.txt') -Encoding ascii

Write-Host ''
Write-Host 'Готово:' -ForegroundColor Green
Get-ChildItem $outputDir -File | ForEach-Object { '{0,-50} {1,8:N1} MB' -f $_.Name, ($_.Length / 1MB) } | Write-Host
