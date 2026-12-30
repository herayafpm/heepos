using System.Security.Cryptography;
using System.Text;
using HeePOS.Data;
using HeePOS.Infrastructure;

namespace HeePOS.Services;

public sealed class AuthService
{
    private const int Pbkdf2Iterations = 210_000;
    private const int MaxPinAttempts = 5;
    private const int MaxTotpAttempts = 5;
    private static readonly TimeSpan TotpLockDuration = TimeSpan.FromMinutes(2);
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

    public int TotpLockRemainingSeconds()
    {
        var text = _settings.Get("totp.locked_until");
        return DateTime.TryParse(text, out var until)
            ? (int)Math.Clamp(Math.Ceiling((until - DateTime.Now).TotalSeconds), 0, int.MaxValue) : 0;
    }

    public string TotpErrorMessage => TotpLockRemainingSeconds() > 0
        ? $"Authenticator dikunci sementara. Coba lagi dalam {TotpLockRemainingSeconds()} detik."
        : "Kode authenticator tidak valid atau sudah dipakai. Periksa jam ponsel dan coba lagi.";

    public bool ValidateEnrollmentCode(string secret, string code)
        => ValidateTotpAttempt(code, secret);

    public void SetTotpSecret(string secret)
    {
        var protectedValue = ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), null, DataProtectionScope.CurrentUser);
        _settings.SetMany([("totp.secret", Convert.ToBase64String(protectedValue)), ("totp.last_step", ""),
            ("support.recovery_token", ""), ("support.recovery_nonce", "")]);
    }

    public string? GetTotpSecret()
    {
        return UnprotectSecret(_settings.Get("totp.secret"));
    }

    private static string? UnprotectSecret(string stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return null;
        try
        {
            var bytes = ProtectedData.Unprotect(Convert.FromBase64String(stored), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch { return null; }
    }

    public bool HasTotp => !string.IsNullOrWhiteSpace(GetTotpSecret());

    public bool VerifyTotp(string code, bool preventReuse = true)
        => ValidateTotpAttempt(code, preventReuse: preventReuse);

    private bool ValidateTotpAttempt(string code, string? enrollmentSecret = null, bool preventReuse = true,
        (string Key, object Value)[]? onSuccess = null, string? auditDetail = null)
    {
        var accepted = false;
        _settings.UpdateMany(state =>
        {
            string Read(string key) => state.TryGetValue(key, out var value) ? value : "";
            if (DateTime.TryParse(Read("totp.locked_until"), out var until) && until > DateTime.Now)
                return [];
            var secret = enrollmentSecret ?? UnprotectSecret(Read("totp.secret"));
            var last = long.TryParse(Read("totp.last_step"), out var previous) ? previous : 0;
            if (secret is not null && TotpService.Verify(secret, code, out var step) &&
                (enrollmentSecret is not null || !preventReuse || step > last))
            {
                accepted = true;
                var changes = new List<(string Key, object Value)>
                    { ("totp.failed_count", 0), ("totp.locked_until", "") };
                if (enrollmentSecret is null) changes.Add(("totp.last_step", Math.Max(step, last)));
                if (onSuccess is not null) changes.AddRange(onSuccess);
                return changes.ToArray();
            }
            var failed = long.TryParse(Read("totp.failed_count"), out var count)
                ? Math.Clamp(count, 0, MaxTotpAttempts) : 0;
            // A completed lock period starts a new attempt window.
            if (!string.IsNullOrEmpty(Read("totp.locked_until"))) failed = 0;
            failed++;
            return [("totp.failed_count", failed), ("totp.locked_until", failed >= MaxTotpAttempts
                ? Db.Iso(DateTime.Now.Add(TotpLockDuration)) : "")];
        });
        if (accepted && auditDetail is not null) Audit("pin.reset.totp", auditDetail);
        if (!accepted) Audit("pin.totp_failed", "Kode authenticator gagal atau sudah dipakai");
        return accepted;
    }

    public void EnablePin(string pin, string totpSecret, string confirmCode)
    {
        if (!ValidateEnrollmentCode(totpSecret, confirmCode))
            throw new InvalidOperationException(TotpErrorMessage);

        var protectedSecret = ProtectedData.Protect(Encoding.UTF8.GetBytes(totpSecret), null, DataProtectionScope.CurrentUser);
        _settings.SetMany([("pin.hash", BuildPinHash(pin)), ("pin.failed_count", 0), ("pin.locked_until", ""),
            ("totp.secret", Convert.ToBase64String(protectedSecret)), ("totp.last_step", ""), ("pin.enabled", true), ("support.recovery_token", ""), ("support.recovery_nonce", "")],
            "PIN dan authenticator diaktifkan", "pin.enabled");
    }

    public void ResetPinWithTotp(string code, string newPin)
    {
        // Validate the new PIN first; persist its hash and consume the code in one transaction.
        var hash = BuildPinHash(newPin);
        if (!ValidateTotpAttempt(code, onSuccess: [("pin.hash", hash), ("pin.enabled", true),
                ("pin.failed_count", 0), ("pin.locked_until", ""), ("support.recovery_token", ""), ("support.recovery_nonce", "")],
                auditDetail: "PIN direset menggunakan authenticator"))
            throw new InvalidOperationException(TotpErrorMessage);
    }

    public void ChangeTotp(string newSecret, string confirmCode)
    {
        if (!ValidateEnrollmentCode(newSecret, confirmCode))
            throw new InvalidOperationException(TotpErrorMessage);

        SetTotpSecret(newSecret);
        _settings.AddAudit("totp.changed", "Authenticator diganti");
    }

    public void DisablePin()
    {
        _settings.SetMany([("pin.enabled", false), ("pin.hash", ""), ("totp.secret", ""),
            ("totp.last_step", ""), ("pin.failed_count", 0), ("pin.locked_until", ""), ("support.recovery_token", ""), ("support.recovery_nonce", "")],
            "PIN dinonaktifkan", "pin.disabled");
    }

    public bool HasPendingSupportRecovery => RecoveryIsValid(key => _settings.Get(key));

    private bool RecoveryIsValid(Func<string, string> read)
    {
        var token = UnprotectSecret(read("support.recovery_token"));
        return token is not null && _supportTokens.Verify(token, read("install.id"), read("support.recovery_nonce")).Success;
    }

    public string CreateSupportRequest()
    {
        if (!_supportTokens.IsConfigured)
            throw new InvalidOperationException("Kunci publik bantuan tidak tersedia di aplikasi ini.");
        string request = "";
        _settings.UpdateMany(state =>
        {
            string Read(string key) => state.TryGetValue(key, out var value) ? value : "";
            var nonce = Read("support.nonce");
            if (!string.IsNullOrEmpty(nonce) && DateTime.TryParse(Read("support.nonce_at"), out var created) &&
                created <= DateTime.Now && created > DateTime.Now.AddDays(-1))
            {
                request = SupportTokenService.CreateRequestCode(Read("install.id"), nonce);
                return [];
            }
            nonce = SupportTokenService.Base64UrlEncode(RandomNumberGenerator.GetBytes(18));
            request = SupportTokenService.CreateRequestCode(Read("install.id"), nonce);
            return [("support.nonce", nonce), ("support.nonce_at", Db.Iso(DateTime.Now)),
                ("support.recovery_token", ""), ("support.recovery_nonce", "")];
        });
        return request;
    }

    public string PendingSupportNonce => _settings.Get("support.nonce");

    public SupportTokenResult ApplySupportToken(string token)
    {
        var result = SupportTokenResult.Fail("Token bantuan tidak dapat digunakan.");
        _settings.UpdateMany(state =>
        {
            string Read(string key) => state.TryGetValue(key, out var value) ? value : "";
            var nonce = Read("support.nonce");
            var nonceAt = Read("support.nonce_at");
            if (!DateTime.TryParse(nonceAt, out var created) || created > DateTime.Now || created <= DateTime.Now.AddDays(-1))
            {
                result = SupportTokenResult.Fail("Permintaan reset sudah kedaluwarsa. Buat permintaan baru.");
                return [];
            }
            result = _supportTokens.Verify(token, Read("install.id"), nonce);
            if (!result.Success) return [];
            var protectedToken = ProtectedData.Protect(Encoding.UTF8.GetBytes(token), null, DataProtectionScope.CurrentUser);
            return [("support.nonce", ""), ("support.nonce_at", ""),
                ("support.recovery_token", Convert.ToBase64String(protectedToken)), ("support.recovery_nonce", nonce)];
        });
        if (result.Success) Audit("pin.reset.support", "Token diverifikasi; setup PIN baru dapat dilanjutkan sampai token kedaluwarsa");
        else Audit("pin.reset.support_failed", "Token bantuan ditolak");
        return result;
    }

    public void CompleteSupportRecovery(string pin, string secret, string confirmCode)
    {
        var hash = BuildPinHash(pin);
        if (!ValidateEnrollmentCode(secret, confirmCode))
            throw new InvalidOperationException(TotpErrorMessage);
        var protectedSecret = ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), null, DataProtectionScope.CurrentUser);
        _settings.UpdateMany(state =>
        {
            string Read(string key) => state.TryGetValue(key, out var value) ? value : "";
            if (!RecoveryIsValid(Read))
                throw new InvalidOperationException("Izin pemulihan tidak tersedia atau kedaluwarsa. Minta token bantuan baru.");
            return [("pin.hash", hash), ("pin.enabled", true), ("pin.failed_count", 0), ("pin.locked_until", ""),
                ("totp.secret", Convert.ToBase64String(protectedSecret)), ("totp.last_step", ""),
                ("support.recovery_token", ""), ("support.recovery_nonce", "")];
        }, "PIN dan authenticator baru disimpan; izin pemulihan selesai", "pin.reset.support.completed");
    }

    private void Audit(string action, string detail)
    {
        try
        {
            _settings.AddAudit(action, detail);
        }
        catch (Exception ex)
        {
            AppLog.Error("audit", $"Gagal menulis audit keamanan: {action}", ex);
        }
    }
}
