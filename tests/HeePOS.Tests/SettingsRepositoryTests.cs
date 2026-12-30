using System;
using System.Collections.Generic;
using System.IO;
using HeePOS.Data;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class SettingsRepositoryTests
{
    private readonly SettingsRepository _settings = new();
    private readonly string _key = "test.setting." + Guid.NewGuid().ToString("N")[..8];

    [Fact]
    public void Typed_values_round_trip_with_invariant_culture_and_fall_back_when_missing_or_malformed()
    {
        _settings.Set(_key + ".flag", true);
        _settings.Set(_key + ".num", 1_234L);
        _settings.Set(_key + ".dec", 11.5m);
        _settings.Set(_key + ".text", "halo");

        Assert.True(_settings.GetBool(_key + ".flag"));
        Assert.Equal(1_234, _settings.GetLong(_key + ".num"));
        Assert.Equal(11.5m, _settings.GetDecimal(_key + ".dec"));
        Assert.Equal("halo", _settings.Get(_key + ".text"));
        Assert.Equal("true", _settings.Get(_key + ".flag"));
        Assert.Equal("11.5", _settings.Get(_key + ".dec"));

        Assert.Equal("cadangan", _settings.Get(_key + ".none", "cadangan"));
        Assert.True(_settings.GetBool(_key + ".none", true));
        Assert.Equal(7, _settings.GetLong(_key + ".text", 7));
        Assert.Equal(3.5m, _settings.GetDecimal(_key + ".text", 3.5m));
    }

    [Fact]
    public void Values_persist_to_the_database_and_a_second_instance_can_refresh_them()
    {
        var other = new SettingsRepository();
        _settings.Set(_key, "disimpan");

        Assert.Equal("", other.Get(_key));                       // cache of the other instance is stale
        Assert.Equal("disimpan", other.GetSnapshot(refresh: true)[_key]);
        Assert.Equal("disimpan", other.Get(_key));
        Assert.Equal("disimpan", _settings.GetSnapshot()[_key.ToUpperInvariant()]); // keys are case-insensitive
        Assert.Equal("disimpan", new SettingsRepository().Get(_key)); // a fresh instance loads from the database
    }

    [Fact]
    public void SetMany_is_all_or_nothing_for_unsupported_values()
    {
        _settings.Set(_key + ".keep", "lama");
        Assert.Throws<ArgumentException>(() => _settings.SetMany([(_key + ".keep", "baru"), (_key + ".bad", new object())]));
        Assert.Equal("lama", _settings.Get(_key + ".keep"));
        Assert.Equal("lama", _settings.GetSnapshot(refresh: true)[_key + ".keep"]);
    }

    [Fact]
    public void UpdateMany_sees_the_current_snapshot_and_can_write_derived_values()
    {
        _settings.Set(_key + ".n", 5L);
        _settings.UpdateMany(snapshot => [(_key + ".n", long.Parse(snapshot[_key + ".n"]) + 1)]);
        Assert.Equal(6, _settings.GetLong(_key + ".n"));
    }

    [Fact]
    public void Backup_interval_is_validated_before_saving()
    {
        var before = _settings.Get("backup.interval_minutes");
        Assert.ThrowsAny<Exception>(() => _settings.Set("backup.interval_minutes", "bukan angka"));
        Assert.Equal(before, _settings.Get("backup.interval_minutes"));
    }

    [Fact]
    public void Idle_lock_minutes_are_validated_before_saving()
    {
        var before = _settings.Get(IdleLockPolicy.SettingKey);
        try
        {
            Assert.ThrowsAny<Exception>(() => _settings.Set(IdleLockPolicy.SettingKey, "9999"));
            Assert.ThrowsAny<Exception>(() => _settings.Set(IdleLockPolicy.SettingKey, "abc"));
            _settings.Set(IdleLockPolicy.SettingKey, 15L);
            Assert.Equal(TimeSpan.FromMinutes(15), IdleLockPolicy.Timeout(_settings));
        }
        finally
        {
            _settings.Set(IdleLockPolicy.SettingKey, before.Length == 0 ? "0" : before);
        }
    }

    [Fact]
    public void Settings_audit_records_sanitized_old_and_new_values()
    {
        var oldIdle = _settings.Get(IdleLockPolicy.SettingKey);
        var oldCode = _settings.SyncPairCode;
        try
        {
            _settings.Set(IdleLockPolicy.SettingKey, 0L);
            _settings.Set(IdleLockPolicy.SettingKey, 15L);
            var entry = _settings.GetAuditLogs(50).First(e => e.Action == "settings.saved" &&
                e.Detail.Contains(IdleLockPolicy.SettingKey) && e.Detail.Contains("15"));
            Assert.Contains("0", entry.Detail);
            Assert.Contains("->", entry.Detail);

            _settings.Set("sync.pair_code", "RAHASIA-PAIR-123");
            var secretEntry = _settings.GetAuditLogs(50).First(e => e.Action == "settings.saved" &&
                e.Detail.Contains("sync.pair_code") && e.Detail.Contains("(disembunyikan)"));
            Assert.DoesNotContain("RAHASIA-PAIR-123", secretEntry.Detail);
        }
        finally
        {
            _settings.Set(IdleLockPolicy.SettingKey, oldIdle.Length == 0 ? "0" : oldIdle);
            _settings.Set("sync.pair_code", oldCode);
        }
    }

    [Fact]
    public void Changing_the_backup_folder_resets_the_schedule_markers()
    {
        var original = _settings.Get("backup.folder");
        try
        {
            _settings.SetMany([("backup.last_date", "2026-01-01"), ("backup.last_snapshot_utc", "x"), ("backup.last_folder", "lama")]);
            _settings.Set("backup.folder", "/tmp/folder-baru-" + _key);

            Assert.Equal("", _settings.Get("backup.last_date"));
            Assert.Equal("", _settings.Get("backup.last_snapshot_utc"));
            Assert.Equal("", _settings.Get("backup.last_folder"));
        }
        finally
        {
            if (original.Length > 0) _settings.Set("backup.folder", original);
        }
    }
}
