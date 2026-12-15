namespace ZSets.App.ViewModels;

/// <summary>Runs work on the UI thread. The app wraps its <c>DispatcherQueue</c>; tests run work inline.</summary>
public interface IUiDispatcher
{
    /// <summary>Queues <paramref name="action"/> to run on the UI thread.</summary>
    /// <param name="action">The work.</param>
    void Post(Action action);
}
