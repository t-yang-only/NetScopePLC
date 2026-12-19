using NetScopePLC;
using System.Diagnostics;

internal static class TopologyChecks
{
    public static void Run(Action<bool, string> check)
    {
        InventoryEntry Row(string address, string parent = "", string area = "一号线") =>
            new(area, address, address, "设备", "未确认", "", "", "未填写", "", "", "", parent);

        var root = Row("192.0.2.1");
        var child = Row("192.0.2.2", root.Address);
        var leaf = Row("198.51.100.1", child.Address);
        var peer = Row("192.0.2.4", root.Address);
        var other = Row(root.Address, "", "二号线");
        var otherChild = Row(child.Address, root.Address, "二号线");
        var unknown = Row("192.0.2.6", "192.0.2.4", "二号线");
        InventoryEntry[] tree = [child, root, other, otherChild, peer, leaf, unknown];
        var index = new InventoryTopology(tree);
        var diagram = index.Layout(tree);
        check(diagram.Nodes.Count == tree.Length && diagram.Groups.Count == 2 && diagram.Lines == 4, "已声明的连接丢失");
        check(ReferenceEquals(diagram.Nodes[3].Parent?.Row, other) && diagram.Nodes[6].Note == "同区无此上联", "不同区域同地址误连");
        check(diagram.Nodes[5].Parent?.Row == child && diagram.Nodes[5].X > diagram.Nodes[0].X, "上联出现在子设备之后无法连线");
        var filtered = index.Layout([leaf, child]);
        check(filtered.Lines == 1 && filtered.Hidden == 1 && filtered.Issues == 0, "筛选后生成了虚假上联");
        check(index.Layout([]).Nodes.Count == 0, "空筛选应清空画布");

        var duplicate = Row(root.Address);
        var duplicates = new InventoryTopology([root, child, duplicate]);
        check(duplicates.Layout([root, duplicate, child]).Issues == 3, "重复数据行不应合并");
        check(duplicates.Layout([child, root]).Lines == 0, "筛选后错误消除了原有地址歧义");

        var cycle = new[] { Row("192.0.2.1", "192.0.2.2"), Row("192.0.2.2", "192.0.2.3"),
            Row("192.0.2.3", "192.0.2.1"), Row("192.0.2.4", "192.0.2.4"), Row("192.0.2.5", "invalid") };
        var invalid = new InventoryTopology(cycle).Layout(cycle);
        check(invalid.Lines == 0 && invalid.Issues == 5, "环路、自连或无效地址未拦截");
        check(invalid.Nodes.Take(3).All(n => n.Note == "上联成环"), "未标记完整环路");
        var legacy = new[] { root, other, Row("192.0.2.22") };
        check(new InventoryTopology(legacy).Layout(legacy).Lines == 0, "无上联列时不应推断物理连线");

        string Ip(int i) => $"10.10.{i / 256}.{i % 256}";
        var chain = Enumerable.Range(0, 10000).Select(i => Row(Ip(i), Ip(i+1))).ToList();
        var clock = Stopwatch.StartNew();
        var large = new InventoryTopology(chain);
        Console.WriteLine($"Offline index: {chain.Count} rows / {clock.ElapsedMilliseconds} ms");
        var page = large.Layout(chain.Take(InventoryTopology.ViewLimit).ToArray());
        check(page.Lines == InventoryTopology.ViewLimit - 1 && page.Hidden == 1, "长链错误");
        foreach (var layout in new[] { diagram, invalid, page })
            check(layout.Nodes.All(n => n.X + InventoryTopology.CardWidth <= layout.Width &&
                n.Y + InventoryTopology.CardHeight <= layout.Height && layout.Nodes.All(m => n == m ||
                    Math.Abs(n.X-m.X) >= InventoryTopology.CardWidth || Math.Abs(n.Y-m.Y) >= InventoryTopology.CardHeight)), "设备卡片越界或重叠");
    }
}
