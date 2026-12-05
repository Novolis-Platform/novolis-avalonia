namespace Novolis.Avalonia.Cad.Session;

internal sealed class CadSessionHttpSseRegistry
{
    private readonly object _gate = new();
    private readonly List<StreamWriter> _clients = [];

    internal void Add(StreamWriter writer)
    {
        lock (_gate)
            _clients.Add(writer);
    }

    internal void Remove(StreamWriter writer)
    {
        lock (_gate)
            _clients.Remove(writer);
    }

    internal List<StreamWriter> Snapshot()
    {
        lock (_gate)
            return _clients.ToList();
    }

    internal void DisposeAll()
    {
        lock (_gate)
        {
            foreach (var client in _clients)
            {
                try { client.Dispose(); } catch { /* ignore */ }
            }

            _clients.Clear();
        }
    }
}