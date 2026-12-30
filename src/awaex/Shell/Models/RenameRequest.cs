namespace awaex.Shell.Models;
public sealed class RenameRequest
{
    public event Action? Changed;

    public event Action? CancelRequested;

    string _pendingId = string.Empty;
    bool _pendingIsSession;

    public bool Active { get; private set; }

    public void RequestSession(string? sessionId) => Enqueue(sessionId, session: true);

    public void RequestWindow(string? windowId) => Enqueue(windowId, session: false);

    public bool TryTake(bool session, out string id)
    {
        id = string.Empty;
        if (_pendingId.Length == 0 || _pendingIsSession != session) return false;
        id = _pendingId;
        _pendingId = string.Empty;
        return true;
    }

    public void SetActive(bool active) => Active = active;

    public void Cancel()
    {
        Active = false;
        CancelRequested?.Invoke();
    }

    void Enqueue(string? id, bool session)
    {
        if (string.IsNullOrEmpty(id)) return;
        _pendingId = id;
        _pendingIsSession = session;
        Changed?.Invoke();
    }
}
