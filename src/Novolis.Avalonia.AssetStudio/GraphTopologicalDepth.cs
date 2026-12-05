using Novolis.Visual.Definitions;

namespace Novolis.Avalonia.AssetStudio;

internal static class GraphTopologicalDepth
{
    internal static Dictionary<NodeId, int> Assign(
        IReadOnlyList<VisualNode> nodes,
        Dictionary<NodeId, int> incoming,
        Dictionary<NodeId, List<NodeId>> outgoing)
    {
        var depth = nodes.ToDictionary(node => node.Id, _ => 0);
        var ready = incoming.Where(pair => pair.Value == 0).Select(pair => pair.Key).OrderBy(id => id).ToList();
        var processed = new HashSet<NodeId>();
        var sort = new TopologicalSortState(incoming, outgoing, depth, ready, processed);
        sort.DrainReadyQueue();
        ResetUnreachableDepth(nodes, processed, depth);
        return depth;
    }

    static void ResetUnreachableDepth(
        IReadOnlyList<VisualNode> nodes,
        HashSet<NodeId> processed,
        Dictionary<NodeId, int> depth)
    {
        foreach (var node in nodes)
        {
            if (!processed.Contains(node.Id))
                depth[node.Id] = 0;
        }
    }

    sealed class TopologicalSortState
    {
        readonly Dictionary<NodeId, int> _incoming;
        readonly Dictionary<NodeId, List<NodeId>> _outgoing;
        readonly Dictionary<NodeId, int> _depth;
        readonly List<NodeId> _ready;
        readonly HashSet<NodeId> _processed;

        internal TopologicalSortState(
            Dictionary<NodeId, int> incoming,
            Dictionary<NodeId, List<NodeId>> outgoing,
            Dictionary<NodeId, int> depth,
            List<NodeId> ready,
            HashSet<NodeId> processed)
        {
            _incoming = incoming;
            _outgoing = outgoing;
            _depth = depth;
            _ready = ready;
            _processed = processed;
        }

        internal void DrainReadyQueue()
        {
            while (_ready.Count > 0)
            {
                var current = _ready[0];
                _ready.RemoveAt(0);
                if (!_processed.Add(current))
                    continue;
                foreach (var target in _outgoing[current].OrderBy(id => id))
                    RelaxEdge(current, target);
            }
        }

        void RelaxEdge(NodeId current, NodeId target)
        {
            _depth[target] = global::System.Math.Max(_depth[target], _depth[current] + 1);
            _incoming[target]--;
            if (_incoming[target] != 0 || _processed.Contains(target))
                return;
            _ready.Add(target);
            _ready.Sort();
        }
    }
}