using ZSets.App.ViewModels;
using ZSets.Win32;

namespace ZSets.App;

/// <summary>Per-processor load from PDH, mapped from instance names to processors.</summary>
internal sealed class PdhLoadSampler : ILoadSampler
{
    private readonly ProcessorLoadReader _reader = new();

    public IReadOnlyList<ProcessorLoad> Sample() =>
        [
            .. _reader.Read()
                .Select(kv => ProcessorLoad.TryParseInstance(kv.Key, out var p) ? new ProcessorLoad(p.Group, p.Index, kv.Value) : null)
                .OfType<ProcessorLoad>(),
        ];

    public void Dispose() => _reader.Dispose();
}
