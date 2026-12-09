namespace ZSets.Core.Topology;

/// <summary>Raised when a snapshot is inconsistent and cannot be turned into a <see cref="CpuTopology"/>.</summary>
public sealed class TopologyException : Exception
{
    /// <summary>Creates the exception.</summary>
    public TopologyException()
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    /// <param name="message">What is wrong with the snapshot.</param>
    public TopologyException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and an inner exception.</summary>
    /// <param name="message">What is wrong with the snapshot.</param>
    /// <param name="innerException">The cause.</param>
    public TopologyException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
