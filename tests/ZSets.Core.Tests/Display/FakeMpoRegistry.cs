using ZSets.Core.Applying;
using ZSets.Core.Display;

namespace ZSets.Core.Tests.Display;

internal sealed class FakeMpoRegistry : IMpoRegistry
{
    public Dictionary<MpoValue, uint> Values { get; } = [];

    public bool DenyWrites { get; set; }

    public List<string> Calls { get; } = [];

    public ControlResult<uint?> Read(MpoValue value) =>
        new(ControlStatus.Ok, Values.TryGetValue(value, out var v) ? v : null);

    public ControlResult Write(MpoValue value, uint data)
    {
        Calls.Add($"write {value} {data}");
        if (DenyWrites)
        {
            return new(ControlStatus.AccessDenied, 5);
        }

        Values[value] = data;
        return ControlResult.Ok;
    }

    public ControlResult Delete(MpoValue value)
    {
        Calls.Add($"delete {value}");
        if (DenyWrites)
        {
            return new(ControlStatus.AccessDenied, 5);
        }

        Values.Remove(value);
        return ControlResult.Ok;
    }
}
