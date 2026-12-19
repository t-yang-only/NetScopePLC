using System.Diagnostics;
using System.Text;
using NetScopePLC;

// Keep the timing boundary identical to experiments/rattle/src/main.rt.
// All normalization, parsing and output happen outside the timed sections.
internal static class TopologyBenchmark
{
    public static void Run()
    {
        // The driver sends UTF-8. A console code page can split a Chinese label
        // at a buffer boundary and put a single row in a spurious new area.
        var utf8 = new UTF8Encoding(false, true);
        using var input = new StreamReader(Console.OpenStandardInput(), utf8);
        Console.OutputEncoding = utf8;
        int runs = int.Parse(input.ReadLine()!);
        if (runs is < 1 or > 1000) throw new InvalidDataException("Invalid run count");
        var rows = new List<InventoryEntry>();
        var visible = new List<InventoryEntry>();
        var ids = new Dictionary<InventoryEntry, int>(ReferenceEqualityComparer.Instance);
        while (input.ReadLine() is { } line)
        {
            var parts = line.Split('\t');
            if (parts.Length != 5 || parts[0].Length == 0 || !IPv4.IsValid(parts[1]) || parts[4] is not ("0" or "1"))
                throw new InvalidDataException("Invalid snapshot");
            var row = new InventoryEntry(parts[0], parts[1], "", "", "", "", "", parts[3], "", "", "", parts[2]);
            ids.Add(row, rows.Count);
            rows.Add(row);
            if (parts[4] == "1") visible.Add(row);
        }
        var times = new (long Index, long Total)[runs];
        for (int run = 0; run < runs; run++)
        {
            long start = Stopwatch.GetTimestamp();
            var index = new InventoryTopology(rows);
            long indexed = Stopwatch.GetTimestamp();
            var map = index.Layout(visible);
            long end = Stopwatch.GetTimestamp();
            times[run] = (Nanos(indexed - start), Nanos(end - start));
            if (run + 1 != runs) continue;
            Console.WriteLine($"D\t{map.Width}\t{map.Height}");
            foreach (var g in map.Groups)
            {
                int first = ids[visible.First(row => row.Area == g.Label)];
                Console.WriteLine($"G\t{first}\t{g.Y}\t{g.Height}\t{g.Count}");
            }
            foreach (var node in map.Nodes)
            {
                int parent = node.Parent == null ? 0 : ids[node.Parent.Row] + 1;
                Console.WriteLine($"N\t{ids[node.Row]}\t{parent}\t{node.X}\t{node.Y}\t{node.Note}");
            }
        }
        foreach (var t in times) Console.WriteLine($"T\t{t.Index}\t{t.Total}");
    }

    private static long Nanos(long ticks) => (long)(ticks * (1e9 / Stopwatch.Frequency));
}
