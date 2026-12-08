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
      * екранът за вход работи: „Вход“ е неактивен без парола и се активира след въвеждането ѝ, а входът с
        началната парола отваря задължителната смяна на паролата (чрез UI Automation, със снимки на екрана);
      * деинсталирането премахва програмата, но запазва базата.

.EXAMPLE
    pwsh -File build/smoke-test.ps1
.EXAMPLE
    pwsh -File build/smoke-test.ps1 -Installer C:\Temp\WarehouseErp-Setup-1.0.0-win-x64.exe
#>
[CmdletBinding()]
param(
    [string] $Installer,
    [int] $StartupTimeoutSeconds = 120,
    # Папка за снимки на екрана за вход и смяна на парола (по подразбиране artifacts/screenshots).
    [string] $ScreenshotFolder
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

function Find-AppWindow {
    param([int] $ProcessId, [string] $Name, [int] $TimeoutSeconds)
    $condition = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $ProcessId),
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window),
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, $Name))
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    do {
        $window = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if ($window) { return $window }
        Start-Sleep -Milliseconds 500
    } while ((Get-Date) -lt $deadline)
    return $null
}

function Find-Child {
    param([System.Windows.Automation.AutomationElement] $Parent, [System.Windows.Automation.AutomationProperty] $Property, [object] $Value)
    $condition = [System.Windows.Automation.PropertyCondition]::new($Property, $Value)
    return $Parent.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Save-WindowScreenshot {
    param([System.Windows.Automation.AutomationElement] $Window, [string] $Path)
    try {
        $bounds = $Window.Current.BoundingRectangle
        $bitmap = [System.Drawing.Bitmap]::new([int]$bounds.Width, [int]$bounds.Height)
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        $graphics.CopyFromScreen([int]$bounds.X, [int]$bounds.Y, 0, 0, $bitmap.Size)
        $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
        $graphics.Dispose()
        $bitmap.Dispose()
        Write-Host "  Снимка: $Path"
    }
    catch {
        Write-Host "  Снимката не беше направена: $($_.Exception.Message)" -ForegroundColor Yellow
    }
}

function Test-LoginScreen {
    param([System.Diagnostics.Process] $Process, [string] $Folder)
    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
    $automation = [System.Windows.Automation.AutomationElement]

    $login = Find-AppWindow -ProcessId $Process.Id -Name 'Вход в системата' -TimeoutSeconds 60
    Assert-True ([bool]$login) 'Отворен е прозорецът „Вход в системата“'
    if (-not $login) { return }

    $userName = Find-Child $login ($automation::AutomationIdProperty) 'UserNameBox'
    $password = Find-Child $login ($automation::AutomationIdProperty) 'PasswordBox'
    $signIn = Find-Child $login ($automation::NameProperty) 'Вход'
    Assert-True ($userName -and $password -and $signIn) 'Има поле за потребител, поле за парола и бутон „Вход“'
    if (-not ($userName -and $password -and $signIn)) { return }

    Assert-True (-not $signIn.Current.IsEnabled) '„Вход“ е неактивен, докато няма потребител и парола'

    $userName.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('admin')
    # Паролата се въвежда от клавиатурата, както от човек: така се проверява и предаването ѝ към ViewModel-а.
    $password.SetFocus()
    [System.Windows.Forms.SendKeys]::SendWait('Admin12345!')
    $enabled = Wait-Until { $signIn.Current.IsEnabled } 10
    Assert-True $enabled '„Вход“ се активира след въвеждане на потребител и парола'
    Save-WindowScreenshot -Window $login -Path (Join-Path $Folder 'login.png')
    if (-not $enabled) { return }

    $signIn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $change = Find-AppWindow -ProcessId $Process.Id -Name 'Смяна на парола' -TimeoutSeconds 30
    Assert-True ([bool]$change) 'Входът с началната парола отваря задължителната смяна на паролата'
    if ($change) {
        Save-WindowScreenshot -Window $change -Path (Join-Path $Folder 'change-password.png')
        foreach ($id in 'CurrentBox', 'NewBox', 'ConfirmBox') {
            $box = Find-Child $change ($automation::AutomationIdProperty) $id
            $box.SetFocus()
            if ($id -eq 'CurrentBox') { [System.Windows.Forms.SendKeys]::SendWait('Admin12345!') } else { [System.Windows.Forms.SendKeys]::SendWait('NewPass2026x') }
        }
        $save = Find-Child $change ($automation::NameProperty) 'Запис'
        $save.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Seconds 4
        [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
        Start-Sleep -Seconds 8
        $all = [System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $Process.Id))
        foreach ($w in $all) { Write-Host "  window: '$($w.Current.Name)'" }
        $main = $all | Where-Object { $_.Current.Name -like 'Складова информационна система*' } | Select-Object -First 1
        Write-Host "  main window: $([bool]$main)"
        if ($main) {
            Start-Sleep -Seconds 3
            $main.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Maximized)
            Start-Sleep -Seconds 2
            Save-WindowScreenshot -Window $main -Path (Join-Path $Folder 'main.png')
            [System.Windows.Forms.SendKeys]::SendWait('^t')
            Start-Sleep -Seconds 2
            Save-WindowScreenshot -Window $main -Path (Join-Path $Folder 'main-dark.png')
            [System.Windows.Forms.SendKeys]::SendWait('^2')
            Start-Sleep -Seconds 3
            Save-WindowScreenshot -Window $main -Path (Join-Path $Folder 'products-dark.png')
            [System.Windows.Forms.SendKeys]::SendWait('^5')
            Start-Sleep -Seconds 3
            Save-WindowScreenshot -Window $main -Path (Join-Path $Folder 'deliveries-dark.png')
            [System.Windows.Forms.SendKeys]::SendWait('^t')
            Start-Sleep -Seconds 2
            Save-WindowScreenshot -Window $main -Path (Join-Path $Folder 'deliveries.png')
            # Обход на всички модули от менюто и основните диалози.
            $menu = 'Начало','Артикули','Контрагенти','Складове','Доставки','Изписвания','Трансфери','Инвентаризации','Справки','Потребители','Журнал','Настройки','Архивиране','Помощ'
            $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
            $n = 0
            foreach ($title in $menu) {
                $n++
                $text = $main.FindFirst([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.AndCondition]::new(
                    [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, $title),
                    [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
                $item = $text
                while ($item -and $item.Current.ControlType -ne [System.Windows.Automation.ControlType]::ListItem) { $item = $walker.GetParent($item) }
                if (-not $item) { Write-Host "  WALK $title : menu item not found"; continue }
                $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                Start-Sleep -Seconds 3
                $others = [System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $Process.Id)) | Where-Object { $_.Current.Name -notlike 'Складова информационна система*' }
                $extra = $main.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window))
                Write-Host ("  WALK {0} : ok, extra windows: {1} {2}" -f $title, (@($others).Count), (($extra | ForEach-Object { $_.Current.Name }) -join '|'))
                Save-WindowScreenshot -Window $main -Path (Join-Path $Folder ('walk-{0:D2}.png' -f $n))
                foreach ($w in @($extra)) { Save-WindowScreenshot -Window $w -Path (Join-Path $Folder ('walk-{0:D2}-popup.png' -f $n)); [System.Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep -Seconds 1 }
                if ($title -in 'Артикули','Контрагенти','Доставки','Изписвания','Инвентаризации') {
                    [System.Windows.Forms.SendKeys]::SendWait('{INSERT}')
                    Start-Sleep -Seconds 3
                    $dialogs = $main.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window))
                    Write-Host ("  WALK {0} / Нов : {1}" -f $title, (($dialogs | ForEach-Object { $_.Current.Name }) -join '|'))
                    $k = 0
                    foreach ($d in @($dialogs)) { $k++; Save-WindowScreenshot -Window $d -Path (Join-Path $Folder ('walk-{0:D2}-new{1}.png' -f $n, $k)) }
                    for ($i = 0; $i -lt 3; $i++) {
                        $left = $main.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window))
                        if (@($left).Count -eq 0) { break }
                        Write-Host ("  WALK closing: {0}" -f (($left | ForEach-Object { $_.Current.Name }) -join '|'))
                        if ($i -gt 0) { Save-WindowScreenshot -Window @($left)[0] -Path (Join-Path $Folder ('walk-{0:D2}-close{1}.png' -f $n, $i)) }
                        [System.Windows.Forms.SendKeys]::SendWait('{ESC}')
                        Start-Sleep -Seconds 2
                    }
                }
            }
        }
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
if (-not $ScreenshotFolder) {
    $ScreenshotFolder = Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts/screenshots'
}
New-Item -ItemType Directory -Path $ScreenshotFolder -Force | Out-Null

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

Write-Host '3. Екран за вход' -ForegroundColor Cyan
if (-not $app.HasExited) {
    Test-LoginScreen -Process $app -Folder $ScreenshotFolder
}
if ($failures.Count -gt 0) { Show-Logs }
if (-not $app.HasExited) {
    Stop-Process -Id $app.Id -Force
    $app.WaitForExit(30000) | Out-Null
}

# ---------- 3. Деинсталиране ----------
Write-Host '4. Деинсталиране' -ForegroundColor Cyan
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
