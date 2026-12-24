<#
.SYNOPSIS
    Пуска приложението с примерна база и снима основните екрани чрез UI Automation (за документацията).
.EXAMPLE
    pwsh -File build/screenshots/take-screenshots.ps1 -Exe out\WarehouseErp.exe -Out artifacts\screenshots
#>
param(
    [Parameter(Mandatory)] [string] $Exe,
    [Parameter(Mandatory)] [string] $Out,
    # Само стъпките с такова име (напр. 'Бърза продажба*'); по подразбиране – всички.
    [string] $Only = '*'
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing

$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]
$CT = [System.Windows.Automation.ControlType]
$year = (Get-Date).Year
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$logFile = Join-Path $Out 'log.txt'

function Log([string] $Text) { Write-Host "  $Text"; Add-Content -Path $script:logFile -Value "  $Text" -Encoding utf8 }
function Cond($Property, $Value) { [System.Windows.Automation.PropertyCondition]::new($Property, $Value) }
function All2($A, $B) { [System.Windows.Automation.AndCondition]::new($A, $B) }

function Get-TopWindows {
    @($AE::RootElement.FindAll($TS::Children, (Cond $AE::ProcessIdProperty $script:appPid)))
}

# Всички прозорци на процеса: горните и притежаваните (диалози, MessageBox), които UIA показва като деца.
function Get-AllWindows {
    $result = [System.Collections.Generic.List[object]]::new()
    $queue = [System.Collections.Generic.Queue[object]]::new()
    foreach ($top in Get-TopWindows) { $queue.Enqueue($top) }
    while ($queue.Count -gt 0) {
        $w = $queue.Dequeue()
        $result.Add($w)
        foreach ($child in @($w.FindAll($TS::Children, (Cond $AE::ControlTypeProperty $CT::Window)))) { $queue.Enqueue($child) }
    }
    return $result
}

function Get-Dialogs {
    # Без безименните изскачащи прозорци (подсказки): Esc към тях връща главния прозорец на „Начало“.
    @(Get-AllWindows | Where-Object { $_.Current.Name -and (-not $script:main -or -not [System.Windows.Automation.Automation]::Compare($_, $script:main)) })
}

function Wait-Window([string] $Like, [int] $Seconds = 20) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    do {
        $w = Get-AllWindows | Where-Object { $_.Current.Name -like $Like } | Select-Object -First 1
        if ($w) { return $w }
        Start-Sleep -Milliseconds 500
    } while ((Get-Date) -lt $deadline)
    Log "Няма прозорец '$Like'. Има: $((Get-AllWindows | ForEach-Object { $_.Current.Name }) -join ' | ')"
    return $null
}

function Shot($Window, [string] $Name, [switch] $NoFocus) {
    if (-not $Window) { Log "Пропусната снимка $Name"; return }
    try {
        if (-not $NoFocus) { try { $Window.SetFocus() } catch { } }
        if (-not $NoFocus -and $script:main -and [System.Windows.Automation.Automation]::Compare($Window, $script:main)) {
            # Фокусът върху ред от таблица скрива подсказките, които WPF показва при фокус от клавиатурата.
            $target = $null
            foreach ($grid in @($Window.FindAll($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::DataGrid)))) {
                if ($grid.Current.IsOffscreen) { continue }
                $target = $grid.FindFirst($TS::Children, (Cond $AE::ControlTypeProperty $CT::DataItem))
                if ($target) { break }
            }
            if (-not $target) { $target = $Window.FindFirst($TS::Descendants, (Cond $AE::NameProperty 'Смяна на парола')) }
            if ($target) { try { $target.SetFocus() } catch { } }
        }
        # Мишката встрани, за да не се показват подсказки; без невидимите рамки на Windows (по 7 px отстрани и отдолу).
        [System.Windows.Forms.Cursor]::Position = [System.Drawing.Point]::new(5, [System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Height - 5)
        Start-Sleep -Milliseconds 900
        $b = $Window.Current.BoundingRectangle
        $screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
        $x = [Math]::Max([int]$b.X + 7, 0); $y = [Math]::Max([int]$b.Y, 0)
        $right = [Math]::Min([int]($b.X + $b.Width) - 7, $screen.Width); $bottom = [Math]::Min([int]($b.Y + $b.Height) - 7, $screen.Height - 40)
        $bitmap = [System.Drawing.Bitmap]::new($right - $x, $bottom - $y)
        $g = [System.Drawing.Graphics]::FromImage($bitmap)
        $g.CopyFromScreen($x, $y, 0, 0, $bitmap.Size)
        $path = Join-Path $Out "$Name.png"
        $bitmap.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
        Log "Снимка: $Name ($($bitmap.Width)x$($bitmap.Height))"
        $g.Dispose(); $bitmap.Dispose()
    }
    catch { Log "Снимката $Name не стана: $($_.Exception.Message)" }
}

function Find-Button($Scope, [string] $Name, [int] $Index = 0) {
    $all = @($Scope.FindAll($TS::Descendants, (All2 (Cond $AE::NameProperty $Name) (Cond $AE::ControlTypeProperty $CT::Button))))
    if ($all.Count -le $Index) { return $null }
    return $all[$Index]
}

function Click($Scope, [string] $Name, [int] $Index = 0, [int] $Wait = 2) {
    $b = Find-Button $Scope $Name $Index
    if (-not $b) { Log "Няма бутон '$Name'"; return $false }
    if (-not $b.Current.IsEnabled) { Log "Бутонът '$Name' е неактивен"; return $false }
    $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Seconds $Wait
    return $true
}

function Set-Text($Scope, [string] $Name, [string] $Value) {
    $e = $Scope.FindFirst($TS::Descendants, (All2 (Cond $AE::NameProperty $Name) (Cond $AE::ControlTypeProperty $CT::Edit)))
    if (-not $e) { $e = $Scope.FindFirst($TS::Descendants, (All2 (Cond $AE::AutomationIdProperty $Name) (Cond $AE::ControlTypeProperty $CT::Edit))) }
    if (-not $e) { Log "Няма поле '$Name'"; return }
    $e.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Value)
}

function Type-Into($Scope, [string] $AutomationIdOrName, [string] $Keys) {
    $e = $Scope.FindFirst($TS::Descendants, (Cond $AE::AutomationIdProperty $AutomationIdOrName))
    if (-not $e) { $e = $Scope.FindFirst($TS::Descendants, (Cond $AE::NameProperty $AutomationIdOrName)) }
    if (-not $e) { Log "Няма поле '$AutomationIdOrName'"; return }
    $e.SetFocus()
    Start-Sleep -Milliseconds 300
    [System.Windows.Forms.SendKeys]::SendWait($Keys)
}

function Go([string] $Title) {
    $menu = $script:main.FindFirst($TS::Descendants, (Cond $AE::NameProperty 'Основно меню'))
    foreach ($item in @($menu.FindAll($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::ListItem)))) {
        $text = $item.FindFirst($TS::Descendants, (All2 (Cond $AE::NameProperty $Title) (Cond $AE::ControlTypeProperty $CT::Text)))
        if ($text -or $item.Current.Name -eq $Title) {
            $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
            Start-Sleep -Seconds 3
            return
        }
    }
    Log "Няма меню '$Title'"
}

function Select-Row($Scope, [string] $GridName, [string] $Text) {
    # Скритите екрани (напр. „Начало“) остават в дървото, затова се взимат само видимите таблици.
    $grids = @($Scope.FindAll($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::DataGrid)) | Where-Object { -not $_.Current.IsOffscreen })
    $grid = $grids | Where-Object { $_.Current.Name -eq $GridName } | Select-Object -First 1
    if (-not $grid) { $grid = $grids | Select-Object -First 1 }
    Log "Таблици: $(($grids | ForEach-Object { $_.Current.Name }) -join ', ')" 
    if (-not $grid) { Log "Няма таблица '$GridName'"; return $false }
    $rows = @($grid.FindAll($TS::Children, (Cond $AE::ControlTypeProperty $CT::DataItem)))
    $row = $null
    if ($Text) {
        foreach ($r in $rows) {
            if ($r.FindFirst($TS::Descendants, (Cond $AE::NameProperty $Text))) { $row = $r; break }
        }
        if (-not $row) { Log "Няма ред '$Text' в '$GridName' (редове: $($rows.Count))" }
    }
    if (-not $row -and $rows.Count -gt 0) { $row = $rows[0] }
    if (-not $row) { return $false }
    $row.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    try { $row.SetFocus() } catch { }
    Start-Sleep -Milliseconds 700
    return $true
}

function Select-ListItem($Scope, [string] $ListName, [string] $Text) {
    $list = $Scope.FindFirst($TS::Descendants, (All2 (Cond $AE::NameProperty $ListName) (Cond $AE::ControlTypeProperty $CT::List)))
    if (-not $list) { Log "Няма списък '$ListName'"; return $false }
    foreach ($item in @($list.FindAll($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::ListItem)))) {
        if ($item.Current.Name -eq $Text -or $item.FindFirst($TS::Descendants, (Cond $AE::NameProperty $Text))) {
            $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
            Start-Sleep -Seconds 1
            return $true
        }
    }
    Log "Няма '$Text' в '$ListName'"
    return $false
}

function Select-Tab($Scope, [string] $Name) {
    $tab = $Scope.FindFirst($TS::Descendants, (All2 (Cond $AE::NameProperty $Name) (Cond $AE::ControlTypeProperty $CT::TabItem)))
    if (-not $tab) { Log "Няма раздел '$Name'"; return }
    $tab.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Seconds 2
}

function Close-Dialogs {
    for ($i = 0; $i -lt 4; $i++) {
        $dialogs = @(Get-Dialogs)
        if ($dialogs.Count -eq 0) { return }
        [array]::Reverse($dialogs)
        foreach ($d in $dialogs) {
            try {
                Log "Затварям '$($d.Current.Name)'"
                $answer = $null
                foreach ($n in 'No', 'Не', 'OK', 'Cancel') {
                    $answer = $d.FindFirst($TS::Children, (All2 (Cond $AE::NameProperty $n) (Cond $AE::ControlTypeProperty $CT::Button)))
                    if ($answer) { break }
                }
                if ($answer) { $answer.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
                else { $d.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() }
            }
            catch { Log "Не се затвори: $($_.Exception.Message)" }
            Start-Sleep -Seconds 1
        }
    }
}

function Step([string] $Name, [scriptblock] $Body) {
    if ($Name -notlike $script:Only) { return }
    Write-Host "== $Name"; Add-Content -Path $script:logFile -Value "== $Name" -Encoding utf8
    try { & $Body } catch { Log "ГРЕШКА в '$Name': $($_.Exception.Message)" }
    if ($script:main) { Close-Dialogs }
}

# Резолюция по-голяма от 1024x768, ако сървърът позволява.
try { Set-DisplayResolution -Width 1600 -Height 900 -Force -ErrorAction Stop | Out-Null; Log 'Резолюция 1600x900' } catch { Log "Резолюцията не е сменена: $($_.Exception.Message)" }

$app = Start-Process -FilePath $Exe -PassThru
$script:appPid = $app.Id
$script:main = $null

$login = Wait-Window 'Вход в системата' 90
if (-not $login) { throw 'Прозорецът за вход не се отвори.' }
Start-Sleep -Seconds 2
Shot $login '01-vhod'

Step 'Регистрация' {
    if (Click $login 'Регистрация') {
        Shot (Wait-Window 'Регистрация*' 10) '02-registracia'
        $reg = Wait-Window 'Регистрация*' 2
        if ($reg) { Click $reg 'Отказ' | Out-Null }
    }
}

Step 'Грешна парола' {
    Set-Text $login 'UserNameBox' 'admin'
    Type-Into $login 'PasswordBox' 'gre6na'
    Click $login 'Вход' -Wait 3 | Out-Null
    Shot $login '03-vhod-greshka'
    $box = Get-Dialogs | Where-Object { $_.Current.Name -ne 'Вход в системата' } | Select-Object -First 1
    if ($box) { Shot $box '03b-vhod-greshka-saobshtenie'; $box.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); Start-Sleep 1 }
}

Write-Host '== Вход'
Set-Text $login 'UserNameBox' 'admin'
$pw = $login.FindFirst($TS::Descendants, (Cond $AE::AutomationIdProperty 'PasswordBox'))
$pw.SetFocus()
[System.Windows.Forms.SendKeys]::SendWait('^a{DEL}')
[System.Windows.Forms.SendKeys]::SendWait('Admin12345!')
Start-Sleep 1
Click $login 'Вход' -Wait 3 | Out-Null

$change = Wait-Window 'Смяна на парола' 30
if ($change) {
    Shot $change '04-smiana-parola'
    foreach ($id in 'CurrentBox', 'NewBox', 'ConfirmBox') {
        $box = $change.FindFirst($TS::Descendants, (Cond $AE::AutomationIdProperty $id))
        $box.SetFocus()
        if ($id -eq 'CurrentBox') { [System.Windows.Forms.SendKeys]::SendWait('Admin12345!') } else { [System.Windows.Forms.SendKeys]::SendWait('NewPass2026x') }
    }
    Click $change 'Запис' -Wait 4 | Out-Null
    $info = Get-AllWindows | Where-Object { $_.Current.Name -notlike 'Складова информационна система*' } | Select-Object -First 1
    if ($info) { Log "След смяната: '$($info.Current.Name)'"; [System.Windows.Forms.SendKeys]::SendWait('{ENTER}') }
}

$deadline = (Get-Date).AddSeconds(40)
do {
    $script:main = Get-TopWindows | Where-Object { $_.Current.Name -like 'Складова информационна система*' } | Select-Object -First 1
    if (-not $script:main) { Start-Sleep 1 }
} while (-not $script:main -and (Get-Date) -lt $deadline)
if (-not $script:main) { throw "Главният прозорец не се отвори. Прозорци: $((Get-AllWindows | ForEach-Object { $_.Current.Name }) -join ' | ')" }
$main = $script:main
$main.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Maximized)
Start-Sleep -Seconds 4

Step 'Табло' { Go 'Начало'; Shot $main '05-tablo' }

Step 'Артикули' { Go 'Артикули'; Shot $main '06-artikuli' }
Step 'Търсене' {
    Set-Text $main 'Търсене' 'мляко'
    Start-Sleep -Seconds 2
    Shot $main '07-tarsene'
    Set-Text $main 'Търсене' ''
    Start-Sleep -Seconds 2
}
Step 'Нов артикул' {
    if (Click $main 'Нов (Ins)' -Wait 3) { Shot (Get-Dialogs | Select-Object -First 1) '08-nov-artikul' }
}
Step 'Артикул с партиди' {
    Select-Row $main 'Артикули' 'ART-00001' | Out-Null
    if (Click $main 'Отвори (Enter)' -Wait 3) { Shot (Get-Dialogs | Select-Object -First 1) '09-artikul' }
}
Step 'Импорт' {
    if (Click $main 'Импорт...' -Wait 3) { Shot (Get-Dialogs | Select-Object -First 1) '10-import' }
}
Step 'Етикети' {
    Select-Row $main 'Артикули' 'ART-00004' | Out-Null
    if (Click $main 'Етикети...' -Wait 3) {
        $d = Get-Dialogs | Select-Object -First 1
        if ($d) { Click $d 'Преглед' -Wait 3 | Out-Null }
        Shot $d '11-etiketi'
    }
}

Step 'Контрагенти' { Go 'Контрагенти'; Shot $main '12-kontragenti' }
Step 'Контрагент' {
    Select-Row $main 'Контрагенти' 'Родопа Милк ООД' | Out-Null
    if (Click $main 'Отвори (Enter)' -Wait 3) { Shot (Get-Dialogs | Select-Object -First 1) '13-kontragent' }
}

Step 'Складове' {
    Go 'Складове'
    Select-Row $main 'Складове' 'Основен склад' | Out-Null
    Start-Sleep 2
    Shot $main '14-skladove'
}

Step 'Доставки' { Go 'Доставки'; Shot $main '15-dostavki' }
Step 'Доставка' {
    Select-Row $main 'Документи' "DOS-$year-000005" | Out-Null
    if (Click $main 'Отвори (Enter)' -Wait 4) { Shot (Get-Dialogs | Select-Object -First 1) '16-dostavka' }
}
Step 'Сторнирана доставка' {
    Select-Row $main 'Документи' "DOS-$year-000006" | Out-Null
    if (Click $main 'Отвори (Enter)' -Wait 4) { Shot (Get-Dialogs | Select-Object -First 1) '17-storno' }
}

Step 'Бърза продажба' {
    # Всичко е с клавиатурата, без щракване в полето: проверява и че курсорът е там, където скенерът пише.
    Go 'Продажба'
    Shot $main '17a-prodajba-prazna' -NoFocus
    [System.Windows.Forms.SendKeys]::SendWait('3800002000025{ENTER}')
    [System.Windows.Forms.SendKeys]::SendWait('3800002000025{ENTER}')
    [System.Windows.Forms.SendKeys]::SendWait('3800001000019{ENTER}')
    Start-Sleep -Seconds 2
    [System.Windows.Forms.SendKeys]::SendWait('мляко')
    Start-Sleep -Seconds 2
    Shot $main '17b-prodajba-tarsene' -NoFocus
    [System.Windows.Forms.SendKeys]::SendWait('{DOWN}{ENTER}')
    Start-Sleep -Seconds 1
    Shot $main '17c-prodajba-artikuli' -NoFocus
    [System.Windows.Forms.SendKeys]::SendWait('{F9}')
    Start-Sleep -Seconds 3
    Shot $main '17d-prodajba-zapisana' -NoFocus
}

Step 'Изписвания' { Go 'Изписвания'; Shot $main '18-izpisvania' }
Step 'Продажба FEFO' {
    Select-Row $main 'Документи' "PRD-$year-000002" | Out-Null
    if (Click $main 'Отвори (Enter)' -Wait 4) { Shot (Get-Dialogs | Select-Object -First 1) '19-prodajba-fefo' }
}
Step 'Продажба над наличното' {
    Select-Row $main 'Документи' 'Чернова' | Out-Null
    if (Click $main 'Отвори (Enter)' -Wait 4) {
        $editor = Get-Dialogs | Select-Object -First 1
        Shot $editor '20-chernova'
        if (Click $editor 'Приключи (F9)' -Wait 3) {
            # Потвърждението (MessageBox) е на преден план; бутонът по подразбиране е „Не“, затова Y = „Да“.
            Shot $editor '20b-potvarjdenie' -NoFocus
            [System.Windows.Forms.SendKeys]::SendWait('y')
            Start-Sleep -Seconds 4
            Shot $editor '21-nedostatachna-nalichnost' -NoFocus
            $err = Get-AllWindows | Where-Object { $_.Current.Name -and $_.Current.Name -notlike 'Складова*' -and $_.Current.Name -notlike 'Продажба*' } | Select-Object -First 1
            if ($err) { Log "Съобщение: '$($err.Current.Name)'"; Shot $err '21b-nedostatachna-nalichnost-saobshtenie' -NoFocus }
            [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
            Start-Sleep -Seconds 2
        }
        Click $editor 'Затвори' | Out-Null
        if (Get-Dialogs) { [System.Windows.Forms.SendKeys]::SendWait('n'); Start-Sleep 1; Click $editor 'Затвори' | Out-Null }
    }
}

Step 'Трансфери' { Go 'Трансфери'; Shot $main '22-transferi' }

Step 'Инвентаризации' { Go 'Инвентаризации'; Shot $main '23-inventarizacii' }
Step 'Инвентаризация' {
    Select-Row $main 'Инвентаризации' $null | Out-Null
    if (Click $main 'Отвори (Enter)' -Wait 4) { Shot (Get-Dialogs | Select-Object -First 1) '24-inventarizacia' }
}

Step 'Справки' {
    Go 'Справки'
    $n = 25
    foreach ($report in 'Текуща наличност', 'Оборотна ведомост', 'Наличност по партиди', 'Изтичащи срокове', 'Справка по клиенти') {
        if (Select-ListItem $main 'Справки' $report) {
            Click $main 'Изпълни (F5)' -Wait 4 | Out-Null
            Shot $main ('{0}-spravka-{1}' -f $n, $report.Replace(' ', '-'))
        }
        $n++
    }
}

Step 'Потребители' { Go 'Потребители'; Shot $main '30-potrebiteli' }
Step 'Потребител' {
    Go 'Потребители'
    Select-Row $main 'Потребители' 'mpetrova' | Out-Null
    if (Click $main 'Редакция' -Index 0 -Wait 3) { Shot (Get-Dialogs | Select-Object -First 1) '32-potrebitel' }
}
Step 'Роли' {
    Go 'Потребители'
    Select-Tab $main 'Роли и права'
    Shot $main '31-roli'
    Select-Row $main 'Роли' 'Складов служител' | Out-Null
    $buttons = @($main.FindAll($TS::Descendants, (All2 (Cond $AE::NameProperty 'Редакция') (Cond $AE::ControlTypeProperty $CT::Button))) | Where-Object { -not $_.Current.IsOffscreen })
    Log "Бутони 'Редакция' на екрана: $($buttons.Count)"
    $b = $buttons | Where-Object { $_.Current.IsEnabled } | Select-Object -First 1
    if ($b) { $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 3; Shot (Get-Dialogs | Select-Object -First 1) '31b-rolia' }
}
Step 'Политика за вход' { Go 'Потребители'; Select-Tab $main 'Политика за вход'; Shot $main '32b-politika' }

Step 'Журнал' { Go 'Журнал'; Shot $main '33-jurnal' }
Step 'Проверка на целостта' {
    if (Click $main 'Проверка на целостта' -Wait 5) {
        Shot $main '34-celost'
        $box = Get-Dialogs | Select-Object -First 1
        if ($box) { Shot $box '34b-celost-saobshtenie' }
    }
}

Step 'Настройки' { Go 'Настройки'; Shot $main '35-nastroiki' }
Step 'Архивиране' { Go 'Архивиране'; Shot $main '36-arhivirane' }
Step 'Помощ' { Go 'Помощ'; Shot $main '37-pomosht' }

Step 'Тъмна тема' {
    Click $main 'Тъмна тема' -Wait 2 | Out-Null
    Go 'Начало'
    Shot $main '38-tamna-tema'
    Go 'Доставки'
    Shot $main '39-tamna-tema-dostavki'
}

Write-Host '== Край'
Get-ChildItem $Out -Filter *.png | ForEach-Object { Log $_.Name }
Stop-Process -Id $script:appPid -Force -ErrorAction SilentlyContinue
