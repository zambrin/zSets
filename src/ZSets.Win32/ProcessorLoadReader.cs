using System.ComponentModel;
using Windows.Win32;
using Windows.Win32.System.Performance;

namespace ZSets.Win32;

/// <summary>
/// Reads <c>\Processor Information(*)\% Processor Time</c> through PDH, readable by a normal user (ui-design.md
/// "Update loop"). The first <see cref="Read"/> returns nothing: a rate counter needs two readings.
/// </summary>
public sealed unsafe class ProcessorLoadReader : IDisposable
{
    private const string Counter = @"\Processor Information(*)\% Processor Time";
    private readonly PDH_HQUERY _query;
    private readonly PDH_HCOUNTER _counter;
    private bool _primed;
    private bool _disposed;

    /// <summary>Opens the query.</summary>
    /// <exception cref="Win32Exception">PDH refused the query or the counter.</exception>
    public ProcessorLoadReader()
    {
        PDH_HQUERY query;
        Check(PInvoke.PdhOpenQuery(default, 0, &query));
        _query = query;
        PDH_HCOUNTER counter;
        uint status;
        fixed (char* path = Counter)
        {
            status = PInvoke.PdhAddEnglishCounter(_query, path, 0, &counter);
        }

        if (status != 0)
        {
            _ = PInvoke.PdhCloseQuery(_query);
            Check(status);
        }

        _counter = counter;
    }

    /// <summary>Collects a sample and returns the load of every instance by its PDH name (<c>group,number</c>).</summary>
    /// <returns>Instance name and percent; totals included, the caller skips them. Empty on the first call.</returns>
    public IReadOnlyList<KeyValuePair<string, double>> Read()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Check(PInvoke.PdhCollectQueryData(_query));
        if (!_primed)
        {
            _primed = true;
            return [];
        }

        uint size = 0;
        uint count = 0;
        var status = PInvoke.PdhGetFormattedCounterArray(_counter, PDH_FMT.PDH_FMT_DOUBLE, &size, &count, null);
        if (status != PInvoke.PDH_MORE_DATA)
        {
            Check(status);
            return [];
        }

        var buffer = new byte[size];
        fixed (byte* b = buffer)
        {
            var items = (PDH_FMT_COUNTERVALUE_ITEM_W*)b;
            Check(PInvoke.PdhGetFormattedCounterArray(_counter, PDH_FMT.PDH_FMT_DOUBLE, &size, &count, items));
            var result = new List<KeyValuePair<string, double>>((int)count);
            for (var i = 0; i < count; i++)
            {
                var item = items[i];
                if (item.FmtValue.CStatus is PInvoke.PDH_CSTATUS_VALID_DATA or PInvoke.PDH_CSTATUS_NEW_DATA)
                {
                    result.Add(new(item.szName.ToString(), Math.Clamp(item.FmtValue.doubleValue, 0, 100)));
                }
            }

            return result;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _ = PInvoke.PdhCloseQuery(_query);
        }
    }

    private static void Check(uint status)
    {
        if (status != 0)
        {
            throw new Win32Exception(unchecked((int)status), $"PDH error 0x{status:X8}");
        }
    }
}
