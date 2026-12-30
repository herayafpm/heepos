# Pemindai rahasia lokal untuk file yang dilacak Git (atau seluruh working tree dengan -IncludeIgnored).
# Memeriksa pola kunci/token umum dan nama berkas sensitif. Tidak menggantikan
# GitHub Secret Protection (validity checks / non-provider patterns berbayar).
param(
    [string]$Root = (Join-Path $PSScriptRoot '..'),
    [switch]$IncludeIgnored
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath($Root)
if (-not (Test-Path -LiteralPath $root -PathType Container)) { throw "Folder sumber tidak ditemukan: $root" }

$gitDir = Join-Path $root '.git'
if ((Test-Path -LiteralPath $gitDir) -and -not $IncludeIgnored) {
    $raw = & git -C $root ls-files -z 2>$null
    if ($LASTEXITCODE -ne 0) { throw "Gagal membaca daftar file Git di $root." }
    $files = @($raw -split "`0" | Where-Object { $_ })
} else {
    $excluded = '[\\/](\.git|bin|obj|publish|build-stage|output|packages|TestResults|hasil)[\\/]'
    $files = @(Get-ChildItem -LiteralPath $root -Recurse -File -Force |
        Where-Object { $_.FullName -notmatch $excluded } |
        ForEach-Object { $_.FullName.Substring($root.Length).TrimStart('\', '/').Replace('\', '/') })
}

$sensitiveNames = '(\.pfx|\.p12|\.private\.pem|(^|/)backup\.key)$'
$skipExtensions = @('.png','.jpg','.jpeg','.gif','.ico','.bmp','.webp','.exe','.dll','.so','.dylib','.zip','.gz','.7z',
    '.db','.xlsx','.xls','.docx','.pdf','.woff','.woff2','.ttf','.otf','.eot','.bin','.lock')
$patterns = [ordered]@{
    'private-key-block' = '-----BEGIN (?:RSA |EC |DSA |OPENSSH |PGP )?PRIVATE KEY-----'
    'github-token' = '\b(?:gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{20,})\b'
    'aws-access-key' = '\bAKIA[0-9A-Z]{16}\b'
    'slack-token' = '\bxox[baprs]-[A-Za-z0-9-]{10,}\b'
    'stripe-live-key' = '\bsk_live_[0-9a-zA-Z]{16,}\b'
    'google-api-key' = '\bAIza[0-9A-Za-z_-]{35}\b'
    'azure-storage-key' = 'AccountKey=[A-Za-z0-9+/=]{40,}'
    'telegram-bot-token' = '\b\d{8,10}:[A-Za-z0-9_-]{35}\b'
}

$findings = New-Object 'System.Collections.Generic.List[string]'
$scanned = 0
foreach ($relative in $files) {
    $normalized = $relative.Replace('\', '/')
    if ($normalized -match $sensitiveNames) {
        $findings.Add("${normalized}: nama berkas sensitif (kunci/sertifikat) tidak boleh dilacak Git")
        continue
    }
    $ext = [IO.Path]::GetExtension($normalized).ToLowerInvariant()
    if ($skipExtensions -contains $ext) { continue }
    $path = Join-Path $root $normalized
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { continue }
    if ((Get-Item -LiteralPath $path).Length -gt 2MB) { continue }
    try {
        $bytes = [IO.File]::ReadAllBytes($path)
        if ($bytes.Length -eq 0 -or [Array]::IndexOf($bytes, [byte]0) -ge 0) { continue }
        $text = [Text.Encoding]::UTF8.GetString($bytes)
    }
    catch { continue }
    $scanned++
    $lines = $text -split "`r?`n"
    foreach ($patternName in $patterns.Keys) {
        $regex = [regex]::new($patterns[$patternName], [Text.RegularExpressions.RegexOptions]::CultureInvariant)
        for ($i = 0; $i -lt $lines.Length; $i++) {
            if ($regex.IsMatch($lines[$i])) {
                $findings.Add("${normalized}:$($i + 1): pola rahasia '$patternName' terdeteksi")
            }
        }
    }
}

if ($findings.Count -gt 0) {
    foreach ($finding in $findings) { Write-Host "FAIL  $finding" }
    throw "Pemindaian rahasia menemukan $($findings.Count) temuan. Hapus/putar kredensial dan jangan lacak berkas tersebut."
}
Write-Host "PASS  Pemindaian rahasia lokal: $scanned berkas teks diperiksa, 0 temuan."
exit 0
