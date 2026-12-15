using ZSets.Core.SystemChecks;

namespace ZSets.Core.Tests.SystemChecks;

public sealed class SmbiosMemoryTests
{
    [Fact]
    public void Reads_installed_modules_and_skips_empty_slots_and_other_structures()
    {
        var table = Smbios.Table(
            Smbios.Other(4),
            Smbios.MemoryDevice(16384, 5600, 4800, "DIMM_A1"),
            Smbios.MemoryDevice(0, 0, 0, "DIMM_A2"),
            Smbios.MemoryDevice(16384, 5600, 5600, "DIMM_B1"));

        var modules = SmbiosMemory.Parse(table);

        Assert.Equal(
            [new MemoryModule("DIMM_A1", 5600, 4800), new MemoryModule("DIMM_B1", 5600, 5600)],
            modules);
    }

    [Fact]
    public void Uses_the_extended_speed_fields_when_the_word_is_ffff()
    {
        var table = Smbios.Table(Smbios.MemoryDevice(16384, 0xFFFF, 0xFFFF, "DIMM_A1", extendedSpeed: 70000, extendedConfigured: 68000));

        Assert.Equal(new MemoryModule("DIMM_A1", 70000, 68000), Assert.Single(SmbiosMemory.Parse(table)));
    }

    [Fact]
    public void Older_short_structures_without_configured_speed_report_zero()
    {
        byte[] device = [17, 0x15, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x00, 0x40, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        var table = Smbios.Table(device);

        var module = Assert.Single(SmbiosMemory.Parse(table));
        Assert.Equal(0, module.RatedMts);
        Assert.Equal(0, module.ConfiguredMts);
    }

    [Fact]
    public void Old_tables_with_configured_clock_in_megahertz_are_read_as_transfers()
    {
        // Before SMBIOS 3.1.1 offset 0x20 was the clock in MHz: DDR4-3200 running at 3200 MT/s says 1600.
        var table = Smbios.Table(3, 0, Smbios.MemoryDevice(16384, 3200, 1600, "DIMM_A1"));

        Assert.Equal(new MemoryModule("DIMM_A1", 3200, 3200), Assert.Single(SmbiosMemory.Parse(table)));
    }

    [Fact]
    public void Old_tables_with_a_real_lower_speed_stay_as_they_are()
    {
        var table = Smbios.Table(3, 0, Smbios.MemoryDevice(16384, 3200, 2133, "DIMM_A1"));

        Assert.Equal(new MemoryModule("DIMM_A1", 3200, 2133), Assert.Single(SmbiosMemory.Parse(table)));
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0, 3, 4, 0, 255, 0, 0, 0, 17 })]
    [InlineData(new byte[] { 0, 3, 4, 0, 6, 0, 0, 0, 17, 200, 0, 0, 0, 0 })]
    public void Broken_tables_give_what_was_read_without_throwing(byte[] data)
    {
        Assert.Empty(SmbiosMemory.Parse(data));
    }
}
