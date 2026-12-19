if (args is ["--topology-benchmark"])
{
    TopologyBenchmark.Run();
    return;
}
if (args.Length != 0) throw new ArgumentException("Expected --topology-benchmark or no arguments.");

int count = 0;
TopologyChecks.Run((ok, message) =>
{
    if (!ok) throw new InvalidOperationException(message);
    count++;
});
Console.WriteLine($"PASS: {count} offline topology checks");
