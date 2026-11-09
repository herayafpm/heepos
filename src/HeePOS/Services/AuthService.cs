using System.Security.Cryptography;
using System.Text;
using HeePOS.Data;

namespace HeePOS.Services;

public sealed class AuthService
{
    private const int Pbkdf2Iterations = 120_000;
    private const int MaxPinAttempts = 5;
    private static readonly TimeSpan PinLockDuration = TimeSpan.FromMinutes(2);
    private readonly SettingsRepository _settings;
    private readonly SupportTokenService _supportTokens;

    public AuthService(SettingsRepository settings, SupportTokenService? supportTokens = null)
    {
        _settings = settings;
        _supportTokens = supportTokens ?? new SupportTokenService();
    }

    public bool PinEnabled => _settings.PinEnabled;
    public bool SupportConfigured => _supportTokens.IsConfigured;
    public string InstallId => _settings.InstallId;

    public bool ValidatePinFormat(string pin)
        => pin.Length is >= 4 and <= 8 && pin.All(char.IsDigit);

    public void SetPin(string pin)
    {
        _settings.SetMany([("pin.hash", BuildPinHash(pin)), ("pin.failed_count", 0), ("pin.locked_until", "")]);
    }

    private string BuildPinHash(string pin)
    {
        if (!ValidatePinFormat(pin))
            throw new InvalidOperationException("PIN harus terdiri dari 4 sampai 8 angka.");
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(pin), salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, 32);
        return $"v1${Pbkdf2Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public int PinAttemptsLeft => Math.Max(0, MaxPinAttempts - _settings.PinFailedCount);

    public int PinLockRemainingSeconds()
    {
        if (string.IsNullOrWhiteSpace(_settings.PinLockedUntil)) return 0;
        var until = Db.ParseDate(_settings.PinLockedUntil);
        if (until <= DateTime.Now) return 0;
        return (int)Math.Ceiling((until - DateTime.Now).TotalSeconds);
    }

    public void ResetPinFailures()
    {
        _settings.SetMany([("pin.failed_count", 0), ("pin.locked_until", "")]);
    }

    public bool VerifyPin(string pin)
    {
        if (PinLockRemainingSeconds() > 0) return false;

        var stored = _settings.PinHash;
        if (string.IsNullOrWhiteSpace(stored)) return false;
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != "v1") return false;
        if (!int.TryParse(parts[1], out var iterations)) return false;

        var valid = false;
        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(
                Encoding.UTF8.GetBytes(pin), salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            valid = CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch
        {
            valid = false;
        }

        if (valid)
        {
            if (_settings.PinFailedCount > 0) ResetPinFailures();
            return true;
        }

        var failed = _settings.PinFailedCount + 1;
        var lockedUntil = failed >= MaxPinAttempts ? Db.Iso(DateTime.Now.Add(PinLockDuration)) : "";
        _settings.SetMany([("pin.failed_count", failed), ("pin.locked_until", lockedUntil)]);
        if (failed >= MaxPinAttempts)
        {
            var until = DateTime.Now.Add(PinLockDuration);
            Audit("pin.failed",
                $"PIN salah {failed} kali. PIN dikunci sampai {until:HH:mm:ss}.");
        }
        else
        {
            Audit("pin.failed",
                $"PIN salah ({failed}/{MaxPinAttempts}). Sisa percobaan {MaxPinAttempts - failed}.");
        }
        return false;
    }

    public string GenerateTotpSecret() => TotpService.GenerateSecret();

    public string BuildEnrollmentUri(string secret)
    {
        var account = _settings.StoreName;
        if (string.IsNullOrWhiteSpace(account)) account = "Pemilik Toko";
        return TotpService.BuildOtpUri("HeePOS", account, secret);
    }

    public bool ValidateEnrollmentCode(string secret, string code)
        => TotpService.Verify(secret, code, out _);

    public void SetTotpSecret(string secret)
    {
        var protectedValue = ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), null, DataProtectionScope.CurrentUser);
        _settings.SetMany([("totp.secret", Convert.ToBase64String(protectedValue)), ("totp.last_step", "")]);
    }

    public string? GetTotpSecret()
    {
        var stored = _settings.Get("totp.secret");
        if (string.IsNullOrWhiteSpace(stored)) return null;
        try
        {
            var bytes = ProtectedData.Unprotect(Convert.FromBase64String(stored), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            return null;
        }
    }

    public bool HasTotp => !string.IsNullOrWhiteSpace(GetTotpSecret());

    public bool VerifyTotp(string code, bool preventReuse = true)
    {
        var secret = GetTotpSecret();
        if (secret is null) return false;
        if (!TotpService.Verify(secret, code, out var step)) return false;

        var last = _settings.GetLong("totp.last_step", 0);
        if (preventReuse && step <= last) return false;

        _settings.Set("totp.last_step", step);
        return true;
    }

    public void EnablePin(string pin, string totpSecret, string confirmCode)
    {
        if (!ValidateEnrollmentCode(totpSecret, confirmCode))
            throw new InvalidOperationException("Kode authenticator tidak valid.");

        var protectedSecret = ProtectedData.Protect(Encoding.UTF8.GetBytes(totpSecret), null, DataProtectionScope.CurrentUser);
        _settings.SetMany([("pin.hash", BuildPinHash(pin)), ("pin.failed_count", 0), ("pin.locked_until", ""),
            ("totp.secret", Convert.ToBase64String(protectedSecret)), ("totp.last_step", ""), ("pin.enabled", true)],
            "PIN dan authenticator diaktifkan", "pin.enabled");
    }

    public void ResetPinWithTotp(string code, string newPin)
    {
        if (!VerifyTotp(code))
            throw new InvalidOperationException("Kode authenticator tidak valid atau sudah dipakai.");

        SetPin(newPin);
        _settings.PinEnabled = true;
        _settings.AddAudit("pin.reset.totp", "PIN direset menggunakan authenticator");
    }

    public void ChangeTotp(string newSecret, string confirmCode)
    {
        if (!ValidateEnrollmentCode(newSecret, confirmCode))
            throw new InvalidOperationException("Kode authenticator tidak valid.");

        SetTotpSecret(newSecret);
        _settings.AddAudit("totp.changed", "Authenticator diganti");
    }

    public void DisablePin()
    {
        _settings.SetMany([("pin.enabled", false), ("pin.hash", ""), ("totp.secret", ""),
            ("totp.last_step", ""), ("pin.failed_count", 0), ("pin.locked_until", "")],
            "PIN dinonaktifkan", "pin.disabled");
    }

    public string CreateSupportRequest()
    {
        if (!_supportTokens.IsConfigured)
            throw new InvalidOperationException("Kunci publik bantuan tidak tersedia di aplikasi ini.");

        var nonce = SupportTokenService.Base64UrlEncode(RandomNumberGenerator.GetBytes(18));
        _settings.SetMany([("support.nonce", nonce), ("support.nonce_at", Db.Iso(DateTime.Now))]);
        return SupportTokenService.CreateRequestCode(_settings.InstallId, nonce);
    }

    public string PendingSupportNonce => _settings.Get("support.nonce");

    public SupportTokenResult ApplySupportToken(string token)
    {
        var result = _supportTokens.Verify(token, _settings.InstallId, PendingSupportNonce);
        if (result.Success)
        {
            _settings.SetMany([("support.nonce", ""), ("support.nonce_at", "")],
                "Token bantuan reset PIN diverifikasi", "pin.reset.support");
        }
        return result;
    }

    private void Audit(string action, string detail)
    {
        try
        {
            _settings.AddAudit(action, detail);
        }
        catch
        {
            // Audit tidak boleh menggagalkan verifikasi keamanan.
        }
    }
}
