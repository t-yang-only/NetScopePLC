namespace NetScopePLC;

// 上联只来自文件。同区地址歧义、缺失、环路都不能用猜测代替。
internal sealed class InventoryTopology
{
    public const int ViewLimit = 400;
    public const int CardWidth = 216, CardHeight = 92, StepX = 272, StepY = 112;

    private sealed class Link(InventoryEntry row)
    {
        public InventoryEntry Row { get; } = row;
        public Link? Parent;
        public string Issue = "";
        public int Mark;
    }

    private readonly Dictionary<InventoryEntry, Link> _links = new(ReferenceEqualityComparer.Instance);

    public InventoryTopology(IEnumerable<InventoryEntry> entries)
    {
        foreach (var row in entries) _links.Add(row, new Link(row));
        var index = _links.Values.ToLookup(x => (x.Row.Area, x.Row.Address));
        foreach (var link in _links.Values)
        {
            var row = link.Row;
            if (index[(row.Area, row.Address)].Skip(1).Any()) link.Issue = "同区地址重复";
            else if (row.Upstream.Length == 0) continue;
            else if (!IPv4.IsValid(row.Upstream)) link.Issue = "上联 IP 无效";
            else if (row.Upstream == row.Address) link.Issue = "上联指向自身";
            else
            {
                var parents = index[(row.Area, row.Upstream)];
                if (!parents.Any()) link.Issue = "同区无此上联";
                else if (parents.Skip(1).Any()) link.Issue = "上联地址重复";
                else link.Parent = parents.First();
            }
        }

        // 每行至多一条上联。迭代遍历，长链和环路不占用递归栈。
        var path = new List<Link>();
        foreach (var start in _links.Values)
        {
            if (start.Mark != 0) continue;
            path.Clear();
            var cursor = start;
            while (cursor != null && cursor.Mark == 0)
            {
                cursor.Mark = 1;
                path.Add(cursor);
                cursor = cursor.Parent;
            }
            if (cursor is { Mark: 1 })
            {
                for (int i = path.Count - 1; i >= 0; i--)
                {
                    path[i].Parent = null;
                    path[i].Issue = "上联成环";
                    if (path[i] == cursor) break;
                }
            }
            foreach (var item in path) item.Mark = 2;
        }
    }

    internal sealed class Node(InventoryEntry row)
    {
        public InventoryEntry Row { get; } = row;
        public Node? Parent;
        public readonly List<Node> Children = [];
        public string Note = "";
        public bool HiddenParent;
        public int X, Y;
    }

    internal sealed record Group(string Label, int Y, int Height, int Count);
    internal sealed record Diagram(List<Node> Nodes, List<Group> Groups, int Width, int Height)
    {
        public int Lines => Nodes.Count(n => n.Parent != null);
        public int Issues => Nodes.Count(n => n.Note.Length > 0 && !n.HiddenParent);
        public int Hidden => Nodes.Count(n => n.HiddenParent);
    }

    public Diagram Layout(IReadOnlyList<InventoryEntry> rows)
    {
        if (rows.Count > ViewLimit) throw new ArgumentOutOfRangeException(nameof(rows), "请先筛选区域或网段。");
        var visible = new Dictionary<InventoryEntry, Node>(ReferenceEqualityComparer.Instance);
        foreach (var row in rows) visible.Add(row, new Node(row));
        foreach (var node in visible.Values)
        {
            var link = _links[node.Row];
            node.Note = link.Issue;
            if (link.Parent == null) continue;
            if (visible.TryGetValue(link.Parent.Row, out var parent))
            {
                parent.Children.Add(node);
                node.Parent = parent;
            }
            else
            {
                node.Note = "上联已筛除";
                node.HiddenParent = true;
            }
        }

        int y = 80;
        var groups = new List<Group>();
        void Place(Node node, int x)
        {
            node.X = x;
            if (node.Children.Count == 0)
            {
                node.Y = y;
                y += StepY;
                return;
            }
            foreach (var child in node.Children) Place(child, x + StepX);
            node.Y = (node.Children[0].Y + node.Children[^1].Y) / 2;
        }

        foreach (var area in visible.Values.GroupBy(n => n.Row.Area))
        {
            int start = y;
            y += 48;
            foreach (var root in area.Where(n => n.Parent == null && n.Children.Count != 0))
                Place(root, 40);
            foreach (var subnet in area.Where(n => n.Parent == null && n.Children.Count == 0).GroupBy(n => n.Row.Subnet))
            {
                int col = 0;
                foreach (var node in subnet)
                {
                    node.X = 40 + col * StepX;
                    node.Y = y;
                    if (++col == 3) { col = 0; y += StepY; }
                }
                if (col != 0) y += StepY;
            }
            groups.Add(new Group(area.Key, start, y - start, area.Count()));
            y += 16;
        }
        int width = Math.Max(840, visible.Values.Select(n => n.X + CardWidth + 40).DefaultIfEmpty().Max());
        return new Diagram([..visible.Values], groups, width, y + 8);
    }
}
