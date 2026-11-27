namespace ByteOracle.Graph;

/// <summary>
/// Force-directed layout (repulsion between all nodes, springs along edges, weak gravity to the
/// origin) with simulated-annealing style cooling. <see cref="Alpha"/> drops each step; the host
/// stops ticking once it falls below <see cref="RestAlpha"/>, so a settled graph costs no CPU.
/// Positions persist across data changes so expanding a neighbourhood does not reshuffle the view.
/// </summary>
public sealed class ForceLayout
{
    public const double RestAlpha = 0.004;

    private const double Repulsion = 9000;
    private const double SpringLength = 150;
    private const double SpringStrength = 0.06;
    private const double Gravity = 0.012;
    private const double Damping = 0.6;
    private const double MaxStep = 40;

    private readonly Dictionary<Guid, Body> _bodies = [];
    private (int A, int B)[] _springs = [];
    private Guid[] _order = [];
    private readonly Random _random = new(7);

    public double Alpha { get; private set; }

    public bool IsSettled => Alpha < RestAlpha;

    public IReadOnlyDictionary<Guid, Body> Bodies => _bodies;

    /// <summary>Replaces the graph, keeping positions of nodes that stay. New nodes start next to a placed neighbour.</summary>
    public void SetGraph(IReadOnlyList<Guid> nodes, IReadOnlyList<(Guid Source, Guid Target)> edges)
    {
        var keep = nodes.ToHashSet();
        foreach (var gone in _bodies.Keys.Where(k => !keep.Contains(k)).ToList())
        {
            _bodies.Remove(gone);
        }

        var neighbours = new Dictionary<Guid, List<Guid>>();
        foreach (var (s, t) in edges)
        {
            (neighbours.TryGetValue(s, out var a) ? a : neighbours[s] = []).Add(t);
            (neighbours.TryGetValue(t, out var b) ? b : neighbours[t] = []).Add(s);
        }

        var added = 0;
        foreach (var id in nodes.Where(n => !_bodies.ContainsKey(n)))
        {
            var anchor = neighbours.GetValueOrDefault(id, []).Select(n => _bodies.GetValueOrDefault(n)).FirstOrDefault(b => b is not null);
            var angle = _random.NextDouble() * Math.PI * 2;
            var radius = anchor is null ? 60 + 25 * Math.Sqrt(_bodies.Count + added) : 50 + _random.NextDouble() * 40;
            var x = (anchor?.X ?? 0) + Math.Cos(angle) * radius;
            var y = (anchor?.Y ?? 0) + Math.Sin(angle) * radius;
            _bodies[id] = new Body(x, y);
            added++;
        }

        _order = [.. nodes];
        var index = _order.Select((id, i) => (id, i)).ToDictionary(p => p.id, p => p.i);
        _springs = edges
            .Where(e => index.ContainsKey(e.Source) && index.ContainsKey(e.Target) && e.Source != e.Target)
            .Select(e => (index[e.Source], index[e.Target]))
            .Distinct()
            .ToArray();
        Reheat(added > 0 || Alpha < 0.3 ? 1.0 : Alpha);
    }

    public void Reheat(double alpha = 0.5) => Alpha = Math.Max(Alpha, alpha);

    /// <summary>Advances the simulation one step.</summary>
    public void Step()
    {
        if (IsSettled || _order.Length == 0)
        {
            Alpha = 0;
            return;
        }

        var bodies = _order.Select(id => _bodies[id]).ToArray();
        var n = bodies.Length;

        for (var i = 0; i < n; i++)
        {
            var a = bodies[i];
            for (var j = i + 1; j < n; j++)
            {
                var b = bodies[j];
                var dx = a.X - b.X;
                var dy = a.Y - b.Y;
                var d2 = dx * dx + dy * dy;
                if (d2 < 0.01)
                {
                    dx = _random.NextDouble() - 0.5;
                    dy = _random.NextDouble() - 0.5;
                    d2 = 0.5;
                }

                var force = Repulsion / d2;
                var d = Math.Sqrt(d2);
                var fx = dx / d * force;
                var fy = dy / d * force;
                a.Vx += fx;
                a.Vy += fy;
                b.Vx -= fx;
                b.Vy -= fy;
            }
        }

        foreach (var (ai, bi) in _springs)
        {
            var a = bodies[ai];
            var b = bodies[bi];
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            var d = Math.Max(0.1, Math.Sqrt(dx * dx + dy * dy));
            var force = (d - SpringLength) * SpringStrength;
            var fx = dx / d * force;
            var fy = dy / d * force;
            a.Vx += fx;
            a.Vy += fy;
            b.Vx -= fx;
            b.Vy -= fy;
        }

        foreach (var body in bodies)
        {
            body.Vx -= body.X * Gravity;
            body.Vy -= body.Y * Gravity;
            if (body.IsFixed)
            {
                body.Vx = body.Vy = 0;
                continue;
            }

            var stepX = Math.Clamp(body.Vx * Alpha, -MaxStep, MaxStep);
            var stepY = Math.Clamp(body.Vy * Alpha, -MaxStep, MaxStep);
            body.X += stepX;
            body.Y += stepY;
            body.Vx *= Damping;
            body.Vy *= Damping;
        }

        Alpha *= 0.975;
    }

    /// <summary>Runs until settled (or <paramref name="maxSteps"/>), for reduced motion and tests.</summary>
    public void RunToRest(int maxSteps = 600)
    {
        for (var i = 0; i < maxSteps && !IsSettled; i++)
        {
            Step();
        }
    }

    public sealed class Body(double x, double y)
    {
        public double X { get; set; } = x;

        public double Y { get; set; } = y;

        public double Vx { get; set; }

        public double Vy { get; set; }

        /// <summary>Held in place while the user drags it.</summary>
        public bool IsFixed { get; set; }
    }
}
