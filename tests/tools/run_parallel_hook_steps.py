#!/usr/bin/env python3
"""Run independent CI hook commands concurrently with isolated log output and fail-closed exit handling."""

from __future__ import annotations

import argparse
import concurrent.futures
import json
import os
import subprocess
import sys
import threading
import time


def run_step(step: dict[str, object]) -> tuple[str, int, float, str]:
    name = str(step["name"])
    cmd = [str(part) for part in step["cmd"]]  # type: ignore[index]
    env = dict(os.environ)
    extra_env = step.get("env")
    if isinstance(extra_env, dict):
        for key, value in extra_env.items():
            env[str(key)] = str(value)

    started = time.monotonic()
    result = subprocess.run(
        cmd,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        text=True,
        env=env,
        check=False,
    )
    elapsed = time.monotonic() - started
    return name, result.returncode, elapsed, result.stdout or ""


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--max-workers", type=int, default=4)
    parser.add_argument(
        "--step",
        action="append",
        required=True,
        help="JSON object describing a step: {\"name\": \"...\", \"cmd\": [...], \"env\": {...}}",
    )
    args = parser.parse_args(argv)
    if args.max_workers < 1:
        print("[parallel-hook-steps] --max-workers must be >= 1.", file=sys.stderr, flush=True)
        return 2

    steps = [json.loads(raw) for raw in args.step]
    print_lock = threading.Lock()
    failures: list[tuple[str, int]] = []
    overall_start = time.monotonic()

    def execute_and_report(step: dict[str, object]) -> None:
        name, rc, elapsed, output = run_step(step)
        status = "PASS" if rc == 0 else f"FAIL (exit {rc})"
        with print_lock:
            print(f"=== [{status}] {name} ({elapsed:.1f}s) ===", flush=True)
            if output:
                sys.stdout.write(output)
                if not output.endswith("\n"):
                    sys.stdout.write("\n")
                sys.stdout.flush()
            if rc != 0:
                failures.append((name, rc))

    with concurrent.futures.ThreadPoolExecutor(max_workers=min(args.max_workers, len(steps))) as pool:
        futures = [pool.submit(execute_and_report, step) for step in steps]
        for future in futures:
            future.result()

    total_elapsed = time.monotonic() - overall_start
    if failures:
        summary = ", ".join(f"{name}={rc}" for name, rc in failures)
        print(f"[parallel-hook-steps] Failed steps after {total_elapsed:.1f}s: {summary}", file=sys.stderr, flush=True)
        return 1

    print(f"[parallel-hook-steps] All {len(steps)} steps passed in {total_elapsed:.1f}s.", flush=True)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
