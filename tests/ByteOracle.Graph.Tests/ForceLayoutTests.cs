namespace ByteOracle.Graph.Tests;

public sealed class ForceLayoutTests
{
    private static double Distance(ForceLayout layout, Guid a, Guid b)
    {
        var p = layout.Bodies[a];
        var q = layout.Bodies[b];
        return Math.Sqrt(Math.Pow(p.X - q.X, 2) + Math.Pow(p.Y - q.Y, 2));
    }

    [Fact]
    public void Layout_settles_with_finite_positions()
    {
        var ids = Enumerable.Range(0, 60).Select(_ => Guid.NewGuid()).ToList();
        var edges = ids.Skip(1).Select((id, i) => (ids[i / 3], id)).ToList(); // a tree
        var layout = new ForceLayout();
        layout.SetGraph(ids, edges);
        layout.RunToRest();

        Assert.True(layout.IsSettled);
        Assert.All(layout.Bodies.Values, b => Assert.True(double.IsFinite(b.X) && double.IsFinite(b.Y)));
    }

    [Fact]
    public void Linked_nodes_end_up_closer_than_unlinked_ones()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var d = Guid.NewGuid();
        var layout = new ForceLayout();
        layout.SetGraph([a, b, c, d], [(a, b), (c, d)]);
        layout.RunToRest();

        Assert.True(Distance(layout, a, b) < Distance(layout, a, c));
        Assert.True(Distance(layout, c, d) < Distance(layout, b, d));
    }

    [Fact]
    public void Nodes_do_not_collapse_onto_each_other()
    {
        var ids = Enumerable.Range(0, 25).Select(_ => Guid.NewGuid()).ToList();
        var hub = ids[0];
        var layout = new ForceLayout();
        layout.SetGraph(ids, ids.Skip(1).Select(id => (hub, id)).ToList()); // star
        layout.RunToRest();

        for (var i = 0; i < ids.Count; i++)
        {
            for (var j = i + 1; j < ids.Count; j++)
            {
                Assert.True(Distance(layout, ids[i], ids[j]) > 15, "Two nodes overlap");
            }
        }
    }

    [Fact]
    public void Expanding_keeps_existing_positions_and_places_new_nodes_near_their_anchor()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var layout = new ForceLayout();
        layout.SetGraph([a, b], [(a, b)]);
        layout.RunToRest();
        var before = (layout.Bodies[a].X, layout.Bodies[a].Y);

        var c = Guid.NewGuid();
        layout.SetGraph([a, b, c], [(a, b), (b, c)]);
        Assert.Equal(before, (layout.Bodies[a].X, layout.Bodies[a].Y)); // untouched until the simulation runs
        Assert.True(Distance(layout, b, c) < 120);
        Assert.False(layout.IsSettled);

        layout.SetGraph([a], []);
        Assert.Single(layout.Bodies);
    }

    [Fact]
    public void Fixed_nodes_stay_where_they_are_held()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var layout = new ForceLayout();
        layout.SetGraph([a, b], [(a, b)]);
        layout.Bodies[a].X = 500;
        layout.Bodies[a].Y = -300;
        layout.Bodies[a].IsFixed = true;
        layout.RunToRest();
        Assert.Equal(500, layout.Bodies[a].X);
        Assert.Equal(-300, layout.Bodies[a].Y);
    }
}
