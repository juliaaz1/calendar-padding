namespace CalendarPadding.Running;

// A request to run the next check at once. A request made while a check runs is ignored.
public sealed class CheckNow
{
    private readonly object _gate = new();
    private TaskCompletionSource _requested = NewRequest();
    private bool _checking;

    public event Action? CheckEnded;

    public bool IsChecking
    {
        get
        {
            lock (_gate)
            {
                return _checking;
            }
        }
    }

    public Task Requested
    {
        get
        {
            lock (_gate)
            {
                return _requested.Task;
            }
        }
    }

    public bool Request()
    {
        lock (_gate)
        {
            if (_checking)
            {
                return false;
            }
            _requested.TrySetResult();
            return true;
        }
    }

    public void BeginCheck()
    {
        lock (_gate)
        {
            _checking = true;
            if (_requested.Task.IsCompleted)
            {
                _requested = NewRequest();
            }
        }
    }

    public void EndCheck()
    {
        lock (_gate)
        {
            _checking = false;
        }
        CheckEnded?.Invoke();
    }

    private static TaskCompletionSource NewRequest() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
