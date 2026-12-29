# Dijalankan sebagai user lokal standar "qa" di Windows Sandbox.
# Menguji PIN Pemilik sebagai gerbang step-up (salah/tolak/batal/benar) dan
# kunci otomatis idle yang menutup dialog modal lalu mengunci sesi.
param(
    [Parameter(Mandatory = $true)][string]$Installer
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
. (Join-Path $PSScriptRoot 'UiTestLib.ps1')

$hasil = Join-Path $PSScriptRoot 'hasil-audit-ux'
$shots = Join-Path $hasil 'screenshots'
New-Item -ItemType Directory -Force -Path $shots | Out-Null
$logPath = Join-Path $hasil 'ui-log.txt'
$checks = New-Object 'System.Collections.Generic.List[object]'
$script:failures = 0
$script:shotSeq = 0
$OwnerUser = 'pemilik'
$OwnerName = 'Budi Santoso'
$OwnerPass = 'HeePos2026'
$OwnerPin = '1234'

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
    return Find-EditNearElement -Root $Root -LabelEl $labelEl
}
function Find-EditNearLabelRegex([object]$Root, [string]$Pattern, [int]$TimeoutMs = 3000) {
    $labelEl = Find-UiaRegex -Root $Root -Pattern $Pattern -TimeoutMs $TimeoutMs -ControlType ([System.Windows.Automation.ControlType]::Text)
    if ($null -eq $labelEl) { return $null }
    return Find-EditNearElement -Root $Root -LabelEl $labelEl
}
function Find-EditNearElement([object]$Root, [object]$LabelEl) {
    $lr = $LabelEl.Current.BoundingRectangle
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
    $node = $walker.GetParent($LabelEl)
    for ($depth = 0; $depth -lt 4 -and $null -ne $node; $depth++) {
        $edits = @(Get-UiaAll -Root $node -ControlType ([System.Windows.Automation.ControlType]::Edit))
        if ($edits.Count -eq 1) { return $edits[0] }
        $node = $walker.GetParent($node)
    }
    return $null
}
function Set-Field([object]$Root, [string]$Label, [string]$Value) {
    $edit = Find-EditNearLabel -Root $Root -Label $Label
    if ($null -eq $edit) { throw "Field '$Label' tidak ditemukan." }
    Set-UiaValue -Element $edit -Value $Value
    Start-Sleep -Milliseconds 150
    return $true
}
function Get-Field([object]$Root, [string]$Label) {
    $edit = Find-EditNearLabel -Root $Root -Label $Label
    if ($null -eq $edit) { return '' }
    try { return [string]$edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value } catch { return '' }
}
function Count-UiaRegex([object]$Root, [string]$Pattern) {
    $count = 0
    foreach ($el in @(Get-UiaAll -Root $Root)) {
        try {
            $name = [string]$el.Current.Name
            if ($name -and [regex]::IsMatch($name, $Pattern)) { $count++ }
        } catch { }
    }
    return $count
}
function Wait-UiaCountAbove([object]$Root, [string]$Pattern, [int]$Before, [int]$TimeoutMs = 15000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        if ((Count-UiaRegex -Root $Root -Pattern $Pattern) -gt $Before) { return $true }
        Start-Sleep -Milliseconds 250
    } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
    return $false
}
function Set-SecretBox([object]$Root, [string]$Id, [int]$FallbackIndex, [string]$Value, [IntPtr]$WindowHwnd) {
    $el = Find-UiaById -Root $Root -Id $Id -TimeoutMs 2500
    if ($null -eq $el) {
        $edits = @(Get-EditElementsSorted $Root)
        Log "kontrol '$Id' tidak ditemukan; fallback edit index=$FallbackIndex dari $($edits.Count)"
        if ($edits.Count -gt $FallbackIndex) { $el = $edits[$FallbackIndex] }
    }
    if ($null -eq $el) { throw "Kontrol rahasia '$Id' tidak ditemukan." }
    try {
        $vp = $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
        $vp.SetValue($Value)
        Start-Sleep -Milliseconds 150
        Log "secret '$Id' diisi via ValuePattern"
        return $true
    } catch { Log "ValuePattern '$Id' gagal: $($_.Exception.Message)" }
    [UiNative]::Activate($WindowHwnd)
    Start-Sleep -Milliseconds 200
    $r = $el.Current.BoundingRectangle
    [UiNative]::ClickAt([int]($r.Left + $r.Width / 2), [int]($r.Top + $r.Height / 2))
    Start-Sleep -Milliseconds 150
    [System.Windows.Forms.SendKeys]::SendWait('^a')
    [System.Windows.Forms.SendKeys]::SendWait($Value)
    Start-Sleep -Milliseconds 150
    Log "secret '$Id' diisi via keyboard"
    return $true
}
function Get-TotpCode([string]$Secret) {
    $clean = ($Secret -replace '\s', '').ToUpperInvariant().TrimEnd('=')
    $alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'
    $bytes = New-Object 'System.Collections.Generic.List[byte]'
    $buffer = 0; $bitsLeft = 0
    foreach ($ch in $clean.ToCharArray()) {
        $idx = $alphabet.IndexOf($ch)
        if ($idx -lt 0) { throw "Secret base32 tidak valid: $ch" }
        $buffer = (($buffer -shl 5) -bor $idx)
        $bitsLeft += 5
        if ($bitsLeft -ge 8) {
            $bitsLeft -= 8
            $bytes.Add([byte](($buffer -shr $bitsLeft) -band 0xFF))
        }
    }
    $key = [byte[]]$bytes.ToArray()
    $step = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds() / 30
    $counter = New-Object byte[] 8
    for ($i = 7; $i -ge 0; $i--) {
        $counter[$i] = [byte]($step -band 0xFF)
        $step = $step -shr 8
    }
    $hmac = New-Object System.Security.Cryptography.HMACSHA1 -ArgumentList (,$key)
    try { $hash = $hmac.ComputeHash($counter) } finally { $hmac.Dispose() }
    $offset = $hash[19] -band 0x0F
    $binary = (($hash[$offset] -band 0x7F) -shl 24) -bor
        (($hash[$offset + 1] -band 0xFF) -shl 16) -bor
        (($hash[$offset + 2] -band 0xFF) -shl 8) -bor
        ($hash[$offset + 3] -band 0xFF)
    return ($binary % 1000000).ToString('000000')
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
function Wait-NativeDialog([int]$ProcessId, [string]$TitlePattern, [int]$TimeoutMs = 15000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        foreach ($d in @([UiNative]::TopWindows() | Where-Object { $_.Visible -and $_.Pid -eq $ProcessId -and $_.Class -eq '#32770' -and $_.Title -match $TitlePattern })) {
            return $d
        }
        Start-Sleep -Milliseconds 250
    } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
    return $null
}
function Wait-WindowTitle([int]$ProcessId, [string]$Title, [int]$TimeoutMs = 15000) {
    return Wait-TopWindow -TimeoutMs $TimeoutMs -Description $Title -Predicate {
        param($w) $w.Pid -eq $ProcessId -and $w.Visible -and $w.Title -eq $Title
    }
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
        if ($quiet -ge 2000 -and [UiNative]::IsWindow($MainHwnd) -and [UiNative]::IsEnabledWindow($MainHwnd)) {
            $busy = @($wins | Where-Object { $_.Class -eq '#32770' -or ($_.Class -like 'HwndWrapper*' -and $_.Title -eq 'Amankan Kunci Backup') })
            if ($busy.Count -eq 0) { return $true }
        }
        Start-Sleep -Milliseconds 200
    }
    return $false
}

$fatal = $null
try {
    $appExe = Join-Path $env:LOCALAPPDATA 'Programs\HeePOS\HeePOS.exe'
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
    Check 'pilih tab Keamanan' (Select-TabItem -Root $mainRoot -Name 'Keamanan')

    # ---------- Aktifkan PIN lewat UI ----------
    $pinButton = Find-UiaByName -Root $mainRoot -Name 'Aktifkan PIN + Authenticator' -TimeoutMs 5000 -ControlType ([System.Windows.Automation.ControlType]::Button)
    Check 'tombol Aktifkan PIN + Authenticator tersedia' ($null -ne $pinButton) ''
    Invoke-Element -Element $pinButton
    $setup = Wait-WindowTitle -ProcessId $app.Id -Title 'Aktifkan PIN' -TimeoutMs 8000
    Check 'dialog Aktifkan PIN terbuka' ($null -ne $setup) ''
    $setupRoot = Uia-Root -Hwnd $setup.Handle
    Check 'isi PIN baru' (Set-SecretBox -Root $setupRoot -Id 'PinBox' -FallbackIndex 0 -Value $OwnerPin -WindowHwnd $setup.Handle) ''
    Check 'isi ulangi PIN' (Set-SecretBox -Root $setupRoot -Id 'ConfirmBox' -FallbackIndex 1 -Value $OwnerPin -WindowHwnd $setup.Handle) ''
    Invoke-Button -Root $setupRoot -Name 'Lanjut' -TimeoutMs 5000
    $secretEl = Find-UiaById -Root $setupRoot -Id 'SecretText' -TimeoutMs 6000
    if ($null -eq $secretEl) { $secretEl = Find-UiaRegex -Root $setupRoot -Pattern '^[A-Z2-7]{4}( [A-Z2-7]{4}){2,}' -TimeoutMs 2000 }
    Check 'halaman authenticator menampilkan kode manual' ($null -ne $secretEl) ''
    $secret = ([string]$secretEl.Current.Name -replace '\s', '').ToUpperInvariant()
    Log "secret base32 length=$($secret.Length)"
    $sec = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds() % 30
    if ($sec -ge 25) { Start-Sleep -Seconds (31 - $sec) }
    $totp = Get-TotpCode -Secret $secret
    Log "kode TOTP dihitung length=$($totp.Length)"
    $codeBox = Find-UiaById -Root $setupRoot -Id 'CodeBox' -TimeoutMs 4000
    if ($null -ne $codeBox) { Set-UiaValue -Element $codeBox -Value $totp }
    else { throw 'CodeBox authenticator tidak ditemukan.' }
    Start-Sleep -Milliseconds 250
    Invoke-Button -Root $setupRoot -Name 'Aktifkan PIN' -TimeoutMs 5000
    Check 'dialog aktivasi PIN tertutup' (Wait-WindowGone -Hwnd $setup.Handle -TimeoutMs 8000) ''
    $pinInfo = Wait-NativeDialog -ProcessId $app.Id -TitlePattern '^Keamanan$' -TimeoutMs 10000
    Check 'dialog sukses aktivasi PIN muncul' ($null -ne $pinInfo) ''
    if ($pinInfo) {
        $pinInfoText = Get-DialogText -Hwnd $pinInfo.Handle
        Check 'dialog sukses menyebut PIN dan authenticator aktif' ($pinInfoText -match 'PIN dan authenticator aktif') $pinInfoText
        [void](Close-DialogButton -Hwnd $pinInfo.Handle -Kind OK)
        [void](Wait-WindowGone -Hwnd $pinInfo.Handle -TimeoutMs 5000)
    }
    $disableBtn = Find-UiaByName -Root $mainRoot -Name 'Nonaktifkan PIN' -TimeoutMs 4000 -ControlType ([System.Windows.Automation.ControlType]::Button)
    Check 'tombol Nonaktifkan PIN tersedia setelah aktivasi' ($null -ne $disableBtn) ''
    Shot 'pin-aktif'

    # ---------- PIN step-up pada aksi Sinkronisasi ----------
    Check 'buka menu Sinkronisasi' (Select-Nav -MainRoot $mainRoot -Title 'Sinkronisasi') ''
    Check 'isi nama perangkat Terminal PIN QA' (Set-Field -Root $mainRoot -Label 'Nama perangkat' -Value 'Terminal PIN QA') ''
    $saveHintCount = Count-UiaRegex -Root $mainRoot -Pattern 'Pengaturan sinkronisasi disimpan dan diterapkan'
    Invoke-Button -Root $mainRoot -Name 'Simpan & Terapkan' -TimeoutMs 5000
    $pinDlg = Wait-WindowTitle -ProcessId $app.Id -Title 'PIN Pemilik' -TimeoutMs 8000
    Check 'dialog PIN muncul untuk aksi tulis sensitif' ($null -ne $pinDlg) ''
    $pinRoot = Uia-Root -Hwnd $pinDlg.Handle
    Check 'isi PIN salah' (Set-SecretBox -Root $pinRoot -Id 'PinBox' -FallbackIndex 0 -Value '9999' -WindowHwnd $pinDlg.Handle) ''
    Invoke-Button -Root $pinRoot -Name 'Masuk' -TimeoutMs 5000
    $wrongMsg = Find-UiaRegex -Root $pinRoot -Pattern 'PIN salah' -TimeoutMs 4000
    Check 'PIN salah menampilkan pesan dan tidak menutup dialog' ($null -ne $wrongMsg -and [UiNative]::IsWindow($pinDlg.Handle)) $(if ($wrongMsg) { $wrongMsg.Current.Name } else { '' })
    Shot 'pin-salah'
    Check 'isi PIN benar' (Set-SecretBox -Root $pinRoot -Id 'PinBox' -FallbackIndex 0 -Value $OwnerPin -WindowHwnd $pinDlg.Handle) ''
    Invoke-Button -Root $pinRoot -Name 'Masuk' -TimeoutMs 5000
    Check 'dialog PIN tertutup setelah PIN benar' (Wait-WindowGone -Hwnd $pinDlg.Handle -TimeoutMs 6000) ''
    Check 'aksi tulis dilanjutkan setelah PIN benar' (Wait-UiaCountAbove -Root $mainRoot -Pattern 'Pengaturan sinkronisasi disimpan dan diterapkan' -Before $saveHintCount -TimeoutMs 10000) ''
    Check 'nama perangkat tersimpan setelah PIN benar' ((Get-Field -Root $mainRoot -Label 'Nama perangkat') -eq 'Terminal PIN QA') ''
    Shot 'pin-benar-tersimpan'

    # Batal PIN tidak boleh menyimpan perubahan.
    Check 'ubah nama perangkat menjadi Tidak Jadi' (Set-Field -Root $mainRoot -Label 'Nama perangkat' -Value 'Tidak Jadi') ''
    $savedHintCount = Count-UiaRegex -Root $mainRoot -Pattern 'Pengaturan sinkronisasi disimpan dan diterapkan'
    Invoke-Button -Root $mainRoot -Name 'Simpan & Terapkan' -TimeoutMs 5000
    $pinCancel = Wait-WindowTitle -ProcessId $app.Id -Title 'PIN Pemilik' -TimeoutMs 8000
    Check 'dialog PIN muncul untuk aksi yang akan dibatalkan' ($null -ne $pinCancel) ''
    if ($pinCancel) {
        Invoke-Button -Root (Uia-Root -Hwnd $pinCancel.Handle) -Name 'Batal' -TimeoutMs 5000
        Check 'dialog PIN tertutup setelah Batal' (Wait-WindowGone -Hwnd $pinCancel.Handle -TimeoutMs 5000) ''
    }
    Start-Sleep -Milliseconds 700
    Check 'tidak ada pesan simpan setelah PIN dibatalkan' ((Count-UiaRegex -Root $mainRoot -Pattern 'Pengaturan sinkronisasi disimpan dan diterapkan') -eq $savedHintCount) ''
    Check 'kembali ke Beranda sebelum cek nilai tersimpan' (Select-Nav -MainRoot $mainRoot -Title 'Beranda') ''
    Check 'buka Sinkronisasi ulang' (Select-Nav -MainRoot $mainRoot -Title 'Sinkronisasi') ''
    Check 'perubahan yang dibatalkan tidak tersimpan' ((Get-Field -Root $mainRoot -Label 'Nama perangkat') -eq 'Terminal PIN QA') ''

    # ---------- Konfigurasi kunci otomatis 1 menit ----------
    Check 'buka Pengaturan untuk kunci otomatis' (Select-Nav -MainRoot $mainRoot -Title 'Pengaturan') ''
    Check 'pilih tab Keamanan untuk kunci otomatis' (Select-TabItem -Root $mainRoot -Name 'Keamanan') ''
    $idleEdit = Find-EditNearLabelRegex -Root $mainRoot -Pattern '^Batas tidak aktif'
    Check 'field batas tidak aktif ditemukan' ($null -ne $idleEdit) ''
    Set-UiaValue -Element $idleEdit -Value '1'
    Start-Sleep -Milliseconds 200
    Invoke-Button -Root $mainRoot -Name 'Simpan Kunci Otomatis' -TimeoutMs 5000
    $pinIdle = Wait-WindowTitle -ProcessId $app.Id -Title 'PIN Pemilik' -TimeoutMs 8000
    Check 'dialog PIN muncul saat menyimpan kunci otomatis' ($null -ne $pinIdle) ''
    if ($pinIdle) {
        $pinIdleRoot = Uia-Root -Hwnd $pinIdle.Handle
        [void](Set-SecretBox -Root $pinIdleRoot -Id 'PinBox' -FallbackIndex 0 -Value $OwnerPin -WindowHwnd $pinIdle.Handle)
        Invoke-Button -Root $pinIdleRoot -Name 'Masuk' -TimeoutMs 5000
        Check 'dialog PIN kunci otomatis tertutup' (Wait-WindowGone -Hwnd $pinIdle.Handle -TimeoutMs 6000) ''
    }
    $idleInfo = Wait-NativeDialog -ProcessId $app.Id -TitlePattern '^Kunci Otomatis$' -TimeoutMs 10000
    Check 'dialog konfirmasi kunci otomatis muncul' ($null -ne $idleInfo) ''
    if ($idleInfo) {
        $idleText = Get-DialogText -Hwnd $idleInfo.Handle
        Check 'kunci otomatis diatur 1 menit' ($idleText -match 'setelah 1 menit tanpa aktivitas') $idleText
        [void](Close-DialogButton -Hwnd $idleInfo.Handle -Kind OK)
        [void](Wait-WindowGone -Hwnd $idleInfo.Handle -TimeoutMs 5000)
    }
    Shot 'idle-lock-dikonfigurasi'

    # ---------- Dialog modal terbuka saat idle ----------
    Check 'buka menu Promo & Member' (Select-Nav -MainRoot $mainRoot -Title 'Promo & Member') ''
    Invoke-Button -Root $mainRoot -Name 'Kelola Voucher' -TimeoutMs 5000
    $voucher = Wait-WindowTitle -ProcessId $app.Id -Title 'Voucher' -TimeoutMs 8000
    Check 'dialog modal Voucher terbuka' ($null -ne $voucher) ''
    $voucherHwnd = $voucher.Handle
    $idleSw = [Diagnostics.Stopwatch]::StartNew()
    $login = $null
    while ($idleSw.Elapsed.TotalSeconds -lt 110) {
        foreach ($w in [UiNative]::TopWindows()) {
            if ($w.Visible -and $w.Pid -eq $app.Id -and $w.Title -like '*Masuk operator*') { $login = $w; break }
        }
        if ($null -ne $login) { break }
        Start-Sleep -Seconds 2
    }
    $idleElapsed = [math]::Round($idleSw.Elapsed.TotalSeconds, 1)
    Log "idle lock muncul setelah ${idleElapsed}s; login=$($null -ne $login) voucherMasih=$([UiNative]::IsWindow($voucherHwnd))"
    Check 'kunci otomatis mengunci sesi saat dialog modal terbuka' ($null -ne $login) "elapsed=${idleElapsed}s"
    Check 'dialog modal ditutup oleh kunci otomatis' (-not [UiNative]::IsWindow($voucherHwnd)) ''
    Shot 'idle-lock-login'
    if ($login) {
        $loginRoot = Uia-Root -Hwnd $login.Handle
        $loginEdits = @(Get-EditElementsSorted $loginRoot)
        Check 'form login setelah kunci otomatis punya 2 isian' ($loginEdits.Count -ge 2) "count=$($loginEdits.Count)"
        Set-UiaValue -Element $loginEdits[0] -Value $OwnerUser
        Set-UiaValue -Element $loginEdits[1] -Value $OwnerPass
        Start-Sleep -Milliseconds 250
        Invoke-Button -Root $loginRoot -Name 'Masuk' -TimeoutMs 5000
        Check 'login ulang setelah kunci otomatis berhasil' (Wait-WindowGone -Hwnd $login.Handle -TimeoutMs 8000) ''
        $mainAgain = Wait-AppWindow -ProcessId $app.Id -Title 'HeePOS' -Exact -TimeoutMs 10000
        Check 'jendela utama kembali aktif setelah login ulang' ($null -ne $mainAgain -and [UiNative]::IsEnabledWindow($mainAgain.Handle)) ''
        Shot 'idle-lock-login-ulang'
    }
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
