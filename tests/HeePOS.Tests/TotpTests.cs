using System.Text;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

public sealed class TotpTests
{
    [Fact]
    public void Base32_matches_rfc_6238_seed()
    {
        var secret = TotpService.Base32Encode(Encoding.ASCII.GetBytes("12345678901234567890"));
        Assert.Equal("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", secret);
    }

    [Fact]
    public void Computes_rfc_6238_step_one()
    {
        var code = TotpService.ComputeCode("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", 1);
        Assert.Equal("287082", code);
    }
}
