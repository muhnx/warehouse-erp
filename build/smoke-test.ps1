<#
.SYNOPSIS
    Проверява инсталатора на чист Windows: тиха инсталация, стартиране, деинсталиране.

.DESCRIPTION
    Скриптът е за чист компютър или виртуална машина (използва се и в CI). Изисква администраторски права.
    Отказва да работи, ако програмата вече е инсталирана или има данни в %ProgramData%\WarehouseErp,
    за да не засегне истинска база.

    Проверява:
      * инсталаторът завършва с код 0;
      * файловете, записът в „Инсталирани приложения“, преките пътища и папките на данните;
      * правото за промяна на групата „Потребители“ върху папката на данните;
      * програмата стартира, създава базата и дневника и остава отворена (чака вход);
      * деинсталирането премахва програмата, но запазва базата.

.EXAMPLE
    pwsh -File build/smoke-test.ps1
.EXAMPLE
    pwsh -File build/smoke-test.ps1 -Installer C:\Temp\WarehouseErp-Setup-1.0.0-win-x64.exe
#>
[CmdletBinding()]
param(
    [string] $Installer,
    [int] $StartupTimeoutSeconds = 120
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$appName = 'Складова информационна система'
$installDir = Join-Path $env:ProgramFiles 'WarehouseErp'
$exe = Join-Path $installDir 'WarehouseErp.exe'
$uninstaller = Join-Path $installDir 'uninstall.exe'
$uninstallKey = 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\WarehouseErp'
$dataRoot = Join-Path $env:ProgramData 'WarehouseErp'
$database = Join-Path $dataRoot 'Data\warehouse.db'
$startMenuShortcut = Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\$appName.lnk"
$desktopShortcut = Join-Path $env:PUBLIC "Desktop\$appName.lnk"
$userData = Join-Path $env:LOCALAPPDATA 'WarehouseErp'
$failures = [System.Collections.Generic.List[string]]::new()

function Assert-True {
    param([bool] $Condition, [string] $Message)
    if ($Condition) {
        Write-Host "  [OK]    $Message" -ForegroundColor Green
    }
    else {
        Write-Host "  [ГРЕШКА] $Message" -ForegroundColor Red
        $failures.Add($Message)
    }
}

function Wait-Until {
    param([scriptblock] $Condition, [int] $TimeoutSeconds)
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        if (& $Condition) { return $true }
        Start-Sleep -Seconds 1
    }
    return [bool](& $Condition)
}

function Show-Logs {
    $startupError = Join-Path $userData 'startup-error.log'
    if (Test-Path $startupError) {
        Write-Host '--- startup-error.log ---'
        Get-Content $startupError | Write-Host
    }
    Get-ChildItem (Join-Path $userData 'Logs') -Filter '*.log' -ErrorAction SilentlyContinue | ForEach-Object {
        Write-Host "--- $($_.Name) ---"
        Get-Content $_.FullName -Tail 50 | Write-Host
    }
}

# ---------- Предварителни проверки ----------
$principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Стартирайте скрипта с администраторски права.'
}
if ((Test-Path $uninstallKey) -or (Test-Path $dataRoot)) {
    throw "Програмата вече е инсталирана или има данни в $dataRoot. Скриптът е само за чист компютър."
}
if (-not $Installer) {
    $root = Split-Path -Parent $PSScriptRoot
    $found = Get-ChildItem (Join-Path $root 'artifacts/installer') -Filter 'WarehouseErp-Setup-*-win-x64.exe' -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $found) { throw 'Не е намерен инсталатор. Изпълнете първо build/publish.ps1 или задайте -Installer.' }
    $Installer = $found.FullName
}
Write-Host "Инсталатор: $Installer"

# ---------- 1. Тиха инсталация ----------
Write-Host '1. Инсталиране' -ForegroundColor Cyan
$setup = Start-Process -FilePath $Installer -ArgumentList '/S' -Wait -PassThru
Assert-True ($setup.ExitCode -eq 0) "Инсталаторът завършва с код 0 (получен $($setup.ExitCode))"
Assert-True (Test-Path $exe) "Има $exe"
Assert-True (Test-Path $uninstaller) "Има $uninstaller"
Assert-True (Test-Path (Join-Path $installDir 'e_sqlite3.dll')) 'Има собствената библиотека на SQLite (e_sqlite3.dll)'
Assert-True (Test-Path (Join-Path $installDir 'appsettings.json')) 'Има appsettings.json'
Assert-True (Test-Path $uninstallKey) 'Има запис в „Инсталирани приложения“'
if (Test-Path $uninstallKey) {
    $entry = Get-ItemProperty $uninstallKey
    Assert-True ($entry.DisplayName -eq $appName) "Името в „Инсталирани приложения“ е „$appName“"
    Assert-True ([bool]$entry.DisplayVersion) "Версия в „Инсталирани приложения“: $($entry.DisplayVersion)"
}
Assert-True (Test-Path $startMenuShortcut) 'Има пряк път в менюто „Старт“'
Assert-True (Test-Path $desktopShortcut) 'Има пряк път на работния плот'
foreach ($folder in 'Data', 'Backups', 'Images') {
    Assert-True (Test-Path (Join-Path $dataRoot $folder)) "Има папка $dataRoot\$folder"
}
$usersSid = [Security.Principal.SecurityIdentifier]::new('S-1-5-32-545')
$usersCanModify = (Get-Acl $dataRoot).Access | Where-Object {
    $_.AccessControlType -eq 'Allow' -and
    $_.IdentityReference.Translate([Security.Principal.SecurityIdentifier]) -eq $usersSid -and
    ($_.FileSystemRights -band [Security.AccessControl.FileSystemRights]::Modify) -eq [Security.AccessControl.FileSystemRights]::Modify
}
Assert-True ([bool]$usersCanModify) 'Групата „Потребители“ има право за промяна върху папката на данните'

# ---------- 2. Стартиране ----------
Write-Host '2. Стартиране' -ForegroundColor Cyan
$app = Start-Process -FilePath $exe -PassThru
$databaseCreated = Wait-Until { (Test-Path $database) -or $app.HasExited } $StartupTimeoutSeconds
Assert-True ($databaseCreated -and (Test-Path $database)) "Базата е създадена: $database"
Start-Sleep -Seconds 5
Assert-True (-not $app.HasExited) 'Програмата остава отворена (чака вход)'
Assert-True (-not (Test-Path (Join-Path $userData 'startup-error.log'))) 'Няма грешка при стартиране'
Assert-True ([bool](Get-ChildItem (Join-Path $userData 'Logs') -Filter 'warehouse-*.log' -ErrorAction SilentlyContinue)) 'Дневникът е създаден'
if ($failures.Count -gt 0) { Show-Logs }
if (-not $app.HasExited) {
    Stop-Process -Id $app.Id -Force
    $app.WaitForExit(30000) | Out-Null
}

# ---------- 3. Деинсталиране ----------
Write-Host '3. Деинсталиране' -ForegroundColor Cyan
# Деинсталаторът на NSIS се копира във временна папка и връща управлението веднага, затова се изчаква резултатът.
Start-Process -FilePath $uninstaller -ArgumentList '/S' -Wait | Out-Null
$removed = Wait-Until { -not (Test-Path $exe) -and -not (Test-Path $uninstallKey) } 120
Assert-True $removed 'Програмата и записът в „Инсталирани приложения“ са премахнати'
Assert-True (-not (Test-Path $installDir)) "Папката $installDir е изтрита"
Assert-True (-not (Test-Path $startMenuShortcut)) 'Прекият път в менюто „Старт“ е премахнат'
Assert-True (-not (Test-Path $desktopShortcut)) 'Прекият път на работния плот е премахнат'
Assert-True (Test-Path $database) 'Базата данни е запазена след деинсталиране'

Write-Host ''
if ($failures.Count -gt 0) {
    Write-Host "Неуспешни проверки: $($failures.Count)" -ForegroundColor Red
    exit 1
}
Write-Host 'Всички проверки са успешни.' -ForegroundColor Green
