namespace ZSets.Core.Policies;

/// <summary>A running process as the policy engine sees it: no handle, only what a process list shows.</summary>
/// <param name="Id">Process ID.</param>
/// <param name="Name">Image name, with or without <c>.exe</c>.</param>
/// <param name="SessionId">Windows session (0 for services).</param>
public sealed record ProcessInfo(int Id, string Name, int SessionId);
