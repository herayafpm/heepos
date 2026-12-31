using FsCheck;
using FsCheck.Xunit;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

/// <summary>
/// Property-based/fuzz tests for attacker-controlled text and binary parsers.
/// These tests assert total functions: malformed input must be rejected or return
/// a failure result without leaking unexpected exceptions.
/// </summary>
public sealed class FuzzingTests
{
    [Fact]
    public void Qris_rejects_negative_tlv_length_without_throwing()
    {
        var result = QrisService.Validate("aa-1aaaaaaaa");
        Assert.False(result.IsValid);
        Assert.Contains("Panjang", result.Message);
    }

    [Property(MaxTest = 300)]
    public bool Qris_validator_handles_arbitrary_text_without_crashing(string? payload)
    {
        try
        {
            var result = QrisService.Validate(payload);
            return result is not null && (!result.IsValid || result.Message.Length > 0);
        }
        catch (Exception)
        {
            return false;
        }
    }

    [Property(MaxTest = 300)]
    public bool Qris_crc16_is_always_four_hex_characters(string? payload)
    {
        var crc = QrisService.ComputeCrc16(payload ?? "");
        return crc.Length == 4 && crc.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');
    }

    [Property(MaxTest = 300)]
    public bool Money_parser_rejects_or_returns_nonnegative_value_without_crashing(string? text)
    {
        try
        {
            var ok = Money.TryParse(text, out var value);
            return !ok || value >= 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    [Property(MaxTest = 300)]
    public bool Support_token_verifier_rejects_arbitrary_text_without_crashing(string? token)
    {
        try
        {
            var service = new SupportTokenService("not-a-valid-pem");
            var result = service.Verify(token ?? "", "install-qa", "nonce-qa");
            return result is not null;
        }
        catch (Exception)
        {
            return false;
        }
    }

    [Property(MaxTest = 300)]
    public bool Backup_key_decryptor_rejects_arbitrary_bytes_as_format_error(byte[]? bytes)
    {
        try
        {
            _ = BackupKeyEncryption.DecryptKeyBytes(bytes ?? [], "sandi-uji-123");
            return false;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
