"""Run on Windows. Compare the in-process .NET cost with a one-shot WSL worker."""
import argparse
import json
import subprocess
import threading
import time
from pathlib import Path
from compare import BASELINE, encode, generate, run, sample, stats


def reused(command, payload, expected):
    frame = str(len(payload)).encode("ascii") + b"\n" + payload
    samples = []
    with subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE) as worker:
        guard = threading.Timer(60, worker.kill)
        guard.start()
        try:
            worker.stdin.write(b"stream\n")
            for attempt in range(12):
                start = time.perf_counter_ns()
                worker.stdin.write(frame)
                worker.stdin.flush()
                lines = [worker.stdout.readline() for _ in range(len(expected) + 1)]
                actual = b"".join(lines).decode("utf-8").splitlines()
                elapsed = time.perf_counter_ns() - start
                if not actual or actual[:-1] != expected or not actual[-1].startswith("T\t"):
                    raise ValueError("Persistent worker result mismatch")
                if attempt:
                    samples.append(elapsed)
            # A different, empty snapshot must not show any previous records.
            worker.stdin.write(b"2\n1\n")
            worker.stdin.close()
            tail = worker.stdout.read().decode("utf-8").splitlines()
            if worker.wait() or len(tail) != 2 or tail[0] != "D\t840\t88" or not tail[1].startswith("T\t"):
                raise ValueError("Persistent worker retained previous rows or failed to exit")
        finally:
            if worker.poll() is None:
                worker.kill()
            guard.cancel()
    return samples


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("linux_binary", help="Absolute WSL path of a trusted sandbox launcher")
    parser.add_argument("--distro", default="Ubuntu")
    parser.add_argument("--results", type=Path)
    args = parser.parse_args()
    baseline = ["dotnet", BASELINE, "--topology-benchmark"]
    candidate = ["wsl.exe", "-d", args.distro, "--exec", args.linux_binary]
    report = {}
    # Keep Chinese issue text as well as area names in this transport check.
    snapshot = encode([(*r[:4], r[1].endswith(".10")) for r in sample()], 1)
    if run(baseline, snapshot, 1)[0] != run(candidate, snapshot, 1)[0]:
        raise ValueError("UTF-8 sample mismatch")
    for n in (400, 10000, 100000):
        rows = generate(n, "tree")
        expected, times = run(baseline, encode(rows, 38), 38)
        # Only the internal original computation competes with the bridge.
        # Normalize both payloads in advance. Count launch, stdin/out, and exit on WSL.
        payload = encode(rows, 1)
        samples = []
        for attempt in range(12):
            start = time.perf_counter_ns()
            actual, _ = run(candidate, payload, 1)
            elapsed = time.perf_counter_ns() - start
            if actual != expected:
                raise ValueError(f"{n} rows | output mismatch")
            if attempt:
                samples.append(elapsed)
        old = [t for _, t in times[7:]]
        persistent = reused(candidate, payload, expected)
        report[n] = {"windows_compute": stats(old), "wsl_call": stats(samples),
                     "wsl_reused": stats(persistent), "reused_ns": persistent,
                     "windows_ns": old, "wsl_ns": samples, "input_bytes": len(payload)}
        print(n, stats(old), stats(samples), stats(persistent), flush=True)
    if args.results:
        args.results.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
