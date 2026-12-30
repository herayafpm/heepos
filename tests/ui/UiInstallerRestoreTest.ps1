# Dijalankan sebagai user lokal standar "qa" di Windows Sandbox.
# Memasang HeePOS lewat wizard interaktif fresh install, memilih backup .db
# terenkripsi + backup.key dari komputer lain, memastikan kunci salah ditolak,
# menyelesaikan restore, lalu membuka aplikasi dan memverifikasi data kembali.
param(
    [Parameter(Mandatory = $true)][string]$Installer,
    [Parameter(Mandatory = $true)][string]$FixtureDirectory
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
. (Join-Path $PSScriptRoot 'UiTestLib.ps1')

$hasil = Join-Path $PSScriptRoot 'hasil-installer-restore'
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
function Get-WizardTexts([IntPtr]$Hwnd) {
    $items = [UiNative]::Children($Hwnd)
    $texts = @()
    foreach ($c in $items) {
        if ($c.Visible -and $c.Title -and $c.Title.Trim().Length -gt 0) {
            $flat = ($c.Title -replace '\s+', ' ').Trim()
            if ($flat -notin $texts) { $texts += $flat }
        }
    }
    return ($texts -join ' || ')
}
function Wait-WizardText([IntPtr]$Wizard, [string]$Pattern, [int]$TimeoutMs = 20000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $last = ''
    do {
        if (-not [UiNative]::IsWindow($Wizard)) { return $false }
        $last = Get-WizardTexts $Wizard
        if ($last -match $Pattern) { return $true }
        Start-Sleep -Milliseconds 250
    } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
    Log "Wait-WizardText '$Pattern' TIMEOUT. teks terakhir: $last"
    return $false
}
function Find-WizardButton([IntPtr]$Wizard, [string]$Pattern, [int]$TimeoutMs = 6000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        foreach ($c in @([UiNative]::Children($Wizard))) {
            if ($c.Visible -and $c.Enabled -and $c.Title -and ($c.Title -match $Pattern) -and
                $c.Width -ge 40 -and $c.Height -ge 14 -and $c.Width -le 360 -and $c.Height -le 70 -and
                $c.Class -match 'Button|Btn') {
                return $c
            }
        }
        Start-Sleep -Milliseconds 150
    } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
    return $null
}
function Click-WizardButton([IntPtr]$Wizard, [string]$Pattern, [string]$Label, [int]$TimeoutMs = 6000) {
    $btn = Find-WizardButton -Wizard $Wizard -Pattern $Pattern -TimeoutMs $TimeoutMs
    if ($null -eq $btn) { Log "tombol wizard '$Label' tidak ditemukan"; return $false }
    Log "klik wizard '$Label': text='$($btn.Title)' class=$($btn.Class) rect=$($btn.Left),$($btn.Top),$($btn.Width)x$($btn.Height)"
    [UiNative]::Activate($Wizard)
    Start-Sleep -Milliseconds 200
    [UiNative]::ClickWindow($btn.Handle)
    Start-Sleep -Milliseconds 650
    return $true
}
function Set-WizardEditValue([IntPtr]$Wizard, [string]$Path) {
    $edits = @([UiNative]::Children($Wizard) | Where-Object { $_.Visible -and $_.Class -match 'Edit|TEdit' -and $_.Width -ge 100 })
    Log ("wizard edits: " + (($edits | ForEach-Object { "$($_.Class):$($_.Width)x$($_.Height)@$($_.Top)" }) -join ' | '))
    if ($edits.Count -eq 0) { throw 'Tidak ada field edit pada halaman wizard.' }
    $edit = $edits | Sort-Object Width -Descending | Select-Object -First 1
    [UiNative]::Activate($Wizard)
    Start-Sleep -Milliseconds 200
    [UiNative]::ClickWindow($edit.Handle)
    Start-Sleep -Milliseconds 250
    [System.Windows.Forms.Clipboard]::SetText($Path)
    [System.Windows.Forms.SendKeys]::SendWait('^a')
    [System.Windows.Forms.SendKeys]::SendWait('^v')
    Start-Sleep -Milliseconds 350
    $value = [UiNative]::TextSafe($edit.Handle)
    if ($value -ne $Path) {
        Log "paste menghasilkan '$value'; mencoba WM_SETTEXT"
        [void][UiNative]::SetControlText($edit.Handle, $Path)
        Start-Sleep -Milliseconds 250
        $value = [UiNative]::TextSafe($edit.Handle)
    }
    Log "wizard edit terisi='$value'"
    return ($value -eq $Path)
}
function Set-WizardPasswordValue([IntPtr]$Wizard, [string]$Value) {
    $edits = @([UiNative]::Children($Wizard) | Where-Object { $_.Visible -and $_.Class -match 'Edit|TEdit' -and $_.Width -ge 100 })
    Log ("wizard password edits: " + (($edits | ForEach-Object { "$($_.Class):$($_.Width)x$($_.Height)@$($_.Top)" }) -join ' | '))
    if ($edits.Count -eq 0) { throw 'Tidak ada field kata sandi pada halaman wizard.' }
    $edit = $edits | Sort-Object Width -Descending | Select-Object -First 1
    [UiNative]::Activate($Wizard)
    Start-Sleep -Milliseconds 200
    [UiNative]::ClickWindow($edit.Handle)
    Start-Sleep -Milliseconds 250
    [System.Windows.Forms.Clipboard]::SetText($Value)
    [System.Windows.Forms.SendKeys]::SendWait('^a')
    [System.Windows.Forms.SendKeys]::SendWait('^v')
    Start-Sleep -Milliseconds 350
    $readback = [UiNative]::TextSafe($edit.Handle)
    if ($readback -ne $Value) {
        Log "password paste readback length=$($readback.Length); mencoba WM_SETTEXT"
        [void][UiNative]::SetControlText($edit.Handle, $Value)
        Start-Sleep -Milliseconds 250
        $readback = [UiNative]::TextSafe($edit.Handle)
    }
    Log "wizard password edit terisi length=$($readback.Length)"
    return ($readback.Length -gt 0)
}
function Wait-SetupDialog([int]$ProcessId, [int]$TimeoutMs = 15000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        foreach ($d in @([UiNative]::TopWindows() | Where-Object { $_.Visible -and $_.Pid -eq $ProcessId -and $_.Class -eq '#32770' })) {
            return $d
        }
        Start-Sleep -Milliseconds 200
    } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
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
            if ([string]$b.Current.Name -match '(?i)menu' -or [string]$b.Current.HelpText -match '(?i)menu') {
                Invoke-Element -Element $b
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
    $expanded = $false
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
                Open-SidebarIfHidden $MainRoot
                if ($null -ne (Get-NavButton -MainRoot $MainRoot -Title 'Beranda')) { continue }
            }
        }
        Start-Sleep -Milliseconds 200
    } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
    Log "nav '$Title' TIDAK ditemukan"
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
    return $best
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

$fatal = $null
try {
    $fixturesManifest = [IO.File]::ReadAllText((Join-Path $FixtureDirectory 'fixtures.json')) | ConvertFrom-Json
    $schema = [int]$fixturesManifest.schema
    $backupFile = Join-Path $FixtureDirectory "valid-v$schema.db"
    $keyFile = Join-Path $FixtureDirectory 'backup.key'
    $encryptedKeyFile = Join-Path $FixtureDirectory 'backup.key.terkunci'
    $encryptedKeyPassword = [string]$fixturesManifest.encryptedKeyPassword
    Check 'installer tersedia' (Test-Path -LiteralPath $Installer) $Installer
    Check 'fixture backup, kunci mentah, dan kunci terenkripsi tersedia' ((Test-Path -LiteralPath $backupFile) -and (Test-Path -LiteralPath $keyFile) -and (Test-Path -LiteralPath $encryptedKeyFile) -and -not [string]::IsNullOrWhiteSpace($encryptedKeyPassword)) $backupFile
    if (Test-Path -LiteralPath $encryptedKeyFile) {
        $encFixtureBytes = [IO.File]::ReadAllBytes($encryptedKeyFile)
        $encFixtureHeader = [Text.Encoding]::ASCII.GetString($encFixtureBytes, 0, [Math]::Min(26, $encFixtureBytes.Length))
        Check 'fixture kunci terenkripsi memakai format HeePOS' ($encFixtureHeader -eq 'HEEPOS-BACKUP-KEY-AESGCM-1') $encFixtureHeader
    }
    $fixtureKeyHash = (Get-FileHash -LiteralPath $keyFile -Algorithm SHA256).Hash
    $wrongKey = Join-Path (Split-Path $FixtureDirectory -Parent) 'wrong.key'
    $keyBytes = [IO.File]::ReadAllBytes($keyFile)
    $wrongBytes = [byte[]]::new($keyBytes.Length)
    [Array]::Copy($keyBytes, $wrongBytes, $keyBytes.Length)
    $wrongBytes[0] = $wrongBytes[0] -bxor 0xFF
    [IO.File]::WriteAllBytes($wrongKey, $wrongBytes)

    Log "menjalankan wizard installer interaktif: $Installer"
    $setup = Start-Process -FilePath $Installer -WorkingDirectory (Split-Path $Installer -Parent) -PassThru
    $wiz = Wait-TopWindow -TimeoutMs 30000 -Description 'wizard setup' -Predicate {
        param($w) ($w.Title -match '^(Setup - HeePOS|Select Setup Language|Pilih Bahasa)') -or
            ($w.Visible -and $w.Pid -ne $PID -and $w.Class -match 'TSetup|SetupForm')
    }
    if ($null -eq $wiz) {
        $visible = @([UiNative]::TopWindows() | Where-Object { $_.Visible } | ForEach-Object { $_.ToString() }) -join "`n"
        Log "jendela terlihat saat wizard dicari:`n$visible"
    }
    Check 'jendela wizard installer muncul' ($null -ne $wiz) ''
    $wizardPid = $wiz.Pid
    Log "wizard pid=$wizardPid setupProcess=$($setup.Id) title='$($wiz.Title)' class='$($wiz.Class)'"
    Start-Sleep -Milliseconds 600
    if ($wiz.Title -match 'Select Setup Language|Pilih Bahasa') {
        Shot 'wizard-bahasa'
        [void](Click-WizardButton -Wizard $wiz.Handle -Pattern '^&?OK$' -Label 'OK bahasa')
        $wiz = Wait-TopWindow -TimeoutMs 10000 -Description 'wizard utama' -Predicate {
            param($w) $w.Title -match '^(Setup - HeePOS|Update - HeePOS)'
        }
        Check 'jendela utama wizard muncul setelah pilih bahasa' ($null -ne $wiz) ''
        if ($null -ne $wiz) { $wizardPid = $wiz.Pid }
        Start-Sleep -Milliseconds 600
    }
    $wizHwnd = $wiz.Handle
    Log "wizard hwnd=$wizHwnd pid=$wizardPid title='$($wiz.Title)' class='$($wiz.Class)'"
    [UiNative]::Activate($wizHwnd)

    $welcomeOk = Wait-WizardText -Wizard $wizHwnd -Pattern 'Welcome to the HeePOS Setup Wizard|Selamat Datang di Pemasangan' -TimeoutMs 4000
    if ($welcomeOk) {
        Shot 'wizard-welcome'
        Check 'halaman Welcome tampil' $true ''
        [void](Click-WizardButton -Wizard $wizHwnd -Pattern '^&?Next>?$|^&?Berikutnya>?$' -Label 'Next (Welcome)')
    }
    else { Log 'halaman Welcome dilewati; lanjut ke Select Destination Location' }

    $destOk = Wait-WizardText -Wizard $wizHwnd -Pattern 'Select Destination Location|Pilih Lokasi Tujuan|Where should HeePOS be installed' -TimeoutMs 8000
    Check 'halaman Select Destination Location tampil' $destOk ''
    if (-not $destOk) {
        $txt = Get-WizardTexts $wizHwnd
        Log "teks wizard saat menunggu pilih lokasi: $txt"
    }
    Shot 'wizard-select-dir'
    [void](Click-WizardButton -Wizard $wizHwnd -Pattern '^&?Next>?$|^&?Berikutnya>?$' -Label 'Next (Select Dir)')

    $restoreOk = Wait-WizardText -Wizard $wizHwnd -Pattern 'Restore Data|Pulihkan Data' -TimeoutMs 10000
    Check 'halaman Restore Data tampil pada fresh install' $restoreOk ''
    $restoreText = Get-WizardTexts $wizHwnd
    Check 'halaman Restore Data menyebut backup .db dan backup.key' (($restoreText -match '\.db') -and ($restoreText -match 'backup\.key')) ''
    Shot 'wizard-restore-data'

    # Backup rusak harus ditolak di halaman Backup Key tanpa keluar dari wizard.
    $invalidBackup = Join-Path $FixtureDirectory 'not-sqlite.db'
    Check 'fixture backup rusak tersedia' (Test-Path -LiteralPath $invalidBackup) $invalidBackup
    Check 'field backup .db terisi path file rusak' (Set-WizardEditValue -Wizard $wizHwnd -Path $invalidBackup) $invalidBackup
    [void](Click-WizardButton -Wizard $wizHwnd -Pattern '^&?Next>?$|^&?Berikutnya>?$' -Label 'Next (Backup rusak)')
    $keyOkInvalid = Wait-WizardText -Wizard $wizHwnd -Pattern 'Backup Key|Kunci Backup' -TimeoutMs 10000
    Check 'halaman Backup Key tampil untuk backup rusak' $keyOkInvalid ''
    [void](Click-WizardButton -Wizard $wizHwnd -Pattern '^&?Next>?$|^&?Berikutnya>?$' -Label 'Next (Validasi backup rusak)')
    $invalidDlg = Wait-SetupDialog -ProcessId $wizardPid -TimeoutMs 15000
    Check 'backup rusak menampilkan dialog penolakan' ($null -ne $invalidDlg) ''
    if ($invalidDlg) {
        $invalidText = Get-DialogText -Hwnd $invalidDlg.Handle
        Log "dialog backup rusak: title='$($invalidDlg.Title)' text='$invalidText'"
        Check 'dialog backup rusak menjelaskan kegagalan validasi' ($invalidText -match 'tidak dapat dibaca|valid|gagal|invalid|error|rusak|bukan backup') $invalidText
        Shot 'wizard-backup-rusak'
        [void](Close-DialogButton -Hwnd $invalidDlg.Handle -Kind OK)
        [void](Wait-WindowGone -Hwnd $invalidDlg.Handle -TimeoutMs 5000)
    }
    Start-Sleep -Milliseconds 700
    $stillKeyInvalid = Get-WizardTexts $wizHwnd
    Check 'wizard tetap di halaman Backup Key setelah backup rusak' (($stillKeyInvalid -match 'backup\.key|Backup Key|Kunci Backup') -and ($stillKeyInvalid -notmatch 'Start with clean data|Mulai dengan data bersih')) ''
    [void](Click-WizardButton -Wizard $wizHwnd -Pattern '^&?Back$|^&?Kembali$' -Label 'Back (ke Restore Data)')
    $restoreAgain = Wait-WizardText -Wizard $wizHwnd -Pattern 'Restore Data|Pulihkan Data' -TimeoutMs 10000
    Check 'kembali ke halaman Restore Data setelah backup rusak' $restoreAgain ''
    Check 'field backup .db terisi path fixture valid' (Set-WizardEditValue -Wizard $wizHwnd -Path $backupFile) $backupFile
    Shot 'wizard-restore-data-terisi'
    [void](Click-WizardButton -Wizard $wizHwnd -Pattern '^&?Next>?$|^&?Berikutnya>?$' -Label 'Next (Restore Data)')

    $keyOk = Wait-WizardText -Wizard $wizHwnd -Pattern 'Backup Key|Kunci Backup' -TimeoutMs 10000
    Check 'halaman Backup Key tampil' $keyOk ''
    Check 'halaman Backup Key menjelaskan backup.key' ((Get-WizardTexts $wizHwnd) -match 'backup\.key') ''
    Shot 'wizard-backup-key'
    Check 'field kunci terisi path kunci salah' (Set-WizardEditValue -Wizard $wizHwnd -Path $wrongKey) $wrongKey
    [void](Click-WizardButton -Wizard $wizHwnd -Pattern '^&?Next>?$|^&?Berikutnya>?$' -Label 'Next (Key salah)')
    $wrongDlg = Wait-SetupDialog -ProcessId $wizardPid -TimeoutMs 15000
    Check 'kunci salah menampilkan dialog penolakan' ($null -ne $wrongDlg) ''
    if ($wrongDlg) {
        $wrongText = Get-DialogText -Hwnd $wrongDlg.Handle
        Log "dialog kunci salah: title='$($wrongDlg.Title)' text='$wrongText'"
        Check 'dialog kunci salah menjelaskan kegagalan validasi' ($wrongText -match 'kunci|key|valid|gagal|salah|error|invalid|wrong') $wrongText
        Shot 'wizard-kunci-salah'
        [void](Close-DialogButton -Hwnd $wrongDlg.Handle -Kind OK)
        [void](Wait-WindowGone -Hwnd $wrongDlg.Handle -TimeoutMs 5000)
    }
    Start-Sleep -Milliseconds 700
    $stillKey = Get-WizardTexts $wizHwnd
    Check 'wizard tetap di halaman Backup Key setelah kunci salah' (($stillKey -match 'backup\.key|Backup Key|Kunci Backup') -and ($stillKey -notmatch 'Start with clean data|Mulai dengan data bersih')) ''
    Check 'field kunci terisi path kunci terenkripsi' (Set-WizardEditValue -Wizard $wizHwnd -Path $encryptedKeyFile) $encryptedKeyFile
    [void](Click-WizardButton -Wizard $wizHwnd -Pattern '^&?Next>?$|^&?Berikutnya>?$' -Label 'Next (Kunci terenkripsi)')
    $keyPassOk = Wait-WizardText -Wizard $wizHwnd -Pattern 'Encrypted Backup Key|Kata Sandi Kunci Backup' -TimeoutMs 10000
    Check 'halaman Kata Sandi Kunci Backup tampil untuk kunci terenkripsi' $keyPassOk ''
    Check 'halaman Kata Sandi Kunci Backup menjelaskan kunci terenkripsi' ((Get-WizardTexts $wizHwnd) -match 'password-protected|HEEPOS-BACKUP-KEY-AESGCM-1|terkunci|kata sandi') ''
    Shot 'wizard-kata-sandi-kunci'
    Check 'field kata sandi kunci terisi kata sandi salah' (Set-WizardPasswordValue -Wizard $wizHwnd -Value 'Sandi-salah-uji-123') ''
    [void](Click-WizardButton -Wizard $wizHwnd -Pattern '^&?Next>?$|^&?Berikutnya>?$' -Label 'Next (Kata sandi salah)')
    $passWrongDlg = Wait-SetupDialog -ProcessId $wizardPid -TimeoutMs 15000
    Check 'kata sandi kunci salah menampilkan dialog penolakan' ($null -ne $passWrongDlg) ''
    if ($passWrongDlg) {
        $passWrongText = Get-DialogText -Hwnd $passWrongDlg.Handle
        Log "dialog kata sandi kunci salah: title='$($passWrongDlg.Title)' text='$passWrongText'"
        Check 'dialog kata sandi kunci salah menjelaskan kegagalan dekripsi' ($passWrongText -match 'Kata sandi|password|salah|rusak|invalid|wrong') $passWrongText
        Shot 'wizard-kata-sandi-kunci-salah'
        [void](Close-DialogButton -Hwnd $passWrongDlg.Handle -Kind OK)
        [void](Wait-WindowGone -Hwnd $passWrongDlg.Handle -TimeoutMs 5000)
    }
    Start-Sleep -Milliseconds 700
    $stillPass = Get-WizardTexts $wizHwnd
    Check 'wizard tetap di halaman Kata Sandi Kunci Backup setelah kata sandi salah' (($stillPass -match 'Encrypted Backup Key|Kata Sandi Kunci Backup|password-protected') -and ($stillPass -notmatch 'Start with clean data|Mulai dengan data bersih')) ''
    Check 'field kata sandi kunci terisi kata sandi benar' (Set-WizardPasswordValue -Wizard $wizHwnd -Value $encryptedKeyPassword) ''
    [void](Click-WizardButton -Wizard $wizHwnd -Pattern '^&?Next>?$|^&?Berikutnya>?$' -Label 'Next (Kata sandi benar)')
    $confirmDlg = Wait-SetupDialog -ProcessId $wizardPid -TimeoutMs 20000
    Check 'dialog konfirmasi restore muncul' ($null -ne $confirmDlg) ''
    if ($confirmDlg) {
        $confirmText = Get-DialogText -Hwnd $confirmDlg.Handle
        Log "dialog konfirmasi restore: title='$($confirmDlg.Title)' text='$confirmText' buttons=$([UiNative]::DialogButtonTexts($confirmDlg.Handle))"
        Check 'konfirmasi restore menyebut data lama dicadangkan dan diganti' ($confirmText -match 'backed up|dicadangkan') $confirmText
        Shot 'wizard-konfirmasi-restore'
        [void](Close-DialogButton -Hwnd $confirmDlg.Handle -Kind YES)
        [void](Wait-WindowGone -Hwnd $confirmDlg.Handle -TimeoutMs 5000)
    }

    $cleanOk = Wait-WizardText -Wizard $wizHwnd -Pattern 'Clean Data|Data Bersih' -TimeoutMs 10000
    Check 'halaman Clean Data tampil' $cleanOk ''
    Check 'halaman Clean Data menyebut data lama tidak dihapus' ((Get-WizardTexts $wizHwnd) -match 'HeePOS-cadangan') ''
    Shot 'wizard-clean-data'
    [void](Click-WizardButton -Wizard $wizHwnd -Pattern '^&?Next>?$|^&?Berikutnya>?$' -Label 'Next (Clean Data)')

    $tasksOk = Wait-WizardText -Wizard $wizHwnd -Pattern 'Additional Tasks|Select Additional|Tugas Tambahan' -TimeoutMs 10000
    Check 'halaman Additional Tasks tampil' $tasksOk ''
    Shot 'wizard-tasks'
    [void](Click-WizardButton -Wizard $wizHwnd -Pattern '^&?Next>?$|^&?Berikutnya>?$' -Label 'Next (Tasks)')

    $readyOk = Wait-WizardText -Wizard $wizHwnd -Pattern 'Ready to Install|Siap Memasang' -TimeoutMs 10000
    Check 'halaman Ready to Install tampil' $readyOk ''
    Shot 'wizard-ready'
    [void](Click-WizardButton -Wizard $wizHwnd -Pattern '^&?Install$|^&?Pasang$' -Label 'Install')

    $infoClicked = $false
    $finishReady = $false
    $swFinish = [Diagnostics.Stopwatch]::StartNew()
    while ($swFinish.ElapsedMilliseconds -lt 120000) {
        $finishBtn = Find-WizardButton -Wizard $wizHwnd -Pattern '^&?Finish$|^&?Selesai$' -TimeoutMs 300
        if ($null -ne $finishBtn) { $finishReady = $true; break }
        $pageText = Get-WizardTexts $wizHwnd
        if (-not $infoClicked -and $pageText -match 'Please read the following important information|When you are ready to continue with Setup, click Next|Bacalah informasi penting') {
            $infoClicked = $true
            Shot 'wizard-informasi-setelah-install'
            [void](Click-WizardButton -Wizard $wizHwnd -Pattern '^&?Next>?$|^&?Berikutnya>?$' -Label 'Next (Information)')
            Start-Sleep -Milliseconds 700
        }
        Start-Sleep -Milliseconds 300
    }
    Check 'tombol Finish pada wizard tampil setelah restore' $finishReady ''
    if (-not $finishReady) { Shot 'wizard-tidak-selesai'; Log ("teks akhir wizard: " + (Get-WizardTexts $wizHwnd)) }
    else {
        Start-Sleep -Milliseconds 500
        Shot 'wizard-selesai'
        $finishClicked = Click-WizardButton -Wizard $wizHwnd -Pattern '^&?Finish$|^&?Selesai$' -Label 'Finish'
        Check 'tombol Finish pada wizard ditemukan dan diklik' $finishClicked ''
        $swExit = [Diagnostics.Stopwatch]::StartNew()
        while ($swExit.ElapsedMilliseconds -lt 20000 -and (Get-Process -Id $wizardPid -ErrorAction SilentlyContinue)) { Start-Sleep -Milliseconds 250 }
        Check 'proses installer selesai setelah Finish' (-not (Get-Process -Id $wizardPid -ErrorAction SilentlyContinue)) ''
    }

    $appExe = Join-Path $env:LOCALAPPDATA 'Programs\HeePOS\HeePOS.exe'
    $dataDir = Join-Path $env:LOCALAPPDATA 'HeePOS'
    Check 'aplikasi terpasang' (Test-Path -LiteralPath $appExe) $appExe
    $dbPath = Join-Path $dataDir 'pos.db'
    $restoreInfo = Join-Path $dataDir 'restore-info.txt'
    Check 'database hasil restore ada di folder data' ((Test-Path -LiteralPath $dbPath) -and ((Get-Item -LiteralPath $dbPath).Length -gt 0)) $dbPath
    Check 'restore-info.txt dibuat installer' (Test-Path -LiteralPath $restoreInfo) $restoreInfo
    if (Test-Path -LiteralPath $restoreInfo) {
        $restoreInfoText = [IO.File]::ReadAllText($restoreInfo)
        Log "restore-info: $($restoreInfoText -replace '\r?\n', ' | ')"
        Check 'restore-info menunjuk backup sumber' ($restoreInfoText -match 'valid-v') ''
    }
    $installedKey = Join-Path $dataDir 'backup.key'
    Check 'kunci backup fixture diimpor ke folder data' (Test-Path -LiteralPath $installedKey) $installedKey
    if (Test-Path -LiteralPath $installedKey) {
        $installedBytes = [IO.File]::ReadAllBytes($installedKey)
        $installedHeader = [Text.Encoding]::ASCII.GetString($installedBytes, 0, [Math]::Min(25, $installedBytes.Length))
        $installedKeyHash = (Get-FileHash -LiteralPath $installedKey -Algorithm SHA256).Hash
        $importedValid = ($installedHeader -eq 'HEEPOS-BACKUP-KEY-DPAPI-1' -and $installedBytes.Length -ne 32) -or
            ($installedKeyHash -eq $fixtureKeyHash)
        Check 'kunci backup hasil impor tersedia (mentah portabel atau terlindungi DPAPI)' $importedValid "length=$($installedBytes.Length)"
    }

    $app = Get-Process -Name HeePOS -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $app) { $app = Start-Process -FilePath $appExe -WorkingDirectory (Split-Path $appExe -Parent) -PassThru }
    else { Log "aplikasi sudah dijalankan installer postinstall pid=$($app.Id)" }
    $auth = Wait-AppWindow -ProcessId $app.Id -Title 'Buat akun pemilik' -TimeoutMs 30000
    Check 'halaman Buat akun pemilik muncul pada data hasil restore tanpa akun' ($null -ne $auth) ''
    if ($null -eq $auth) {
        $wins = @([UiNative]::TopWindows() | Where-Object { $_.Pid -eq $app.Id -and $_.Visible } | ForEach-Object { $_.ToString() }) -join "`n"
        Log "jendela app: $wins"
    }
    $authRoot = Uia-Root -Hwnd $auth.Handle
    $edits = @(Get-EditElementsSorted $authRoot)
    Check 'form akun pemilik punya 4 isian' ($edits.Count -ge 4) "count=$($edits.Count)"
    $values = @($OwnerUser, $OwnerName, $OwnerPass, $OwnerPass)
    for ($i = 0; $i -lt 4; $i++) { Set-UiaValue -Element $edits[$i] -Value $values[$i] }
    Start-Sleep -Milliseconds 300
    Invoke-Button -Root $authRoot -Name 'Buat akun' -TimeoutMs 5000
    Check 'akun pemilik dibuat pada data hasil restore' (Wait-WindowGone -Hwnd $auth.Handle -TimeoutMs 8000) ''
    $main = Wait-AppWindow -ProcessId $app.Id -Title 'HeePOS' -Exact -TimeoutMs 15000
    Check 'jendela utama terbuka' ($null -ne $main) ''
    $migratedKeyBytes = [IO.File]::ReadAllBytes($installedKey)
    $migratedKeyHeader = [Text.Encoding]::ASCII.GetString($migratedKeyBytes, 0, [Math]::Min(25, $migratedKeyBytes.Length))
    Check 'kunci backup lokal dimigrasikan ke DPAPI setelah aplikasi dibuka' ($migratedKeyHeader -eq 'HEEPOS-BACKUP-KEY-DPAPI-1' -and $migratedKeyBytes.Length -ne 32) "length=$($migratedKeyBytes.Length)"
    Check 'prompt awal ditangani' (Resolve-StartupPrompts -ProcessId $app.Id -MainHwnd $main.Handle -TimeoutMs 20000) ''
    $mainRoot = Uia-Root -Hwnd $main.Handle
    Shot 'app-restored-beranda'

    Check 'buka menu Pengaturan' (Select-Nav -MainRoot $mainRoot -Title 'Pengaturan') ''
    Check 'pilih tab Toko' (Select-TabItem -Root $mainRoot -Name 'Toko')
    $storeEdit = Find-EditNearLabel -Root $mainRoot -Label 'Nama toko'
    $storeValue = ''
    if ($null -ne $storeEdit) {
        try { $storeValue = [string]$storeEdit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value } catch { }
    }
    Check 'nama toko dari backup fixture pulih' ($storeValue -match 'QA sintetis') "nama='$storeValue'"
    Shot 'app-restored-toko'

    Check 'buka menu Produk' (Select-Nav -MainRoot $mainRoot -Title 'Produk') ''
    $productEl = Find-UiaRegex -Root $mainRoot -Pattern 'Produk QA' -TimeoutMs 10000
    Check 'produk dari backup fixture tampil di daftar produk' ($null -ne $productEl) ''
    Shot 'app-restored-produk'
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
