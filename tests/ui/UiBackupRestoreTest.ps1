# Dijalankan sebagai user lokal standar "qa" di Windows Sandbox.
# Memasang HeePOS, membuat akun pemilik, mengatur folder backup + salin otomatis
# ke folder tujuan, membuat backup, mengubah nama toko, lalu memulihkan backup
# lewat Pengaturan -> Backup dan memverifikasi data kembali setelah login ulang.
param(
    [Parameter(Mandatory = $true)][string]$Installer,
    [Parameter(Mandatory = $true)][string]$BackupFolder,
    [Parameter(Mandatory = $true)][string]$DestinationFolder,
    [string]$LegacyBackupFile = ''
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
. (Join-Path $PSScriptRoot 'UiTestLib.ps1')

$hasil = Join-Path $PSScriptRoot 'hasil-backup-restore'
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
function Select-Nav([object]$MainRoot, [string]$Title, [int]$TimeoutMs = 8000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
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
function Wait-ProcessDialog([int]$ProcessId, [int]$TimeoutMs = 15000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        foreach ($d in @([UiNative]::TopWindows() | Where-Object { $_.Visible -and $_.Pid -eq $ProcessId -and $_.Class -eq '#32770' })) {
            return $d
        }
        Start-Sleep -Milliseconds 250
    } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
    return $null
}
function Submit-FileDialog([IntPtr]$Hwnd, [string]$Path, [string]$ActionPattern) {
    $root = Uia-Root -Hwnd $Hwnd
    $all = Get-UiaAll -Root $root
    $edit = $null
    $combo = $null
    foreach ($el in $all) {
        try {
            $aid = [string]$el.Current.AutomationId
            $ct = [string]$el.Current.ControlType.ProgrammaticName
            $name = [string]$el.Current.Name
            if ($ct -match 'ComboBox') {
                if ($aid -eq '1148' -or $aid -eq '1001' -or $name -match '(?i)file name|nama berkas') { $combo = $el }
            }
            if ($aid -eq '1148' -or $aid -eq '1001') {
                if ($ct -match 'Edit') { $edit = $el; break }
                $desc = @(Get-UiaAll -Root $el -ControlType ([System.Windows.Automation.ControlType]::Edit))
                if ($desc.Count -gt 0) { $edit = $desc[0]; break }
            }
        } catch { }
    }
    if ($null -eq $edit) {
        foreach ($el in $all) {
            try {
                $name = [string]$el.Current.Name
                $ct = [string]$el.Current.ControlType.ProgrammaticName
                if ($ct -match 'Edit' -and $name -match '(?i)file name|nama berkas|nama file') { $edit = $el; break }
            } catch { }
        }
    }
    if ($null -ne $combo) {
        try {
            Set-UiaValue -Element $combo -Value $Path
            Start-Sleep -Milliseconds 300
            Log "filedlg combo nilai='$($combo.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value)'"
            $action = Find-UiaRegex -Root $root -Pattern $ActionPattern -TimeoutMs 1500 -ControlType ([System.Windows.Automation.ControlType]::Button)
            if ($null -ne $action) { Invoke-Element -Element $action; return }
        } catch { Log "filedlg combo gagal: $($_.Exception.Message)" }
    }
    if ($null -eq $edit) {
        try {
            [System.Windows.Forms.Clipboard]::SetText($Path)
            [UiNative]::Activate($Hwnd)
            Start-Sleep -Milliseconds 200
            [System.Windows.Forms.SendKeys]::SendWait('%n')
            Start-Sleep -Milliseconds 150
            [System.Windows.Forms.SendKeys]::SendWait('^a')
            [System.Windows.Forms.SendKeys]::SendWait('^v')
            Start-Sleep -Milliseconds 250
            [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
            Log 'filedlg memakai keyboard Alt+N + tempel path'
            return
        } catch { Log "filedlg keyboard gagal: $($_.Exception.Message)" }
        $edits = @($all | Where-Object { try { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Edit } catch { $false } })
        Log ("filedlg edits=" + (($edits | ForEach-Object { try { "$($_.Current.AutomationId)/$($_.Current.Name)" } catch { '?' } }) -join ' | '))
        if ($edits.Count -gt 0) { $edit = $edits[$edits.Count - 1] }
    }
    if ($null -eq $edit) { throw 'Edit nama berkas pada dialog berkas tidak ditemukan.' }
    Log "filedlg memakai edit aid='$($edit.Current.AutomationId)' name='$($edit.Current.Name)'"
    Set-UiaValue -Element $edit -Value $Path
    Start-Sleep -Milliseconds 300
    Log "filedlg nilai='$($edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value)'"
    $action = Find-UiaRegex -Root $root -Pattern $ActionPattern -TimeoutMs 1500 -ControlType ([System.Windows.Automation.ControlType]::Button)
    if ($null -ne $action) {
        try { Invoke-Element -Element $action; return } catch { }
    }
    [UiNative]::Activate($Hwnd)
    [UiNative]::SendKey(0x0D)
}
function Submit-RestoreFileDialog([IntPtr]$Hwnd, [string]$Path) {
    Submit-FileDialog -Hwnd $Hwnd -Path $Path -ActionPattern '^(Open|Buka|&Open|&Buka)$'
}
function Submit-SaveFileDialog([IntPtr]$Hwnd, [string]$Path) {
    Submit-FileDialog -Hwnd $Hwnd -Path $Path -ActionPattern '^(Save|Simpan|&Save|&Simpan)$'
}
function Wait-MatchingDialog([int]$ProcessId, [scriptblock]$Predicate, [int]$TimeoutMs = 15000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        foreach ($d in @([UiNative]::TopWindows() | Where-Object { $_.Visible -and $_.Pid -eq $ProcessId -and $_.Class -eq '#32770' })) {
            $buttons = [UiNative]::DialogButtonTexts($d.Handle)
            $ok = $false
            try { $ok = [bool](& $Predicate $d $buttons) } catch { }
            if ($ok) { return $d }
        }
        Start-Sleep -Milliseconds 250
    } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
    return $null
}
function Start-AppInstance([string]$DataDir) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $script:appExe
    $psi.WorkingDirectory = Split-Path $script:appExe -Parent
    $psi.UseShellExecute = $false
    $psi.EnvironmentVariables['HEEPOS_DATA'] = $DataDir
    return [System.Diagnostics.Process]::Start($psi)
}
function Login-Owner([int]$ProcessId) {
    $login = Wait-AppWindow -ProcessId $ProcessId -Title 'Masuk operator' -TimeoutMs 20000
    Check 'halaman Masuk operator tampil' ($null -ne $login) ''
    $lroot = Uia-Root -Hwnd $login.Handle
    $ledits = @(Get-EditElementsSorted $lroot)
    Check 'form login punya 2 isian' ($ledits.Count -ge 2) "count=$($ledits.Count)"
    Set-UiaValue -Element $ledits[0] -Value $OwnerUser
    Set-UiaValue -Element $ledits[1] -Value $OwnerPass
    Start-Sleep -Milliseconds 250
    Invoke-Button -Root $lroot -Name 'Masuk' -TimeoutMs 5000
    Check 'login pemilik berhasil' (Wait-WindowGone -Hwnd $login.Handle -TimeoutMs 8000) ''
    $main = Wait-AppWindow -ProcessId $ProcessId -Title 'HeePOS' -Exact -TimeoutMs 15000
    Check 'jendela utama terbuka' ($null -ne $main) ''
    Check 'prompt awal ditangani' (Resolve-StartupPrompts -ProcessId $ProcessId -MainHwnd $main.Handle -TimeoutMs 20000) ''
    return $main
}

$fatal = $null
try {
    $appExe = Join-Path $env:LOCALAPPDATA 'Programs\HeePOS\HeePOS.exe'
    $keyFolder = Join-Path (Split-Path $BackupFolder -Parent) 'kunci'
    $invalidDestination = Join-Path (Split-Path $DestinationFolder -Parent) 'tujuan-tidak-ada'
    if (Test-Path -LiteralPath $invalidDestination) { Remove-Item -LiteralPath $invalidDestination -Recurse -Force }
    [IO.Directory]::CreateDirectory($BackupFolder) | Out-Null
    [IO.Directory]::CreateDirectory($DestinationFolder) | Out-Null
    [IO.Directory]::CreateDirectory($keyFolder) | Out-Null
    Check 'installer tersedia' (Test-Path -LiteralPath $Installer) $Installer
    $install = Start-Process -FilePath $Installer -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/TASKS=' -PassThru -Wait
    Check 'instalasi senyap berhasil' ($install.ExitCode -eq 0) "exit=$($install.ExitCode)"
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

    Check 'pilih tab Toko' (Select-TabItem -Root $mainRoot -Name 'Toko')
    $storeEdit = Find-EditNearLabel -Root $mainRoot -Label 'Nama toko'
    Check 'field nama toko ditemukan' ($null -ne $storeEdit) ''
    Set-UiaValue -Element $storeEdit -Value 'Toko Backup Uji'
    Invoke-Button -Root $mainRoot -Name 'Simpan Identitas' -TimeoutMs 5000
    Start-Sleep -Milliseconds 600

    Check 'pilih tab Backup' (Select-TabItem -Root $mainRoot -Name 'Backup')
    $backupEdit = Find-EditNearLabel -Root $mainRoot -Label 'Folder backup'
    Check 'field folder backup ditemukan' ($null -ne $backupEdit) ''
    Set-UiaValue -Element $backupEdit -Value $BackupFolder
    $destEdit = Find-EditNearLabel -Root $mainRoot -Label 'Folder tujuan tambahan (satu folder per baris: USB / network share)'
    Check 'field folder tujuan tambahan ditemukan' ($null -ne $destEdit) ''
    Set-UiaValue -Element $destEdit -Value ($DestinationFolder + "`r`n" + $invalidDestination)
    Check 'centang salin otomatis ke tujuan tambahan' (Set-Check -Root $mainRoot -Name 'Salin otomatis backup terbaru ke semua folder tujuan setelah backup berhasil' -Want $true) ''
    Invoke-Button -Root $mainRoot -Name 'Simpan Pengaturan Backup' -TimeoutMs 5000
    Start-Sleep -Milliseconds 700
    Shot 'backup-terkonfigurasi'

    $legacyPath = Join-Path $BackupFolder 'pos-20200101-010101.db'
    Check 'fixture backup lama tersedia' ($LegacyBackupFile -and (Test-Path -LiteralPath $LegacyBackupFile)) $LegacyBackupFile
    Copy-Item -LiteralPath $LegacyBackupFile -Destination $legacyPath -Force
    $legacyBytes = [IO.File]::ReadAllBytes($legacyPath)
    $legacyHeader = [Text.Encoding]::ASCII.GetString($legacyBytes, 0, [Math]::Min(15, $legacyBytes.Length))
    $legacyOldHash = (Get-FileHash -LiteralPath $legacyPath -Algorithm SHA256).Hash
    Check 'backup lama berformat SQLite plaintext' ($legacyHeader -eq 'SQLite format 3') $legacyHeader

    Invoke-Button -Root $mainRoot -Name 'Simpan Pengaturan Backup' -TimeoutMs 5000
    Start-Sleep -Milliseconds 700
    $legacyWarn = Find-UiaRegex -Root $mainRoot -Pattern '1 backup lama belum terenkripsi' -TimeoutMs 4000
    Check 'peringatan backup lama belum terenkripsi tampil' ($null -ne $legacyWarn) ''
    Shot 'backup-lama-terdeteksi'
    Invoke-Button -Root $mainRoot -Name 'Enkripsi Backup Lama' -TimeoutMs 5000
    $encConfirm = Wait-MatchingDialog -ProcessId $app.Id -TimeoutMs 15000 -Predicate {
        param($d, $b) $d.Title -match 'Enkripsi Backup Lama' -and $b -match 'Ya|Yes'
    }
    Check 'konfirmasi enkripsi backup lama muncul' ($null -ne $encConfirm) ''
    $encConfirmText = if ($encConfirm) { Get-DialogText -Hwnd $encConfirm.Handle } else { '' }
    Check 'konfirmasi enkripsi menyebut validasi sebelum dan sesudah' ($encConfirmText -match 'divalidasi sebelum dan sesudah') $encConfirmText
    [void](Close-DialogButton -Hwnd $encConfirm.Handle -Kind YES)
    [void](Wait-WindowGone -Hwnd $encConfirm.Handle -TimeoutMs 5000)
    $encInfo = Wait-MatchingDialog -ProcessId $app.Id -TimeoutMs 60000 -Predicate {
        param($d, $b) $d.Title -match 'Enkripsi Backup Lama' -and $b -match '^OK$|Oke'
    }
    Check 'dialog hasil enkripsi backup lama muncul' ($null -ne $encInfo) ''
    $encText = if ($encInfo) { Get-DialogText -Hwnd $encInfo.Handle } else { '' }
    Check 'hasil enkripsi menyebut 1 backup dienkripsi tanpa gagal' ($encText -match '1 backup dienkripsi' -and $encText -match '0 tidak valid/gagal') $encText
    [void](Close-DialogButton -Hwnd $encInfo.Handle -Kind OK)
    [void](Wait-WindowGone -Hwnd $encInfo.Handle -TimeoutMs 5000)
    Start-Sleep -Milliseconds 600
    $legacyNewBytes = [IO.File]::ReadAllBytes($legacyPath)
    $legacyNewHeader = [Text.Encoding]::ASCII.GetString($legacyNewBytes, 0, [Math]::Min(15, $legacyNewBytes.Length))
    $legacyNewHash = (Get-FileHash -LiteralPath $legacyPath -Algorithm SHA256).Hash
    Check 'backup lama berubah menjadi terenkripsi' ($legacyNewHash -ne $legacyOldHash -and $legacyNewHeader -ne 'SQLite format 3') $legacyNewHeader
    $legacyWarnAfter = Find-UiaRegex -Root $mainRoot -Pattern 'backup lama belum terenkripsi' -TimeoutMs 1500
    Check 'peringatan backup lama hilang setelah enkripsi' ($null -eq $legacyWarnAfter) ''
    Shot 'backup-lama-terenkripsi'

    $keyStatusBefore = Find-UiaRegex -Root $mainRoot -Pattern 'Kunci backup BELUM diekspor' -TimeoutMs 4000
    Check 'status kunci backup awal menunjukkan belum diekspor' ($null -ne $keyStatusBefore) ''
    Invoke-Button -Root $mainRoot -Name 'Ekspor Kunci Backup' -TimeoutMs 5000
    $keySave = Wait-MatchingDialog -ProcessId $app.Id -TimeoutMs 15000 -Predicate {
        param($d, $b) $d.Title -match 'Ekspor Kunci Backup' -and $b -match 'Save|Simpan'
    }
    Check 'dialog simpan kunci backup muncul' ($null -ne $keySave) ''
    $exportedKey = Join-Path $keyFolder 'backup.key'
    Submit-SaveFileDialog -Hwnd $keySave.Handle -Path $exportedKey
    $keyInfo = Wait-MatchingDialog -ProcessId $app.Id -TimeoutMs 20000 -Predicate {
        param($d, $b) $d.Title -match 'Ekspor Kunci Backup' -and $b -match '^OK$|Oke'
    }
    Check 'dialog hasil ekspor kunci backup muncul' ($null -ne $keyInfo) ''
    $keyInfoText = if ($keyInfo) { Get-DialogText -Hwnd $keyInfo.Handle } else { '' }
    Check 'dialog ekspor kunci menyebut salinan terverifikasi' ($keyInfoText -match 'Kunci backup disimpan dan salinannya sudah diverifikasi') $keyInfoText
    Check 'dialog ekspor kunci memperingatkan lokasi satu drive' ($keyInfoText -match 'satu drive dengan data HeePOS') $keyInfoText
    [void](Close-DialogButton -Hwnd $keyInfo.Handle -Kind OK)
    [void](Wait-WindowGone -Hwnd $keyInfo.Handle -TimeoutMs 5000)
    Start-Sleep -Milliseconds 500
    Check 'file kunci backup hasil ekspor tersimpan' (Test-Path -LiteralPath $exportedKey) $exportedKey
    $appKeyPath = Join-Path $env:LOCALAPPDATA 'HeePOS\backup.key'
    $appKeyBytes = [IO.File]::ReadAllBytes($appKeyPath)
    $appKeyHeader = [Text.Encoding]::ASCII.GetString($appKeyBytes, 0, [Math]::Min(25, $appKeyBytes.Length))
    $appKeyProtected = $appKeyHeader -eq 'HEEPOS-BACKUP-KEY-DPAPI-1' -and $appKeyBytes.Length -ne 32
    $exportedKeyLength = (Get-Item -LiteralPath $exportedKey).Length
    Check 'kunci hasil ekspor 32 byte dan kunci lokal terlindungi DPAPI' ($exportedKeyLength -eq 32 -and $appKeyProtected) "local=$($appKeyBytes.Length) exported=$exportedKeyLength"
    $encExportBtn = Find-UiaRegex -Root $mainRoot -Pattern 'Ekspor Kunci Backup \(Terkunci Kata Sandi\)' -TimeoutMs 4000
    Check 'tombol ekspor kunci backup terenkripsi kata sandi tersedia' ($null -ne $encExportBtn) ''
    Invoke-Element -Element $encExportBtn
    $encPassDlg = Wait-AppWindow -ProcessId $app.Id -Title 'Ekspor Kunci Backup Terenkripsi' -TimeoutMs 10000
    Check 'dialog kata sandi ekspor kunci terenkripsi muncul' ($null -ne $encPassDlg) ''
    if ($null -ne $encPassDlg) {
        $encPassRoot = Uia-Root -Hwnd $encPassDlg.Handle
        $encPassEdits = @(Get-EditElementsSorted $encPassRoot)
        Check 'dialog ekspor terenkripsi punya 2 isian kata sandi' ($encPassEdits.Count -ge 2) "count=$($encPassEdits.Count)"
        $encPassword = 'KunciBackupQa2026'
        Set-UiaValue -Element $encPassEdits[0] -Value $encPassword
        Set-UiaValue -Element $encPassEdits[1] -Value $encPassword
        Start-Sleep -Milliseconds 250
        Invoke-Button -Root $encPassRoot -Name 'Lanjut' -TimeoutMs 5000
        Check 'dialog kata sandi ekspor tertutup setelah Lanjut' (Wait-WindowGone -Hwnd $encPassDlg.Handle -TimeoutMs 6000) ''
    }
    $encKeySave = Wait-MatchingDialog -ProcessId $app.Id -TimeoutMs 15000 -Predicate {
        param($d, $b) $d.Title -match 'Ekspor Kunci Backup Terenkripsi' -and $b -match 'Save|Simpan'
    }
    Check 'dialog simpan kunci terenkripsi muncul' ($null -ne $encKeySave) ''
    $encryptedKey = Join-Path $keyFolder 'backup.terkunci.key'
    if ($null -ne $encKeySave) { Submit-SaveFileDialog -Hwnd $encKeySave.Handle -Path $encryptedKey }
    $encKeyInfo = Wait-MatchingDialog -ProcessId $app.Id -TimeoutMs 30000 -Predicate {
        param($d, $b) $d.Title -match 'Ekspor Kunci Backup Terenkripsi' -and $b -match '^OK$|Oke'
    }
    Check 'dialog hasil ekspor kunci terenkripsi muncul' ($null -ne $encKeyInfo) ''
    $encKeyInfoText = if ($encKeyInfo) { Get-DialogText -Hwnd $encKeyInfo.Handle } else { '' }
    Check 'dialog ekspor terenkripsi menyebut bentuk terenkripsi dan wizard installer' ($encKeyInfoText -match 'bentuk terenkripsi' -and $encKeyInfoText -match 'Kata Sandi Kunci Backup') $encKeyInfoText
    if ($null -ne $encKeyInfo) {
        [void](Close-DialogButton -Hwnd $encKeyInfo.Handle -Kind OK)
        [void](Wait-WindowGone -Hwnd $encKeyInfo.Handle -TimeoutMs 5000)
    }
    Start-Sleep -Milliseconds 500
    Check 'file kunci terenkripsi hasil ekspor tersimpan' (Test-Path -LiteralPath $encryptedKey) $encryptedKey
    if (Test-Path -LiteralPath $encryptedKey) {
        $encKeyBytes = [IO.File]::ReadAllBytes($encryptedKey)
        $encKeyHeader = [Text.Encoding]::ASCII.GetString($encKeyBytes, 0, [Math]::Min(26, $encKeyBytes.Length))
        $encKeyHash = (Get-FileHash -LiteralPath $encryptedKey -Algorithm SHA256).Hash
        $rawKeyHash = (Get-FileHash -LiteralPath $exportedKey -Algorithm SHA256).Hash
        Check 'kunci terenkripsi memakai header HEEPOS-BACKUP-KEY-AESGCM-1' ($encKeyHeader -eq 'HEEPOS-BACKUP-KEY-AESGCM-1') $encKeyHeader
        Check 'kunci terenkripsi berukuran 103 byte dan berbeda dari kunci mentah' ($encKeyBytes.Length -eq 103 -and $encKeyHash -ne $rawKeyHash) "length=$($encKeyBytes.Length)"
    }
    $keyStatusAfter = Find-UiaRegex -Root $mainRoot -Pattern 'Kunci backup terakhir diekspor:' -TimeoutMs 4000
    Check 'status kunci backup berubah menjadi sudah diekspor' ($null -ne $keyStatusAfter) ''
    Shot 'kunci-backup-diekspor'

    Invoke-Button -Root $mainRoot -Name 'Backup Sekarang' -TimeoutMs 5000
    $dlg = Wait-ProcessDialog -ProcessId $app.Id -TimeoutMs 60000
    Check 'dialog hasil backup muncul' ($null -ne $dlg) ''
    $backupText = if ($dlg) { Get-DialogText -Hwnd $dlg.Handle } else { '' }
    Log "dialog backup: title='$($dlg.Title)' text='$backupText'"
    Check 'dialog backup menyebut backup tersimpan' ($backupText -match 'Backup tersimpan') $backupText
    Check 'dialog backup melaporkan tujuan gagal tanpa menggagalkan backup lokal' ($backupText -match 'GAGAL' -and $backupText -match 'Folder tujuan tidak ditemukan') $backupText
    [void](Close-DialogButton -Hwnd $dlg.Handle -Kind OK)
    [void](Wait-WindowGone -Hwnd $dlg.Handle -TimeoutMs 5000)
    Start-Sleep -Milliseconds 600
    Check 'folder tujuan yang tidak ada tidak dibuat otomatis' (-not (Test-Path -LiteralPath $invalidDestination)) $invalidDestination
    Check 'buka ulang Pengaturan untuk melihat status tujuan' (Select-Nav -MainRoot $mainRoot -Title 'Beranda') ''
    Check 'kembali ke Pengaturan' (Select-Nav -MainRoot $mainRoot -Title 'Pengaturan') ''
    Check 'kembali ke tab Backup untuk status' (Select-TabItem -Root $mainRoot -Name 'Backup') ''
    $destStatus = Find-UiaRegex -Root $mainRoot -Pattern 'GAGAL' -TimeoutMs 5000
    Check 'status tujuan backup menampilkan GAGAL di UI' ($null -ne $destStatus) ''
    $backupFiles = @(Get-ChildItem -LiteralPath $BackupFolder -Filter 'pos-*.db' -File)
    Check 'file backup dibuat di folder backup' ($backupFiles.Count -ge 1) "count=$($backupFiles.Count)"
    $latestBackup = $backupFiles | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    $destFiles = @(Get-ChildItem -LiteralPath $DestinationFolder -Filter 'pos-*.db' -File)
    Check 'backup tersalin otomatis ke folder tujuan' ($destFiles.Count -ge 1 -and (Test-Path -LiteralPath (Join-Path $DestinationFolder $latestBackup.Name))) "count=$($destFiles.Count)"
    if ($destFiles.Count -ge 1) {
        $srcHash = (Get-FileHash -LiteralPath $latestBackup.FullName -Algorithm SHA256).Hash
        $dstHash = (Get-FileHash -LiteralPath (Join-Path $DestinationFolder $latestBackup.Name) -Algorithm SHA256).Hash
        Check 'hash salinan tujuan cocok dengan backup utama' ($srcHash -eq $dstHash) ''
    }
    Shot 'backup-selesai'

    # Retensi backup: file lama dihapus, backup terbaru tetap dilindungi.
    $oldBackup = Join-Path $BackupFolder 'pos-20200101-010101.db'
    Copy-Item -LiteralPath $latestBackup.FullName -Destination $oldBackup -Force
    (Get-Item -LiteralPath $oldBackup).LastWriteTimeUtc = (Get-Date).ToUniversalTime().AddDays(-60)
    Check 'file backup lama dibuat untuk uji retensi' (Test-Path -LiteralPath $oldBackup) $oldBackup
    Check 'centang hapus backup lama otomatis' (Set-Check -Root $mainRoot -Name 'Hapus backup lama otomatis' -Want $true) ''
    $retentionEdit = Find-EditNearLabel -Root $mainRoot -Label 'Simpan backup (hari)'
    Check 'field retensi backup ditemukan' ($null -ne $retentionEdit) ''
    Set-UiaValue -Element $retentionEdit -Value '7'
    Start-Sleep -Milliseconds 250
    Invoke-Button -Root $mainRoot -Name 'Simpan Pengaturan Backup' -TimeoutMs 5000
    Start-Sleep -Milliseconds 600
    Invoke-Button -Root $mainRoot -Name 'Backup Sekarang' -TimeoutMs 5000
    $retDlg = Wait-ProcessDialog -ProcessId $app.Id -TimeoutMs 60000
    Check 'dialog backup kedua muncul' ($null -ne $retDlg) ''
    if ($retDlg) {
        $retText = Get-DialogText -Hwnd $retDlg.Handle
        Log "dialog backup retensi: title='$($retDlg.Title)' text='$retText'"
        Check 'backup kedua tersimpan' ($retText -match 'Backup tersimpan') $retText
        [void](Close-DialogButton -Hwnd $retDlg.Handle -Kind OK)
        [void](Wait-WindowGone -Hwnd $retDlg.Handle -TimeoutMs 5000)
    }
    Start-Sleep -Milliseconds 600
    Check 'backup lama dihapus sesuai retensi' (-not (Test-Path -LiteralPath $oldBackup)) $oldBackup
    $remainingBackups = @(Get-ChildItem -LiteralPath $BackupFolder -Filter 'pos-*.db' -File | Where-Object { $_.Name -ne 'pos-20200101-010101.db' })
    Check 'backup terbaru tetap tersedia setelah retensi' ($remainingBackups.Count -ge 1) "count=$($remainingBackups.Count)"
    $latestBackup = $remainingBackups | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    Shot 'backup-retensi-selesai'

    Check 'kembali ke tab Toko' (Select-TabItem -Root $mainRoot -Name 'Toko')
    $storeEdit2 = Find-EditNearLabel -Root $mainRoot -Label 'Nama toko'
    Set-UiaValue -Element $storeEdit2 -Value 'Toko Setelah Backup'
    Invoke-Button -Root $mainRoot -Name 'Simpan Identitas' -TimeoutMs 5000
    Start-Sleep -Milliseconds 600

    Check 'kembali ke tab Backup' (Select-TabItem -Root $mainRoot -Name 'Backup')
    $restoreBtn = Find-UiaByName -Root $mainRoot -Name 'Pulihkan dari Backup' -TimeoutMs 5000 -ControlType ([System.Windows.Automation.ControlType]::Button)
    Check 'tombol Pulihkan dari Backup tersedia' ($null -ne $restoreBtn) ''
    Invoke-Element -Element $restoreBtn
    $fileDialog = Wait-TopWindow -TimeoutMs 15000 -Description 'dialog pilih file' -Predicate { param($w) $w.Pid -eq $app.Id -and $w.Visible -and $w.Class -eq '#32770' }
    Check 'dialog pilih berkas backup muncul' ($null -ne $fileDialog) ''
    Log "dialog file: title='$($fileDialog.Title)' class='$($fileDialog.Class)'"
    Submit-RestoreFileDialog -Hwnd $fileDialog.Handle -Path $latestBackup.FullName

    $confirmSeen = $false; $successSeen = $false
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt 60000 -and -not $successSeen) {
        $d = Wait-ProcessDialog -ProcessId $app.Id -TimeoutMs 1000
        if ($null -eq $d) {
            if ($null -eq (Get-Process -Id $app.Id -ErrorAction SilentlyContinue) -and $restoreBtn -and $successSeen) { break }
            continue
        }
        $text = Get-DialogText -Hwnd $d.Handle
        $buttons = [UiNative]::DialogButtonTexts($d.Handle)
        Log "dialog restore: title='$($d.Title)' text='$text' buttons=$buttons"
        if ($d.Title -match 'Pulihkan Data dari Backup' -and $buttons -match 'Open|Cancel') {
            Submit-RestoreFileDialog -Hwnd $d.Handle -Path $latestBackup.FullName
        }
        elseif ($d.Title -match 'Pulihkan Data' -and $text -match 'Lanjutkan\?') {
            $confirmSeen = $true
            [void](Close-DialogButton -Hwnd $d.Handle -Kind YES)
        }
        elseif ($d.Title -match 'Pemulihan Berhasil' -or $text -match 'Pemulihan Berhasil') {
            $successSeen = $true
            [void](Close-DialogButton -Hwnd $d.Handle -Kind OK)
        }
        elseif ($buttons -match 'Ya') {
            [void](Close-DialogButton -Hwnd $d.Handle -Kind YES)
        }
        else {
            Log "dialog tak terduga saat restore: $text"
            [void](Close-DialogButton -Hwnd $d.Handle -Kind OK)
        }
        Start-Sleep -Milliseconds 600
    }
    Check 'konfirmasi pulihkan data muncul' $confirmSeen ''
    Check 'dialog pemulihan berhasil muncul' $successSeen ''

    $swExit = [Diagnostics.Stopwatch]::StartNew()
    while ($swExit.ElapsedMilliseconds -lt 20000 -and (Get-Process -Id $app.Id -ErrorAction SilentlyContinue)) { Start-Sleep -Milliseconds 250 }
    Check 'aplikasi menutup setelah restore' (-not (Get-Process -Id $app.Id -ErrorAction SilentlyContinue)) ''

    $app2 = Start-Process -FilePath $appExe -WorkingDirectory (Split-Path $appExe -Parent) -PassThru
    $main2 = Login-Owner -ProcessId $app2.Id
    $main2Root = Uia-Root -Hwnd $main2.Handle
    $found = Find-UiaRegex -Root $main2Root -Pattern 'Toko Backup Uji' -TimeoutMs 8000
    Check 'nama toko dari backup kembali setelah restore' ($null -ne $found) ''
    Shot 'setelah-restore-login'

    # ---------- Restore di komputer baru dengan kunci terenkripsi + prompt aplikasi ----------
    $freshData = Join-Path (Split-Path $BackupFolder -Parent) 'komputer-baru'
    if (Test-Path -LiteralPath $freshData) { Remove-Item -LiteralPath $freshData -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $freshData | Out-Null
    $app3 = Start-AppInstance $freshData
    $auth3 = Wait-AppWindow -ProcessId $app3.Id -Title 'Buat akun pemilik' -TimeoutMs 30000
    Check 'instance komputer baru menampilkan halaman Buat akun pemilik' ($null -ne $auth3) ''
    $auth3Root = Uia-Root -Hwnd $auth3.Handle
    $edits3 = @(Get-EditElementsSorted $auth3Root)
    Check 'form akun pemilik komputer baru punya 4 isian' ($edits3.Count -ge 4) "count=$($edits3.Count)"
    $values3 = @($OwnerUser, "$OwnerName (komputer baru)", $OwnerPass, $OwnerPass)
    for ($i = 0; $i -lt 4; $i++) { Set-UiaValue -Element $edits3[$i] -Value $values3[$i] }
    Start-Sleep -Milliseconds 300
    Invoke-Button -Root $auth3Root -Name 'Buat akun' -TimeoutMs 5000
    Check 'akun pemilik komputer baru dibuat' (Wait-WindowGone -Hwnd $auth3.Handle -TimeoutMs 8000) ''
    $main3 = Wait-AppWindow -ProcessId $app3.Id -Title 'HeePOS' -Exact -TimeoutMs 15000
    Check 'jendela utama komputer baru terbuka' ($null -ne $main3) ''
    Check 'prompt awal komputer baru ditangani' (Resolve-StartupPrompts -ProcessId $app3.Id -MainHwnd $main3.Handle -TimeoutMs 20000) ''
    $main3Root = Uia-Root -Hwnd $main3.Handle
    Check 'buka Pengaturan di komputer baru' (Select-Nav -MainRoot $main3Root -Title 'Pengaturan') ''
    Check 'pilih tab Backup di komputer baru' (Select-TabItem -Root $main3Root -Name 'Backup') ''

    $restorePassword = 'KunciBackupQa2026'
    Invoke-Button -Root $main3Root -Name 'Pulihkan dari Backup' -TimeoutMs 5000
    $backupDlg3 = Wait-TopWindow -TimeoutMs 15000 -Description 'dialog pilih backup komputer baru' -Predicate {
        param($w) $w.Pid -eq $app3.Id -and $w.Visible -and $w.Class -eq '#32770' -and $w.Title -match 'Pulihkan Data dari Backup'
    }
    Check 'dialog pilih backup muncul di komputer baru' ($null -ne $backupDlg3) ''
    if ($null -ne $backupDlg3) { Submit-RestoreFileDialog -Hwnd $backupDlg3.Handle -Path $latestBackup.FullName }
    $keyDlg3 = Wait-TopWindow -TimeoutMs 15000 -Description 'dialog pilih kunci backup komputer baru' -Predicate {
        param($w) $w.Pid -eq $app3.Id -and $w.Visible -and $w.Class -eq '#32770' -and $w.Title -match 'Pilih Kunci Backup'
    }
    Check 'dialog pilih kunci backup muncul untuk kunci terenkripsi' ($null -ne $keyDlg3) ''
    if ($null -ne $keyDlg3) { Submit-RestoreFileDialog -Hwnd $keyDlg3.Handle -Path $encryptedKey }
    $pwPrompt3 = Wait-AppWindow -ProcessId $app3.Id -Title 'Kunci Backup Terenkripsi' -TimeoutMs 10000
    Check 'prompt kata sandi kunci backup terenkripsi muncul di aplikasi' ($null -ne $pwPrompt3) ''
    if ($null -ne $pwPrompt3) {
        $pwRoot3 = Uia-Root -Hwnd $pwPrompt3.Handle
        $pwEdits3 = @(Get-EditElementsSorted $pwRoot3)
        Check 'prompt kata sandi kunci backup punya 1 isian' ($pwEdits3.Count -ge 1) "count=$($pwEdits3.Count)"
        Set-UiaValue -Element $pwEdits3[0] -Value 'Sandi-salah-uji-123'
        Start-Sleep -Milliseconds 200
        Invoke-Button -Root $pwRoot3 -Name 'Buka' -TimeoutMs 5000
    }
    $pwErr3 = Wait-ProcessDialog -ProcessId $app3.Id -TimeoutMs 15000
    Check 'kata sandi kunci salah menampilkan dialog error di aplikasi' ($null -ne $pwErr3) ''
    if ($null -ne $pwErr3) {
        $pwErr3Text = Get-DialogText -Hwnd $pwErr3.Handle
        Log "dialog kunci terenkripsi salah: title='$($pwErr3.Title)' text='$pwErr3Text'"
        Check 'dialog error kunci terenkripsi menjelaskan kegagalan dekripsi' ($pwErr3Text -match 'Kata sandi kunci backup salah|rusak') $pwErr3Text
        Shot 'kunci-terenkripsi-salah'
        [void](Close-DialogButton -Hwnd $pwErr3.Handle -Kind OK)
        [void](Wait-WindowGone -Hwnd $pwErr3.Handle -TimeoutMs 5000)
    }
    Start-Sleep -Milliseconds 600
    Check 'aplikasi komputer baru tetap berjalan setelah kata sandi salah' ((Get-Process -Id $app3.Id -ErrorAction SilentlyContinue) -and [UiNative]::IsWindow($main3.Handle)) ''

    Invoke-Button -Root $main3Root -Name 'Pulihkan dari Backup' -TimeoutMs 5000
    $backupDlg3b = Wait-TopWindow -TimeoutMs 15000 -Description 'dialog pilih backup kedua' -Predicate {
        param($w) $w.Pid -eq $app3.Id -and $w.Visible -and $w.Class -eq '#32770' -and $w.Title -match 'Pulihkan Data dari Backup'
    }
    Check 'dialog pilih backup muncul lagi setelah kegagalan' ($null -ne $backupDlg3b) ''
    if ($null -ne $backupDlg3b) { Submit-RestoreFileDialog -Hwnd $backupDlg3b.Handle -Path $latestBackup.FullName }
    $keyDlg3b = Wait-TopWindow -TimeoutMs 15000 -Description 'dialog pilih kunci backup kedua' -Predicate {
        param($w) $w.Pid -eq $app3.Id -and $w.Visible -and $w.Class -eq '#32770' -and $w.Title -match 'Pilih Kunci Backup'
    }
    Check 'dialog pilih kunci backup muncul lagi' ($null -ne $keyDlg3b) ''
    if ($null -ne $keyDlg3b) { Submit-RestoreFileDialog -Hwnd $keyDlg3b.Handle -Path $encryptedKey }
    $pwPrompt3b = Wait-AppWindow -ProcessId $app3.Id -Title 'Kunci Backup Terenkripsi' -TimeoutMs 10000
    Check 'prompt kata sandi kunci backup muncul lagi' ($null -ne $pwPrompt3b) ''
    if ($null -ne $pwPrompt3b) {
        $pwRoot3b = Uia-Root -Hwnd $pwPrompt3b.Handle
        $pwEdits3b = @(Get-EditElementsSorted $pwRoot3b)
        Set-UiaValue -Element $pwEdits3b[0] -Value $restorePassword
        Start-Sleep -Milliseconds 200
        Invoke-Button -Root $pwRoot3b -Name 'Buka' -TimeoutMs 5000
    }
    $confirm3 = Wait-ProcessDialog -ProcessId $app3.Id -TimeoutMs 20000
    Check 'konfirmasi pulihkan data muncul setelah kata sandi benar' ($null -ne $confirm3) ''
    if ($null -ne $confirm3) {
        $confirm3Text = Get-DialogText -Hwnd $confirm3.Handle
        Log "dialog konfirmasi komputer baru: title='$($confirm3.Title)' text='$confirm3Text'"
        Check 'konfirmasi restore komputer baru menyebut data dicadangkan' ($confirm3Text -match 'dicadangkan|Lanjutkan\?') $confirm3Text
        [void](Close-DialogButton -Hwnd $confirm3.Handle -Kind YES)
        [void](Wait-WindowGone -Hwnd $confirm3.Handle -TimeoutMs 5000)
    }
    $success3 = Wait-ProcessDialog -ProcessId $app3.Id -TimeoutMs 30000
    Check 'dialog pemulihan berhasil muncul di komputer baru' ($null -ne $success3) ''
    if ($null -ne $success3) {
        $success3Text = Get-DialogText -Hwnd $success3.Handle
        Log "dialog sukses komputer baru: title='$($success3.Title)' text='$success3Text'"
        Check 'dialog sukses komputer baru menyebut pemulihan berhasil' ($success3Text -match 'Pemulihan Berhasil|Aplikasi akan ditutup') $success3Text
        Shot 'restore-komputer-baru-berhasil'
        [void](Close-DialogButton -Hwnd $success3.Handle -Kind OK)
        [void](Wait-WindowGone -Hwnd $success3.Handle -TimeoutMs 5000)
    }
    $swExit3 = [Diagnostics.Stopwatch]::StartNew()
    while ($swExit3.ElapsedMilliseconds -lt 20000 -and (Get-Process -Id $app3.Id -ErrorAction SilentlyContinue)) { Start-Sleep -Milliseconds 250 }
    Check 'aplikasi komputer baru menutup setelah restore' (-not (Get-Process -Id $app3.Id -ErrorAction SilentlyContinue)) ''
    Check 'database dan kunci hasil restore tersedia di folder data komputer baru' ((Test-Path -LiteralPath (Join-Path $freshData 'pos.db')) -and (Test-Path -LiteralPath (Join-Path $freshData 'backup.key'))) $freshData

    $app4 = Start-AppInstance $freshData
    $main4 = Login-Owner -ProcessId $app4.Id
    $main4Root = Uia-Root -Hwnd $main4.Handle
    $found4 = Find-UiaRegex -Root $main4Root -Pattern 'Toko Backup Uji' -TimeoutMs 8000
    Check 'nama toko dari backup muncul di komputer baru setelah login' ($null -ne $found4) ''
    Shot 'komputer-baru-setelah-restore'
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
    if ($fatal) { exit 1 }
    if ($script:failures -gt 0) { exit 1 }
    exit 0
}
