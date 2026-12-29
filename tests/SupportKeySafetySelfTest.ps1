# Uji mandiri keamanan kunci privat SupportTool: menolak folder repo, tidak menimpa
# kunci lama, membatasi ACL kunci privat, dan token yang diterbitkan dapat diverifikasi.
param(
    [string]$Root = (Join-Path $PSScriptRoot '..'),
    [string]$PosSupportToolExe = ''
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
$script = Join-Path $root 'tools\SupportTool.ps1'
if (-not (Test-Path -LiteralPath $script -PathType Leaf)) { throw "Skrip tidak ditemukan: $script" }
$hostExe = (Get-Process -Id $PID).Path
$temp = Join-Path ([IO.Path]::GetTempPath()) ('heepos-support-key-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp -Force | Out-Null
$insideRepo = Join-Path $root ('tests\support-key-uji-' + [Guid]::NewGuid().ToString('N'))
$posInsideRepo = Join-Path $root ('tests\support-key-pos-uji-' + [Guid]::NewGuid().ToString('N'))
$failures = 0

function Expect([bool]$Condition, [string]$Message) {
    if ($Condition) {
        Write-Host "PASS  $Message"
    }
    else {
        $script:failures++
        Write-Host "FAIL  $Message"
    }
}

function ConvertTo-Base64Url([byte[]]$Bytes) {
    return [Convert]::ToBase64String($Bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_')
}

function ConvertFrom-Base64Url([string]$Text) {
    $s = $Text.Replace('-', '+').Replace('_', '/')
    switch ($s.Length % 4) {
        2 { $s += '==' }
        3 { $s += '=' }
    }
    return ,([Convert]::FromBase64String($s))
}

function Invoke-PowerShellTool([string[]]$ToolArguments) {
    $output = & $hostExe -NoProfile -ExecutionPolicy Bypass -File $script @ToolArguments 2>&1 | Out-String
    $code = $LASTEXITCODE
    return [pscustomobject]@{ Code = $code; Text = $output }
}

function Invoke-PosTool([string[]]$ToolArguments) {
    if ($script:posDll) {
        $output = & $script:dotnetExe $script:posDll @ToolArguments 2>&1 | Out-String
    }
    else {
        $output = & $script:posExe @ToolArguments 2>&1 | Out-String
    }
    $code = $LASTEXITCODE
    return [pscustomobject]@{ Code = $code; Text = $output }
}

function Assert-PrivateAcl([string]$Path, [string]$Label) {
    try {
        $acl = Get-Acl -LiteralPath $Path
        $rules = @($acl.Access | Where-Object { -not $_.IsInherited })
        Expect $acl.AreAccessRulesProtected "$Label mematikan pewarisan ACL"
        Expect ($rules.Count -ge 1) "$Label memberi ACL eksplisit hanya untuk pengguna saat ini"
    }
    catch {
        $script:failures++
        Write-Host "FAIL  $Label ACL tidak dapat diperiksa: $($_.Exception.Message)"
    }
}

function Assert-TokenValid([string]$Output, [string]$PublicPem, [string]$InstallId, [string]$Nonce, [string]$Label) {
    $match = [regex]::Match($Output, '(?m)^([A-Za-z0-9_-]+\.[A-Za-z0-9_-]+)\s*$')
    Expect $match.Success "$Label menerbitkan token"
    if (-not $match.Success) { return }
    $parts = $match.Groups[1].Value.Split('.')
    $payload = ConvertFrom-Base64Url $parts[0]
    $signature = ConvertFrom-Base64Url $parts[1]
    $rsa = [Security.Cryptography.RSA]::Create()
    try {
        $rsa.ImportFromPem($PublicPem)
        $valid = $rsa.VerifyData($payload, $signature,
            [Security.Cryptography.HashAlgorithmName]::SHA256,
            [Security.Cryptography.RSASignaturePadding]::Pss)
        Expect $valid "$Label tanda tangan token valid dengan public key"
    }
    finally { $rsa.Dispose() }
    $document = [Text.Encoding]::UTF8.GetString($payload) | ConvertFrom-Json
    Expect ($document.installId -eq $InstallId -and $document.nonce -eq $Nonce) "$Label payload token sesuai permintaan"
}

try {
    $request = ConvertTo-Base64Url ([Text.Encoding]::UTF8.GetBytes('{"installId":"uji-install-123","nonce":"uji-nonce-456"}'))

    $inside = Invoke-PowerShellTool @('-Command', 'init', '-KeyDir', $insideRepo)
    Expect ($inside.Code -ne 0 -and $inside.Text -match 'repo') 'SupportTool.ps1 menolak init di dalam repo'
    Expect (-not (Test-Path -LiteralPath $insideRepo)) 'SupportTool.ps1 tidak membuat folder kunci di dalam repo'

    $keyDir = Join-Path $temp 'support-script'
    $created = Invoke-PowerShellTool @('-Command', 'init', '-KeyDir', $keyDir)
    $privateFile = Join-Path $keyDir 'support-key.private.pem'
    $publicFile = Join-Path $keyDir 'support-public.pem'
    Expect ($created.Code -eq 0 -and (Test-Path -LiteralPath $privateFile) -and (Test-Path -LiteralPath $publicFile)) 'SupportTool.ps1 membuat kunci di luar repo'
    $privateBefore = if (Test-Path -LiteralPath $privateFile) { [IO.File]::ReadAllText($privateFile) } else { '' }
    Expect ($privateBefore -match 'BEGIN PRIVATE KEY') 'Kunci privat SupportTool.ps1 berformat PEM'
    Assert-PrivateAcl $privateFile 'Kunci privat SupportTool.ps1'

    $reinit = Invoke-PowerShellTool @('-Command', 'init', '-KeyDir', $keyDir)
    Expect ($reinit.Code -ne 0 -and $reinit.Text -match 'tidak akan ditimpa') 'SupportTool.ps1 menolak menimpa kunci lama'
    Expect ([IO.File]::ReadAllText($privateFile) -eq $privateBefore) 'Kunci privat lama tidak berubah setelah init ulang ditolak'

    $insideIssue = Invoke-PowerShellTool @('-Command', 'issue', '-KeyDir', $insideRepo, '-Request', $request)
    Expect ($insideIssue.Code -ne 0 -and $insideIssue.Text -match 'repo') 'SupportTool.ps1 menolak issue dari folder repo'

    $issued = Invoke-PowerShellTool @('-Command', 'issue', '-KeyDir', $keyDir, '-Request', $request, '-Hours', '1')
    Expect ($issued.Code -eq 0) 'SupportTool.ps1 menerbitkan token dari kunci di luar repo'
    Assert-TokenValid $issued.Text ([IO.File]::ReadAllText($publicFile)) 'uji-install-123' 'uji-nonce-456' 'SupportTool.ps1'

    if ($PosSupportToolExe) {
        $posExe = (Resolve-Path -LiteralPath $PosSupportToolExe).Path
        $posDll = if ([IO.Path]::GetExtension($posExe) -eq '.dll') { $posExe }
            elseif (Test-Path -LiteralPath ([IO.Path]::ChangeExtension($posExe, '.dll'))) { [IO.Path]::ChangeExtension($posExe, '.dll') }
            else { '' }
        $dotnetExe = (Get-Command dotnet -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
        $missingOut = Invoke-PosTool @('init')
        Expect ($missingOut.Code -ne 0 -and $missingOut.Text -match '--out') 'PosSupportTool menolak init tanpa --out'

        $posInside = Invoke-PosTool @('init', '--out', $posInsideRepo)
        Expect ($posInside.Code -ne 0 -and $posInside.Text -match 'repo') 'PosSupportTool menolak init di dalam repo'
        Expect (-not (Test-Path -LiteralPath $posInsideRepo)) 'PosSupportTool tidak membuat folder kunci di dalam repo'

        $posKeyDir = Join-Path $temp 'support-exe'
        $posCreated = Invoke-PosTool @('init', '--out', $posKeyDir)
        $posPrivate = Join-Path $posKeyDir 'support-key.private.pem'
        $posPublic = Join-Path $posKeyDir 'support-public.pem'
        Expect ($posCreated.Code -eq 0 -and (Test-Path -LiteralPath $posPrivate) -and (Test-Path -LiteralPath $posPublic)) 'PosSupportTool membuat kunci di luar repo'
        $posPrivateBefore = if (Test-Path -LiteralPath $posPrivate) { [IO.File]::ReadAllText($posPrivate) } else { '' }
        Expect ($posPrivateBefore -match 'BEGIN PRIVATE KEY') 'Kunci privat PosSupportTool berformat PEM'
        Assert-PrivateAcl $posPrivate 'Kunci privat PosSupportTool'

        $posReinit = Invoke-PosTool @('init', '--out', $posKeyDir)
        Expect ($posReinit.Code -ne 0 -and $posReinit.Text -match 'tidak akan ditimpa') 'PosSupportTool menolak menimpa kunci lama'
        Expect ([IO.File]::ReadAllText($posPrivate) -eq $posPrivateBefore) 'Kunci privat PosSupportTool tidak berubah setelah init ulang ditolak'

        $posInsideIssue = Invoke-PosTool @('issue', '--key', $posInsideRepo, '--request', $request)
        Expect ($posInsideIssue.Code -ne 0 -and $posInsideIssue.Text -match 'repo') 'PosSupportTool menolak issue dari folder repo'

        $posIssued = Invoke-PosTool @('issue', '--key', $posKeyDir, '--request', $request, '--hours', '1')
        Expect ($posIssued.Code -eq 0) 'PosSupportTool menerbitkan token dari kunci di luar repo'
        Assert-TokenValid $posIssued.Text ([IO.File]::ReadAllText($posPublic)) 'uji-install-123' 'uji-nonce-456' 'PosSupportTool'
    }
}
finally {
    foreach ($path in @($insideRepo, $posInsideRepo)) {
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force -ErrorAction SilentlyContinue }
    }
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue }
}
if ($failures -gt 0) {
    Write-Host "$failures uji keamanan kunci SupportTool gagal."
    exit 1
}
Write-Host 'Semua uji keamanan kunci SupportTool lulus.'
exit 0
