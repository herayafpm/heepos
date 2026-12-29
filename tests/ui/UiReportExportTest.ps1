# Dijalankan sebagai user lokal standar "qa" di Windows Sandbox.
# Memasang HeePOS, membuat akun pemilik, membuka Pengaturan -> Backup, mengatur
# Ekspor Laporan Otomatis, lalu menjalankan Ekspor Laporan Sekarang dan
# memverifikasi file Excel + PDF terbentuk.
param(
    [Parameter(Mandatory = $true)][string]$Installer,
    [Parameter(Mandatory = $true)][string]$ExportFolder
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
. (Join-Path $PSScriptRoot 'UiTestLib.ps1')

$hasil = Join-Path $PSScriptRoot 'hasil-report-export'
$shots = Join-Path $hasil 'screenshots'
New-Item -ItemType Directory -Force -Path $shots | Out-Null
$logPath = Join-Path $hasil 'ui-log.txt'
$checks = New-Object 'System.Collections.Generic.List[object]'
$script:failures = 0
$script:shotSeq = 0
$OwnerUser = 'pemilik'
$OwnerName = 'Budi Santoso'
$OwnerPass = 'HeePos2026'

function Log([string]$Message) {
    $line = "$(Get-Date -Format 'HH:mm:ss.fff') $Message"
    Add-Content -LiteralPath $logPath -Value $line -Encoding UTF8
    Write-Host $line
}
function Check([string]$Name, [bool]$Passed, [string]$Detail = '') {
    $status = if ($Passed) { 'PASS' } else { 'FAIL' }
    $checks.Add([pscustomobject]@{ name = $Name; status = $status; detail = $Detail })
    Log "$status  $Name  $Detail"
    if (-not $Passed) { $script:failures++; throw "CHECK GAGAL: $Name ($Detail)" }
}
function Shot([string]$Label) {
    $script:shotSeq++
    $safe = ($Label -replace '[^A-Za-z0-9\-]+', '-').Trim('-')
    $path = Join-Path $shots ('{0:00}-{1}.png' -f $script:shotSeq, $safe)
    $ok = Save-ScreenImage -Path $path
    Log "shot $safe ok=$ok"
}
function Get-EditElementsSorted([object]$Root) {
    $items = @()
    foreach ($el in @(Get-UiaAll -Root $Root -ControlType ([System.Windows.Automation.ControlType]::Edit))) {
        try {
            $r = $el.Current.BoundingRectangle
            if ($r.Width -gt 10 -and $r.Height -gt 5) { $items += [pscustomobject]@{ El = $el; Top = [int]$r.Top; Left = [int]$r.Left } }
        } catch { }
    }
    return @(@($items | Sort-Object Top, Left) | ForEach-Object { $_.El })
}
function Get-NavButton([object]$MainRoot, [string]$Title) {
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    foreach ($el in @(Get-UiaAll -Root $MainRoot -ControlType ([System.Windows.Automation.ControlType]::Text))) {
        try {
            if ($el.Current.Name -ne $Title) { continue }
            $r = $el.Current.BoundingRectangle
            if ($r.Left -lt 0 -or $r.Left -ge 215 -or $r.Width -le 0 -or $r.Height -le 0) { continue }
            $node = $el
            for ($depth = 0; $depth -lt 6 -and $null -ne $node; $depth++) {
                if ($node.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button) { return $node }
                $node = $walker.GetParent($node)
            }
        } catch { }
    }
    return $null
}
function Open-SidebarIfHidden([object]$MainRoot) {
    foreach ($b in @(Get-UiaAll -Root $MainRoot -ControlType ([System.Windows.Automation.ControlType]::Button))) {
        try {
            $bn = [string]$b.Current.Name
            $bh = [string]$b.Current.HelpText
            if ($bn -match '(?i)menu' -or $bh -match '(?i)menu') {
                Invoke-Element -Element $b
                Log 'sidebar dibuka via Menu'
                Start-Sleep -Milliseconds 500
                return
            }
        } catch { }
    }
}
function Select-Nav([object]$MainRoot, [string]$Title, [int]$TimeoutMs = 8000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $menuTried = $false
    do {
        $node = Get-NavButton -MainRoot $MainRoot -Title $Title
        if ($null -ne $node) {
            try {
                $node.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
                Start-Sleep -Milliseconds 700
                Log "nav '$Title' dipilih"
                return $true
            } catch { }
        }
        if (-not $menuTried -and $sw.ElapsedMilliseconds -gt 400) {
            $menuTried = $true
            if ($null -eq (Get-NavButton -MainRoot $MainRoot -Title 'Beranda')) {
                Open-SidebarIfHidden -MainRoot $MainRoot
                if ($null -ne (Get-NavButton -MainRoot $MainRoot -Title 'Beranda')) { continue }
            }
        }
        Start-Sleep -Milliseconds 200
    } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
    Log "nav '$Title' TIDAK ditemukan"
    return $false
}
function Resolve-StartupPrompts([int]$ProcessId, [IntPtr]$MainHwnd, [int]$TimeoutMs = 20000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $lastEvent = Get-Date
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        $handled = $false
        $wins = @([UiNative]::TopWindows() | Where-Object { $_.Visible -and $_.Pid -eq $ProcessId })
        foreach ($d in @($wins | Where-Object { $_.Class -eq '#32770' })) {
            if ($d.Title -eq 'Pengingat Backup') { [void](Close-DialogButton -Hwnd $d.Handle -Kind NO) }
            else { [void](Close-DialogButton -Hwnd $d.Handle -Kind OK) }
            [void](Wait-WindowGone -Hwnd $d.Handle -TimeoutMs 4000)
            $handled = $true; $lastEvent = Get-Date; Start-Sleep -Milliseconds 700
        }
        foreach ($wiz in @($wins | Where-Object { $_.Class -like 'HwndWrapper*' -and $_.Title -eq 'Amankan Kunci Backup' })) {
            $root = Uia-Root -Hwnd $wiz.Handle
            $btn = Find-UiaByName -Root $root -Name 'Nanti' -TimeoutMs 3000 -ControlType ([System.Windows.Automation.ControlType]::Button)
            if ($null -ne $btn) {
                Invoke-Element -Element $btn
                $handled = $true; $lastEvent = Get-Date; Start-Sleep -Milliseconds 800
            }
        }
        if ($handled) { continue }
        $quiet = ((Get-Date) - $lastEvent).TotalMilliseconds
        if ($quiet -ge 2200 -and [UiNative]::IsWindow($MainHwnd) -and [UiNative]::IsEnabledWindow($MainHwnd)) {
            $busy = @($wins | Where-Object { $_.Class -eq '#32770' -or ($_.Class -like 'HwndWrapper*' -and $_.Title -eq 'Amankan Kunci Backup') })
            if ($busy.Count -eq 0) { return $true }
        }
        Start-Sleep -Milliseconds 200
    }
    return $false
}
function Select-TabItem([object]$Root, [string]$Name) {
    $tab = Find-UiaByName -Root $Root -Name $Name -TimeoutMs 3000 -ControlType ([System.Windows.Automation.ControlType]::TabItem)
    if ($null -ne $tab) {
        try {
            $tab.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
            Start-Sleep -Milliseconds 600
            return $true
        } catch { }
    }
    return $false
}
function Find-EditNearLabel([object]$Root, [string]$Label, [int]$TimeoutMs = 3000) {
    $labelEl = Find-UiaByName -Root $Root -Name $Label -TimeoutMs $TimeoutMs -ControlType ([System.Windows.Automation.ControlType]::Text)
    if ($null -eq $labelEl) { return $null }
    $lr = $labelEl.Current.BoundingRectangle
    $best = $null; $bestScore = [double]::MaxValue
    foreach ($e in @(Get-UiaAll -Root $Root -ControlType ([System.Windows.Automation.ControlType]::Edit))) {
        try {
            $r = $e.Current.BoundingRectangle
            if ($r.Width -le 10 -or $r.Height -le 5) { continue }
            $dy = $r.Top - $lr.Bottom
            if ($dy -lt -25 -or $dy -gt 220) { continue }
            $dx = [Math]::Abs($r.Left - $lr.Left)
            $score = $dy + $dx
            if ($score -lt $bestScore) { $bestScore = $score; $best = $e }
        } catch { }
    }
    if ($null -ne $best) { return $best }
    # Fallback: kontrol dalam StackPanel induk yang sama (mis. field horizontal).
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    $node = $walker.GetParent($labelEl)
    for ($depth = 0; $depth -lt 4 -and $null -ne $node; $depth++) {
        $edits = @(Get-UiaAll -Root $node -ControlType ([System.Windows.Automation.ControlType]::Edit))
        if ($edits.Count -eq 1) { return $edits[0] }
        $node = $walker.GetParent($node)
    }
    return $null
}
function Set-Check([object]$Root, [string]$Name, [bool]$Want) {
    $cb = Find-UiaByName -Root $Root -Name $Name -TimeoutMs 5000 -ControlType ([System.Windows.Automation.ControlType]::CheckBox)
    if ($null -eq $cb) { return $false }
    $pattern = $cb.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    $on = $pattern.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On
    if ($on -ne $Want) { $pattern.Toggle(); Start-Sleep -Milliseconds 250 }
    return ($pattern.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On) -eq $Want
}

$fatal = $null
try {
    $appExe = Join-Path $env:LOCALAPPDATA 'Programs\HeePOS\HeePOS.exe'
    Check 'installer tersedia' (Test-Path -LiteralPath $Installer) $Installer
    [IO.Directory]::CreateDirectory($ExportFolder) | Out-Null
    $install = Start-Process -FilePath $Installer -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/TASKS=' -PassThru -Wait
    Check 'instalasi senyap berhasil' ($install.ExitCode -eq 0) "exit=$($install.ExitCode)"
    Check 'HeePOS.exe terpasang' (Test-Path -LiteralPath $appExe) $appExe

    $app = Start-Process -FilePath $appExe -WorkingDirectory (Split-Path $appExe -Parent) -PassThru
    $auth = Wait-AppWindow -ProcessId $app.Id -Title 'Buat akun pemilik' -TimeoutMs 25000
    Check 'halaman Buat akun pemilik muncul' ($null -ne $auth) ''
    $authRoot = Uia-Root -Hwnd $auth.Handle
    $edits = @(Get-EditElementsSorted $authRoot)
    Check 'form akun pemilik punya 4 isian' ($edits.Count -ge 4) "count=$($edits.Count)"
    $values = @($OwnerUser, $OwnerName, $OwnerPass, $OwnerPass)
    for ($i = 0; $i -lt 4; $i++) { Set-UiaValue -Element $edits[$i] -Value $values[$i] }
    Start-Sleep -Milliseconds 300
    Invoke-Button -Root $authRoot -Name 'Buat akun' -TimeoutMs 5000
    Check 'akun pemilik dibuat' (Wait-WindowGone -Hwnd $auth.Handle -TimeoutMs 8000) ''
    $main = Wait-AppWindow -ProcessId $app.Id -Title 'HeePOS' -Exact -TimeoutMs 15000
    Check 'jendela utama terbuka' ($null -ne $main) ''
    Check 'prompt awal ditangani' (Resolve-StartupPrompts -ProcessId $app.Id -MainHwnd $main.Handle -TimeoutMs 20000) ''
    $mainRoot = Uia-Root -Hwnd $main.Handle
    Check 'buka menu Pengaturan' (Select-Nav -MainRoot $mainRoot -Title 'Pengaturan') ''
    Check 'pilih tab Backup' (Select-TabItem -Root $mainRoot -Name 'Backup') ''
    Shot 'pengaturan-backup'

    $card = Find-UiaRegex -Root $mainRoot -Pattern 'EKSPOR LAPORAN OTOMATIS' -TimeoutMs 8000
    Check 'kartu Ekspor Laporan Otomatis tampil' ($null -ne $card) ''
    Check 'centang aktifkan ekspor laporan otomatis' (Set-Check -Root $mainRoot -Name 'Aktifkan ekspor laporan otomatis' -Want $true) ''
    Check 'centang sertakan PDF ringkasan' (Set-Check -Root $mainRoot -Name 'Sertakan PDF ringkasan di samping Excel' -Want $true) ''

    $folderEdit = Find-EditNearLabel -Root $mainRoot -Label 'Folder tujuan ekspor laporan'
    $intervalEdit = Find-EditNearLabel -Root $mainRoot -Label 'Interval ekspor (menit)'
    $daysEdit = Find-EditNearLabel -Root $mainRoot -Label 'Periode laporan (hari)'
    $keepEdit = Find-EditNearLabel -Root $mainRoot -Label 'Retensi laporan (hari)'
    Check 'field folder ekspor ditemukan' ($null -ne $folderEdit) ''
    Check 'field interval ekspor ditemukan' ($null -ne $intervalEdit) ''
    Check 'field periode ekspor ditemukan' ($null -ne $daysEdit) ''
    Check 'field retensi ekspor ditemukan' ($null -ne $keepEdit) ''
    Set-UiaValue -Element $folderEdit -Value $ExportFolder
    Set-UiaValue -Element $intervalEdit -Value '60'
    Set-UiaValue -Element $daysEdit -Value '1'
    Set-UiaValue -Element $keepEdit -Value '30'
    Start-Sleep -Milliseconds 300
    Invoke-Button -Root $mainRoot -Name 'Simpan Pengaturan Ekspor' -TimeoutMs 5000
    Start-Sleep -Milliseconds 600
    $saved = Find-UiaRegex -Root $mainRoot -Pattern 'Ekspor otomatis aktif setiap 60 menit' -TimeoutMs 5000
    Check 'pengaturan ekspor tersimpan dan status aktif tampil' ($null -ne $saved) ''
    Shot 'ekspor-terkonfigurasi'

    Invoke-Button -Root $mainRoot -Name 'Ekspor Laporan Sekarang' -TimeoutMs 5000
    $dialog = $null
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt 30000 -and $null -eq $dialog) {
        foreach ($d in @([UiNative]::TopWindows() | Where-Object { $_.Visible -and $_.Pid -eq $app.Id -and $_.Class -eq '#32770' })) { $dialog = $d; break }
        if ($null -eq $dialog) { Start-Sleep -Milliseconds 250 }
    }
    Check 'dialog hasil ekspor muncul' ($null -ne $dialog) ''
    $dialogText = Get-DialogText -Hwnd $dialog.Handle
    Log "dialog ekspor: title='$($dialog.Title)' text='$dialogText'"
    Check 'dialog menyebut laporan diekspor' ($dialogText -match 'Laporan diekspor|\.xlsx') $dialogText
    [void](Close-DialogButton -Hwnd $dialog.Handle -Kind OK)
    [void](Wait-WindowGone -Hwnd $dialog.Handle -TimeoutMs 5000)
    Start-Sleep -Milliseconds 500
    $statusLast = Find-UiaRegex -Root $mainRoot -Pattern 'Ekspor terakhir' -TimeoutMs 5000
    Check 'status ekspor terakhir tampil' ($null -ne $statusLast) ''
    Shot 'setelah-ekspor'

    $yesterday = (Get-Date).AddDays(-1).ToString('yyyyMMdd')
    $expectedXlsx = Join-Path $ExportFolder "Laporan-$yesterday-$yesterday.xlsx"
    $expectedPdf = Join-Path $ExportFolder "Laporan-$yesterday-$yesterday.pdf"
    Check 'file Excel laporan terbentuk' (Test-Path -LiteralPath $expectedXlsx) $expectedXlsx
    Check 'file PDF laporan terbentuk' (Test-Path -LiteralPath $expectedPdf) $expectedPdf
    $xlsxHead = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($expectedXlsx), 0, 2)
    $pdfHead = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($expectedPdf), 0, 4)
    Check 'Excel adalah workbook valid (header ZIP)' ($xlsxHead -eq 'PK') $xlsxHead
    Check 'PDF memiliki header PDF valid' ($pdfHead -eq '%PDF') $pdfHead
    Check 'file Excel dan PDF tidak kosong' ((Get-Item -LiteralPath $expectedXlsx).Length -gt 500 -and (Get-Item -LiteralPath $expectedPdf).Length -gt 500) ''

    # Retensi laporan lama.
    $oldReportXlsx = Join-Path $ExportFolder 'Laporan-20200101-20200102.xlsx'
    $oldReportPdf = Join-Path $ExportFolder 'Laporan-20200101-20200102.pdf'
    [IO.File]::WriteAllText($oldReportXlsx, 'laporan lama xlsx')
    [IO.File]::WriteAllText($oldReportPdf, 'laporan lama pdf')
    $oldStamp = (Get-Date).ToUniversalTime().AddDays(-60)
    (Get-Item -LiteralPath $oldReportXlsx).LastWriteTimeUtc = $oldStamp
    (Get-Item -LiteralPath $oldReportPdf).LastWriteTimeUtc = $oldStamp
    Invoke-Button -Root $mainRoot -Name 'Ekspor Laporan Sekarang' -TimeoutMs 5000
    $retDialog = $null
    $swRet = [Diagnostics.Stopwatch]::StartNew()
    while ($swRet.ElapsedMilliseconds -lt 30000 -and $null -eq $retDialog) {
        foreach ($d in @([UiNative]::TopWindows() | Where-Object { $_.Visible -and $_.Pid -eq $app.Id -and $_.Class -eq '#32770' })) { $retDialog = $d; break }
        if ($null -eq $retDialog) { Start-Sleep -Milliseconds 250 }
    }
    Check 'dialog ekspor dengan retensi muncul' ($null -ne $retDialog) ''
    $retText = if ($retDialog) { Get-DialogText -Hwnd $retDialog.Handle } else { '' }
    Log "dialog retensi laporan: title='$($retDialog.Title)' text='$retText'"
    Check 'dialog menyebut 2 file laporan lama dihapus sesuai retensi' ($retText -match '2 file laporan lama dihapus sesuai retensi 30 hari') $retText
    [void](Close-DialogButton -Hwnd $retDialog.Handle -Kind OK)
    [void](Wait-WindowGone -Hwnd $retDialog.Handle -TimeoutMs 5000)
    Check 'file laporan lama dihapus oleh retensi' (-not (Test-Path -LiteralPath $oldReportXlsx) -and -not (Test-Path -LiteralPath $oldReportPdf)) ''
    Check 'file laporan terbaru tetap ada setelah retensi' ((Test-Path -LiteralPath $expectedXlsx) -and (Test-Path -LiteralPath $expectedPdf)) ''
    Shot 'retensi-laporan'

    # Folder tujuan tidak valid (berupa berkas) harus gagal dengan pesan jelas dan tidak menimpa laporan lama.
    $xlsxHashBefore = (Get-FileHash -LiteralPath $expectedXlsx -Algorithm SHA256).Hash
    $blockerFile = Join-Path (Split-Path $ExportFolder -Parent) 'bukan-folder.txt'
    [IO.File]::WriteAllText($blockerFile, 'bukan folder')
    $folderEdit2 = Find-EditNearLabel -Root $mainRoot -Label 'Folder tujuan ekspor laporan'
    Check 'field folder ekspor ditemukan ulang untuk uji gagal' ($null -ne $folderEdit2) ''
    Set-UiaValue -Element $folderEdit2 -Value $blockerFile
    Start-Sleep -Milliseconds 250
    Invoke-Button -Root $mainRoot -Name 'Ekspor Laporan Sekarang' -TimeoutMs 5000
    $failDialog = $null
    $swFail = [Diagnostics.Stopwatch]::StartNew()
    while ($swFail.ElapsedMilliseconds -lt 30000 -and $null -eq $failDialog) {
        foreach ($d in @([UiNative]::TopWindows() | Where-Object { $_.Visible -and $_.Pid -eq $app.Id -and $_.Class -eq '#32770' })) { $failDialog = $d; break }
        if ($null -eq $failDialog) { Start-Sleep -Milliseconds 250 }
    }
    Check 'dialog kegagalan ekspor laporan muncul' ($null -ne $failDialog) ''
    $failText = if ($failDialog) { Get-DialogText -Hwnd $failDialog.Handle } else { '' }
    Log "dialog gagal laporan: title='$($failDialog.Title)' text='$failText'"
    Check 'dialog kegagalan ekspor menjelaskan folder tidak valid' ($failText -match 'Ekspor laporan gagal' -and $failText -match 'folder|berkas|file|direktori|directory|exists') $failText
    [void](Close-DialogButton -Hwnd $failDialog.Handle -Kind OK)
    [void](Wait-WindowGone -Hwnd $failDialog.Handle -TimeoutMs 5000)
    Start-Sleep -Milliseconds 500
    Check 'laporan terbaru tidak terhapus/berubah setelah ekspor gagal' ((Test-Path -LiteralPath $expectedXlsx) -and
        (Get-FileHash -LiteralPath $expectedXlsx -Algorithm SHA256).Hash -eq $xlsxHashBefore) ''
    Shot 'ekspor-laporan-gagal'
    Log 'SEMUA TAHAP SELESAI'
}
catch {
    $fatal = $_.Exception.Message
    Log "FATAL: $fatal"
    try { Shot 'fatal' } catch { }
}
finally {
    $report = [ordered]@{
        date = (Get-Date).ToString('o'); user = (whoami); fatal = $fatal; failures = $script:failures
        totalChecks = $checks.Count; passed = @($checks | Where-Object status -eq 'PASS').Count
        checks = @($checks.ToArray())
    }
    $report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $hasil 'ui-checks.json') -Encoding UTF8
    if ($fatal -or $script:failures -gt 0) { exit 1 }
    exit 0
}
