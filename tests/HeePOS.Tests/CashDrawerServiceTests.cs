using System;
using HeePOS.Data;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class CashDrawerServiceTests
{
    [Fact]
    public void Drawer_pulse_uses_escpos_pin_commands()
    {
        Assert.Equal(new byte[] { 0x1B, 0x70, 0, 60, 120 }, EscPos.DrawerPulse(0));
        Assert.Equal(new byte[] { 0x1B, 0x70, 1, 60, 120 }, EscPos.DrawerPulse(1));
    }

    [Fact]
    public void Service_sends_only_when_enabled_and_falls_back_to_receipt_printer()
    {
        var settings = new SettingsRepository();
        string? sentTo = null; byte[]? sent = null;
        var service = new CashDrawerService(settings, (printer, data) => { sentTo = printer; sent = data; });
        try
        {
            settings.SetMany([("drawer.enabled", false), ("drawer.printer", ""), ("drawer.pin", "1"),
                ("receipt.printer", "POS-58")]);
            Assert.Null(service.TryOpen());
            Assert.Null(sentTo);

            settings.Set("drawer.enabled", true);
            Assert.Null(service.TryOpen());
            Assert.Equal("POS-58", sentTo);
            Assert.Equal(EscPos.DrawerPulse(1), sent);

            settings.Set("drawer.printer", "Drawer-Printer");
            service.TryOpen();
            Assert.Equal("Drawer-Printer", sentTo);

            var failing = new CashDrawerService(settings, (_, _) => throw new InvalidOperationException("offline"));
            Assert.Contains("offline", failing.TryOpen());

            settings.SetMany([("drawer.printer", ""), ("receipt.printer", "")]);
            Assert.Contains("belum dipilih", service.TryOpen());
        }
        finally
        {
            settings.SetMany([("drawer.enabled", false), ("drawer.printer", ""), ("drawer.pin", "0")]);
        }
    }
}
