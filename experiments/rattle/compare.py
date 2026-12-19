"""Differential test and timing harness. Only uses generated or repository example data."""
import argparse
import csv
import difflib
import json
import math
import os
from pathlib import Path
import random
import statistics
import subprocess

ROOT = Path(__file__).resolve().parents[2]
BASELINE = Path(__file__).resolve().parent / "baseline/bin/Release/net10.0/TopologyBaseline.dll"


def sample():
    with (ROOT / "docs/inventory-example.csv").open(encoding="utf-8-sig", newline="") as f:
        return [(r["区域"], r["IP"], r["上联IP"], r["网段"], True) for r in csv.DictReader(f)]


def ip(i):
    return f"10.{i // 65536}.{i // 256 % 256}.{i % 256}"


def generate(size, shape):
    rows = []
    for i in range(size):
        if shape == "chain":
            rows.append(("链", ip(i), ip(i + 1) if i + 1 < size else "", "未填写", i < 400))
        else:
            area, j = divmod(i, 1000)
            parent = ip((j - 1) // 8) if j else ""
            rows.append((f"产线{area}", ip(j), parent, "10.0.0.0/16", i < 400))
    return rows


def scenarios():
    yield "empty", []
    yield "hidden", [(*r[:4], False) for r in sample()]
    yield "one-area", [(*r[:4], r[0] == "一号线") for r in sample()]
    yield "overlap", [(*r[:4], r[1].endswith(".10")) for r in sample()]
    yield "cycle-tail", [("A", ip(i), ip(p), "-", True)
                         for i, p in enumerate([1, 2, 3, 1, 3, 5, 42])]
    yield "duplicates", [("A", ip(i), p, "-", visible) for i, p, visible in [
        (0, "", True), (0, "", False), (2, ip(0), True), (3, ip(4), True), (4, "", False)]]
    bad = ["127.1", "1.02.3.4", "300.1.2.3", "1.2.3.4.", "1..2.3", "::1", "?", "1.2.3.４",
           "1.1.1.-1", "0.0.0.0", "255.255.255.255", "1.2.3.4"]
    yield "ipv4", [("A", ip(i), p, "-", True) for i, p in enumerate(bad)]
    yield "standalone", [("A", ip(i), "", f"subnet{i % 4}", True) for i in range(400)]
    rng = random.Random(140)
    for k in range(24):
        rows = []
        n = rng.randint(10, 400)
        for i in range(n):
            addr = i // 3 if rng.random() >= .12 else rng.randrange(n // 3)
            parent = rng.choice(["", "bad", ip(rng.randrange(n // 3 + 3)),
                                 ip(max(0, (addr - 1) // 2)), ip(addr)])
            rows.append((f"区{i % 3}", ip(addr), parent, str(addr % 3), rng.random() >= .2))
        rng.shuffle(rows)
        yield f"random-{k}", rows


def encode(rows, runs):
    return (str(runs) + "\n" + "".join(
        f"{a}\t{ip_addr}\t{p}\t{s}\t{int(v)}\n" for a, ip_addr, p, s, v in rows
    )).encode("utf-8")


def run(command, payload, runs):
    result = subprocess.run(command, input=payload, stdout=subprocess.PIPE, timeout=90, check=True,
                            env={**os.environ, "DOTNET_TieredCompilation": "0"})
    lines = result.stdout.decode("utf-8").splitlines()
    if len(lines) <= runs or not lines[0].startswith("D\t"):
        raise ValueError("Missing diagram")
    times = []
    for line in lines[-runs:]:
        marker, index, total = line.split("\t")
        if marker != "T" or not 0 <= int(index) <= int(total):
            raise ValueError("Invalid timings")
        times.append([int(index), int(total)])
    return lines[:-runs], times


def compare(name, rows, runs, commands, reverse=False):
    payload = encode(rows, runs)
    output, samples = {}, {}
    for engine in reversed(commands) if reverse else commands:
        output[engine], samples[engine] = run(commands[engine], payload, runs)
    baseline, candidate = output["dotnet"], output["rattle"]
    if baseline != candidate:
        diff = difflib.unified_diff(baseline, candidate, "dotnet", "rattle", lineterm="")
        raise ValueError(name + "\n" + "\n".join(list(diff)[:18]))
    if sum(line.startswith("N\t") for line in candidate) != sum(r[4] for r in rows):
        raise ValueError(name + " | lost visible rows")
    return samples


def stats(ns):
    return {"median_ms": statistics.median(ns) / 1e6,
            "p95_ms": sorted(ns)[math.ceil(.95 * len(ns)) - 1] / 1e6}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("binary", type=Path)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--results", type=Path)
    args = parser.parse_args()
    commands = {
        "dotnet": [args.dotnet, BASELINE, "--topology-benchmark"],
        "rattle": [args.binary.resolve()],
    }
    checks = []
    for name, rows in scenarios():
        compare(name, rows, 1, commands)
        checks.append(name)
    print(f"PASS {len(checks)} differential cases", flush=True)
    cases = [("example", sample()), ("tree400", generate(400, "tree")),
             ("chain400", generate(400, "chain")), ("tree10k", generate(10000, "tree")),
             ("chain10k", generate(10000, "chain")), ("tree100k", generate(100000, "tree"))]
    warmup, measured, pairs = 7, 31, 4
    results = {"checks": checks, "warmup": warmup, "measured": measured, "pairs": pairs, "cases": {}}
    for name, rows in cases:
        data = {key: [] for key in commands}
        for repeat in range(pairs):
            timings = compare(name, rows, warmup + measured, commands, repeat % 2 == 1)
            for key in data:
                data[key].extend(timings[key][warmup:])
        entry = {"rows": len(rows), "visible": sum(r[4] for r in rows)}
        for key, times in data.items():
            entry[key] = {"index": stats([i for i, t in times]),
                          "layout": stats([t - i for i, t in times]),
                          "total": stats([t for i, t in times]), "ns": times}
        old, new = [entry[k]["total"]["median_ms"] for k in commands]
        entry["ratio"] = old / new
        results["cases"][name] = entry
        print(f"{name:10}  {old:10.5f} -> {new:10.5f} ms   {old / new:.2f}x", flush=True)
    if args.results:
        args.results.write_text(json.dumps(results, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
