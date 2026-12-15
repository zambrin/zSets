using System.Globalization;
using ZSets.Core.Topology;

namespace ZSets.App.ViewModels;

/// <summary>How busy one logical processor was in the last sample, in percent.</summary>
/// <param name="Group">Processor group.</param>
/// <param name="Number">Number in the group.</param>
/// <param name="Percent">Load, 0 to 100.</param>
public sealed record ProcessorLoad(ushort Group, byte Number, double Percent)
{
    /// <summary>The processor this sample is for.</summary>
    public LogicalProcessorRef Processor => new(Group, Number);

    /// <summary>
    /// Reads a PDH <c>Processor Information</c> instance name, <c>group,number</c> (such as <c>0,12</c>). Totals
    /// (<c>_Total</c>, <c>0,_Total</c>) and anything else are skipped.
    /// </summary>
    /// <param name="instance">The instance name.</param>
    /// <param name="processor">The processor.</param>
    /// <returns>Whether it names one logical processor.</returns>
    public static bool TryParseInstance(string instance, out LogicalProcessorRef processor)
    {
        processor = default;
        var comma = instance.IndexOf(',', StringComparison.Ordinal);
        if (comma <= 0
            || !ushort.TryParse(instance.AsSpan(0, comma), NumberStyles.None, CultureInfo.InvariantCulture, out var group)
            || !byte.TryParse(instance.AsSpan(comma + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            return false;
        }

        processor = new LogicalProcessorRef(group, number);
        return true;
    }
}

/// <summary>Reads the load of every logical processor; the app's PDH sampler implements it.</summary>
public interface ILoadSampler : IDisposable
{
    /// <summary>Takes a sample. The first call may return nothing (PDH needs two readings).</summary>
    /// <returns>Load per logical processor.</returns>
    IReadOnlyList<ProcessorLoad> Sample();
}
