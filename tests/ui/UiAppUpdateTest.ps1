# Dijalankan sebagai user lokal standar "qa" di Windows Sandbox.
# Skenario: pasang versi lama, buat akun pemilik, buka Pengaturan -> Tentang,
# periksa pembaruan dari GitHub Releases, pasang pembaruan, tunggu installer
# senyap + aplikasi terbuka kembali, lalu login dan verifikasi versi baru.
param(
    [string]$OldVersion = '1.12.0',
    [Parameter(Mandatory = $true)][string]$NewVersion,
    [ValidateSet('GitHub', 'Folder')][string]$SourceMode = 'GitHub',
    [string]$UpdateFolder = ''
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
. (Join-Path $PSScriptRoot 'UiTestLib.ps1')

$hasil = Join-Path $PSScriptRoot 'hasil-update'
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
function Assert-Text([object]$Root, [string]$Pattern, [string]$Label, [int]$TimeoutMs = 8000) {
    $el = Find-UiaRegex -Root $Root -Pattern $Pattern -TimeoutMs $TimeoutMs
    $detail = "pola=$Pattern"
    if ($null -ne $el) { try { $detail += " cocok='$($el.Current.Name)'" } catch { } }
    Check $Label ($null -ne $el) $detail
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
function Find-EditNearLabel([object]$Root, [string]$Label, [int]$TimeoutMs = 4000) {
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
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    $node = $walker.GetParent($labelEl)
    for ($depth = 0; $depth -lt 4 -and $null -ne $node; $depth++) {
        $edits = @(Get-UiaAll -Root $node -ControlType ([System.Windows.Automation.ControlType]::Edit))
        if ($edits.Count -eq 1) { return $edits[0] }
        $node = $walker.GetParent($node)
    }
    return $null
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
    $groups = @{
        'Produk' = 'Inventaris'; 'Stok' = 'Inventaris'; 'Opname' = 'Inventaris'
        'Kedaluwarsa' = 'Inventaris'; 'Lokasi Stok' = 'Inventaris'
        'Member' = 'Penjualan'; 'Promo & Member' = 'Penjualan'
        'Grosir & Promo' = 'Penjualan'; 'Label Harga' = 'Penjualan'
        'Pembelian' = 'Operasional'; 'Data & Ekspor' = 'Operasional'; 'Sinkronisasi' = 'Operasional'
    }
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $expanded = $false; $menuTried = $false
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
        if (-not $expanded -and $groups.ContainsKey($Title)) {
            $groupButton = Get-NavButton -MainRoot $MainRoot -Title $groups[$Title]
            if ($null -ne $groupButton) {
                try {
                    $expanded = $true
                    $groupButton.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
                    Start-Sleep -Milliseconds 450
                    continue
                } catch { }
            }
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
            $text = Get-DialogText -Hwnd $d.Handle
            Log "dialog native title='$($d.Title)' text='$text'"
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
                Log 'wizard kunci backup -> Nanti'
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
function Wait-OwnerLogin([int]$ProcessId) {
    $login = Wait-AppWindow -ProcessId $ProcessId -Title 'Masuk operator' -TimeoutMs 20000
    Check 'halaman Masuk operator tampil' ($null -ne $login) ''
    $lroot = Uia-Root -Hwnd $login.Handle
    $ledits = @(Get-EditElementsSorted $lroot)
    Check 'form login punya 2 isian' ($ledits.Count -ge 2) "count=$($ledits.Count)"
    Set-UiaValue -Element $ledits[0] -Value $OwnerUser
    Set-UiaValue -Element $ledits[1] -Value $OwnerPass
    Start-Sleep -Milliseconds 250
    Invoke-Button -Root $lroot -Name 'Masuk' -TimeoutMs 5000
    $gone = Wait-WindowGone -Hwnd $login.Handle -TimeoutMs 8000
    Check 'login pemilik berhasil' $gone ''
    $main = Wait-AppWindow -ProcessId $ProcessId -Title 'HeePOS' -Exact -TimeoutMs 15000
    Check 'jendela utama terbuka' ($null -ne $main) ''
    $ok = Resolve-StartupPrompts -ProcessId $ProcessId -MainHwnd $main.Handle -TimeoutMs 20000
    Check 'prompt awal ditangani' $ok ''
    return $main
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
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    foreach ($el in @(Get-UiaAll -Root $Root -ControlType ([System.Windows.Automation.ControlType]::Text))) {
        try {
            if ($el.Current.Name -ne $Name) { continue }
            $node = $el
            for ($depth = 0; $depth -lt 5 -and $null -ne $node; $depth++) {
                if ($node.Current.ControlType -eq [System.Windows.Automation.ControlType]::TabItem) {
                    $node.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                    Start-Sleep -Milliseconds 600
                    return $true
                }
                $node = $walker.GetParent($node)
            }
        } catch { }
    }
    Log "tab '$Name' tidak ditemukan"
    return $false
}
function Wait-Dialog([int]$ProcessId, [int]$TimeoutMs = 60000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        $dialogs = @([UiNative]::TopWindows() | Where-Object { $_.Visible -and $_.Pid -eq $ProcessId -and $_.Class -eq '#32770' })
        if ($dialogs.Count -gt 0) { return $dialogs[0] }
        Start-Sleep -Milliseconds 250
    } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
    return $null
}

$oldEsc = [regex]::Escape($OldVersion)
$newEsc = [regex]::Escape($NewVersion)
$fatal = $null
$appPid = 0
$mainHwnd = [IntPtr]::Zero
try {
    $appExe = Join-Path $env:LOCALAPPDATA 'Programs\HeePOS\HeePOS.exe'
    $setupOld = Join-Path $PSScriptRoot "HeePOS-Setup-$OldVersion.exe"
    Check "installer $OldVersion tersedia" (Test-Path -LiteralPath $setupOld) $setupOld
    Log "instal $OldVersion senyap..."
    $install = Start-Process -FilePath $setupOld -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/TASKS=' -PassThru -Wait
    Check "instal $OldVersion exit 0" ($install.ExitCode -eq 0) "exit=$($install.ExitCode)"
    Check "HeePOS.exe $OldVersion terpasang" (Test-Path -LiteralPath $appExe) $appExe
    $verOld = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($appExe)
    Check "versi terpasang $OldVersion" ($verOld.FileVersion -like "$OldVersion*") "FileVersion=$($verOld.FileVersion)"

    $app = Start-Process -FilePath $appExe -WorkingDirectory (Split-Path $appExe -Parent) -PassThru
    $appPid = $app.Id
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
    Check 'jendela utama lama terbuka' ($null -ne $main) ''
    $mainHwnd = $main.Handle
    Check 'prompt awal lama ditangani' (Resolve-StartupPrompts -ProcessId $app.Id -MainHwnd $main.Handle -TimeoutMs 20000) ''
    $mainRoot = Uia-Root -Hwnd $main.Handle
    Assert-Text -Root $mainRoot -Pattern "Versi $oldEsc" -Label "label versi lama $OldVersion tampil" -TimeoutMs 8000

    Check 'buka menu Pengaturan' (Select-Nav -MainRoot $mainRoot -Title 'Pengaturan') ''
    Shot 'pengaturan-awal'
    Check 'pilih tab Tentang' (Select-TabItem -Root $mainRoot -Name 'Tentang') ''
    $updateText = Find-UiaRegex -Root $mainRoot -Pattern 'PEMBARUAN APLIKASI' -TimeoutMs 8000
    Check 'kartu Pembaruan Aplikasi tampil' ($null -ne $updateText) ''
    $github = Find-UiaByName -Root $mainRoot -Name 'Ambil pembaruan langsung dari GitHub Releases' -TimeoutMs 5000 -ControlType ([System.Windows.Automation.ControlType]::CheckBox)
    Check 'opsi GitHub Releases tersedia' ($null -ne $github) ''
    if ($SourceMode -eq 'Folder') {
        Check 'folder sumber pembaruan tersedia' (-not [string]::IsNullOrWhiteSpace($UpdateFolder) -and (Test-Path -LiteralPath $UpdateFolder -PathType Container)) $UpdateFolder
        $state = $github.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
        if ($state -ne [System.Windows.Automation.ToggleState]::Off) {
            $github.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
            Start-Sleep -Milliseconds 400
        }
        Check 'sumber GitHub nonaktif untuk mode folder' ($github.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq [System.Windows.Automation.ToggleState]::Off) ''
        $folderEdit = Find-EditNearLabel -Root $mainRoot -Label 'Folder sumber pembaruan (mode folder lokal)' -TimeoutMs 5000
        Check 'field folder sumber pembaruan ditemukan' ($null -ne $folderEdit) ''
        if ($null -ne $folderEdit) { Set-UiaValue -Element $folderEdit -Value $UpdateFolder }
        Start-Sleep -Milliseconds 300
        $folderValue = ''
        if ($null -ne $folderEdit) { try { $folderValue = [string]$folderEdit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value } catch { } }
        Check 'jalur folder sumber pembaruan terisi' ($folderValue -eq $UpdateFolder) $folderValue
        Invoke-Button -Root $mainRoot -Name 'Simpan Pengaturan Pembaruan' -TimeoutMs 5000
        $savedText = Find-UiaRegex -Root $mainRoot -Pattern 'Pengaturan pembaruan disimpan' -TimeoutMs 5000
        Check 'pengaturan sumber folder disimpan' ($null -ne $savedText) ''
        Shot 'tentang-sumber-folder'
    }
    else {
        $state = $github.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
        if ($state -ne [System.Windows.Automation.ToggleState]::On) {
            $github.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
            Start-Sleep -Milliseconds 400
        }
        Check 'sumber GitHub Releases aktif' ($github.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On) ''
        $repoEdit = $null
        foreach ($e in @(Get-UiaAll -Root $mainRoot -ControlType ([System.Windows.Automation.ControlType]::Edit))) {
            try {
                if ($e.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -eq 'herayafpm/heepos') { $repoEdit = $e; break }
            } catch { }
        }
        if ($null -eq $repoEdit) {
            $allEdits = @(Get-EditElementsSorted $mainRoot)
            if ($allEdits.Count -gt 0) {
                Set-UiaValue -Element $allEdits[0] -Value 'herayafpm/heepos'
                $repoEdit = $allEdits[0]
            }
        }
        Check 'repositori GitHub herayafpm/heepos terpasang' ($null -ne $repoEdit) ''
        Shot 'tentang-siap-periksa'
    }

    Log 'klik Periksa Pembaruan'
    Invoke-Button -Root $mainRoot -Name 'Periksa Pembaruan' -TimeoutMs 5000
    $dlg = Wait-Dialog -ProcessId $app.Id -TimeoutMs 60000
    $dlgText = if ($null -ne $dlg) { Get-DialogText -Hwnd $dlg.Handle } else { '' }
    Log "dialog cek: title='$($dlg.Title)' text='$dlgText'"
    Check 'dialog pemeriksaan pembaruan muncul' ($null -ne $dlg) ''
    Check "pembaruan $NewVersion terdeteksi" ($dlgText -match "Pembaruan $newEsc tersedia" -and $dlgText -match "Versi baru: $newEsc") $dlgText
    [void](Close-DialogButton -Hwnd $dlg.Handle -Kind OK)
    [void](Wait-WindowGone -Hwnd $dlg.Handle -TimeoutMs 5000)
    Start-Sleep -Milliseconds 500
    Shot 'pembaruan-tersedia'
    $status = Find-UiaRegex -Root $mainRoot -Pattern "Pembaruan $newEsc tersedia" -TimeoutMs 5000
    Check 'status pembaruan tersedia tampil' ($null -ne $status) ''
    $notes = Find-UiaRegex -Root $mainRoot -Pattern '(?i)skema 22|ekspor laporan|hardening LAN|laporan konsolidasi' -TimeoutMs 5000
    Check 'catatan rilis baru tampil' ($null -ne $notes) ''

    Log 'klik Pasang Pembaruan'
    Invoke-Button -Root $mainRoot -Name 'Pasang Pembaruan' -TimeoutMs 5000
    $confirm = Wait-Dialog -ProcessId $app.Id -TimeoutMs 15000
    $confirmText = if ($null -ne $confirm) { Get-DialogText -Hwnd $confirm.Handle } else { '' }
    Log "dialog konfirmasi: title='$($confirm.Title)' text='$confirmText'"
    Check 'konfirmasi pasang pembaruan muncul' ($null -ne $confirm -and $confirmText -match "Pasang pembaruan $newEsc\?") $confirmText
    [void](Close-DialogButton -Hwnd $confirm.Handle -Kind YES)
    [void](Wait-WindowGone -Hwnd $confirm.Handle -TimeoutMs 5000)

    $applyInfoSeen = $false
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt 300000 -and -not $applyInfoSeen) {
        $d = Wait-Dialog -ProcessId $app.Id -TimeoutMs 1000
        if ($null -ne $d) {
            $text = Get-DialogText -Hwnd $d.Handle
            $buttons = [UiNative]::DialogButtonTexts($d.Handle)
            Log "dialog unduh/pasang: title='$($d.Title)' text='$text' buttons=$buttons"
            if ($text -match 'Gagal memasang|gagal diunduh|tidak cocok|tidak dapat terhubung') {
                Check 'unduh dan pasang pembaruan berhasil' $false "text=$text"
            }
            if ($text -match 'Installer pembaruan sedang dijalankan') {
                [void](Close-DialogButton -Hwnd $d.Handle -Kind OK)
                $applyInfoSeen = $true
                [void](Wait-WindowGone -Hwnd $d.Handle -TimeoutMs 5000)
                break
            }
            if ($buttons -match 'Ya') { [void](Close-DialogButton -Hwnd $d.Handle -Kind YES) }
            else { [void](Close-DialogButton -Hwnd $d.Handle -Kind OK) }
            Start-Sleep -Milliseconds 400
        }
    }
    Check 'dialog installer sedang dijalankan tampil' $applyInfoSeen ''

    $oldGone = $false
    $sw2 = [Diagnostics.Stopwatch]::StartNew()
    while ($sw2.ElapsedMilliseconds -lt 30000) {
        if ($null -eq (Get-Process -Id $app.Id -ErrorAction SilentlyContinue)) { $oldGone = $true; break }
        Start-Sleep -Milliseconds 250
    }
    Check 'aplikasi lama ditutup untuk update' $oldGone ''

    $newProcess = $null
    $sw3 = [Diagnostics.Stopwatch]::StartNew()
    while ($sw3.ElapsedMilliseconds -lt 180000) {
        $candidates = @(Get-Process -Name HeePOS -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne $app.Id })
        if ($candidates.Count -gt 0) { $newProcess = $candidates[0]; break }
        Start-Sleep -Milliseconds 500
    }
    Check 'aplikasi baru dijalankan installer' ($null -ne $newProcess) ''
    $appPid = $newProcess.Id
    $verNew = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($appExe)
    Check "versi terpasang setelah update $NewVersion" ($verNew.FileVersion -like "$NewVersion*") "FileVersion=$($verNew.FileVersion) Product=$($verNew.ProductVersion)"
    $loginMain = Wait-OwnerLogin -ProcessId $appPid
    $mainHwnd = $loginMain.Handle
    $newRoot = Uia-Root -Hwnd $loginMain.Handle
    Open-SidebarIfHidden -MainRoot $newRoot
    Assert-Text -Root $newRoot -Pattern "Versi $newEsc" -Label "label versi baru $NewVersion tampil" -TimeoutMs 8000
    Assert-Text -Root $newRoot -Pattern 'Budi Santoso' -Label 'akun pemilik bertahan setelah update dalam aplikasi' -TimeoutMs 5000
    Shot 'setelah-update'
    Log 'SEMUA TAHAP SELESAI'
}
catch {
    $fatal = $_.Exception.Message
    Log "FATAL: $fatal"
    try { Shot 'fatal' } catch { }
}
finally {
    $report = [ordered]@{
        date = (Get-Date).ToString('o'); oldVersion = $OldVersion; newVersion = $NewVersion
        sourceMode = $SourceMode; updateFolder = $(if ($SourceMode -eq 'Folder') { $UpdateFolder } else { '' })
        user = (whoami); fatal = $fatal; failures = $script:failures
        totalChecks = $checks.Count; passed = @($checks | Where-Object status -eq 'PASS').Count
        checks = @($checks.ToArray())
    }
    $report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $hasil 'ui-checks.json') -Encoding UTF8
    if ($fatal) { exit 1 }
    if ($script:failures -gt 0) { exit 1 }
    exit 0
}
