using System.Buffers.Binary;
using System.Text;

namespace ZSets.Core.SystemChecks;

/// <summary>An installed memory module from SMBIOS type 17.</summary>
/// <param name="Locator">Slot name, such as <c>DIMM_A1</c>.</param>
/// <param name="RatedMts">The module's speed (MT/s), 0 when unknown.</param>
/// <param name="ConfiguredMts">The speed it runs at (MT/s), 0 when unknown.</param>
public sealed record MemoryModule(string Locator, int RatedMts, int ConfiguredMts);

/// <summary>
/// Reads memory modules from the raw SMBIOS table (DMTF DSP0134 type 17, the source of <c>Win32_PhysicalMemory</c>):
/// size at 0x0C, device locator at 0x10, speed at 0x15, configured speed at 0x20, extended speeds at 0x54 and 0x58.
/// </summary>
public static class SmbiosMemory
{
    private const int HeaderSize = 8;

    /// <summary>Parses a table; a broken table gives what was read before the break.</summary>
    /// <param name="raw">RawSMBIOSData: 8-byte header, then the structures.</param>
    /// <returns>Installed modules in table order.</returns>
    public static IReadOnlyList<MemoryModule> Parse(byte[] raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        var modules = new List<MemoryModule>();
        if (raw.Length < HeaderSize)
        {
            return modules;
        }

        // 3.1 tables may be 3.1.0 (clock in MHz) or 3.1.1 (MT/s); the header has no third number, so 3.1 counts as old.
        var oldClock = raw[1] < 3 || (raw[1] == 3 && raw[2] <= 1);
        var length = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(4)), (uint)(raw.Length - HeaderSize));
        var table = raw.AsSpan(HeaderSize, length);
        var at = 0;
        while (at + 4 <= table.Length)
        {
            var type = table[at];
            var size = table[at + 1];
            if (size < 4 || at + size > table.Length)
            {
                break;
            }

            var formatted = table.Slice(at, size);
            var strings = StringSet(table, at + size, out var next);
            if (strings is null)
            {
                break;
            }

            if (type == 127)
            {
                break;
            }

            if (type == 17 && Module(formatted, strings, oldClock) is { } module)
            {
                modules.Add(module);
            }

            at = next;
        }

        return modules;
    }

    private static MemoryModule? Module(ReadOnlySpan<byte> s, List<string> strings, bool oldClock)
    {
        var sizeWord = Word(s, 0x0C);
        if (sizeWord == 0)
        {
            return null; // empty slot
        }

        var locatorIndex = s.Length > 0x10 ? s[0x10] : 0;
        var locator = locatorIndex > 0 && locatorIndex <= strings.Count ? strings[locatorIndex - 1] : "";
        var speed = Word(s, 0x15);
        var configured = Word(s, 0x20);
        var rated = speed == 0xFFFF ? (int)DWord(s, 0x54) : speed;
        var running = configured == 0xFFFF ? (int)DWord(s, 0x58) : configured;
        if (oldClock && running > 0 && Math.Abs((running * 2) - rated) <= rated / 50)
        {
            // Before SMBIOS 3.1.1 0x20 was the memory clock in MHz, half the transfer rate the speed field gives.
            running *= 2;
        }

        return new MemoryModule(locator, rated, running);
    }

    private static int Word(ReadOnlySpan<byte> s, int offset) =>
        s.Length >= offset + 2 ? BinaryPrimitives.ReadUInt16LittleEndian(s[offset..]) : 0;

    private static uint DWord(ReadOnlySpan<byte> s, int offset) =>
        s.Length >= offset + 4 ? BinaryPrimitives.ReadUInt32LittleEndian(s[offset..]) : 0;

    /// <summary>Reads the strings after a structure; null when the double NUL is missing.</summary>
    private static List<string>? StringSet(ReadOnlySpan<byte> table, int start, out int next)
    {
        var strings = new List<string>();
        var at = start;
        next = start;
        while (true)
        {
            var end = table[at..].IndexOf((byte)0);
            if (end < 0)
            {
                return null;
            }

            if (end == 0)
            {
                // An empty set is two NULs; after the last string one more NUL ends the set.
                next = at + (strings.Count == 0 ? 2 : 1);
                return next <= table.Length ? strings : null;
            }

            strings.Add(Encoding.ASCII.GetString(table.Slice(at, end)).Trim());
            at += end + 1;
            if (at >= table.Length)
            {
                return null;
            }
        }
    }
}
