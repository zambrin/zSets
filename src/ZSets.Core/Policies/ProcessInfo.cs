namespace ZSets.Core.Policies;

/// <summary>A running process as the policy engine sees it: no handle, only what a process list shows.</summary>
/// <param name="Id">Process ID.</param>
/// <param name="Name">Image name, with or without <c>.exe</c>.</param>
/// <param name="SessionId">Windows session (0 for services).</param>
/// <param name="ParentId">
/// ID of the process that created it, 0 when unknown. Windows never updates it, so the parent may have exited and its
/// ID may now belong to another process: compare <see cref="CreationTime"/> before trusting it.
/// </param>
/// <param name="CreationTime">Creation time as a FILETIME (100 ns ticks since 1601, UTC); 0 when unknown.</param>
public sealed record ProcessInfo(int Id, string Name, int SessionId, int ParentId = 0, long CreationTime = 0);
