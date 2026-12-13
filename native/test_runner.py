#!/usr/bin/env python3
"""Run Cargo's native test executables without holding the shared target lock.

native.sh builds the tests under the shared-target lock, asks Cargo for the executable
paths as JSON (`prepare`), and releases the lock.  This script copies those executables to
a private directory and runs the copies with Cargo's package working directories and test
arguments (`run`).  Another checkout may then build the shared target while the tests run.

    test_runner.py prepare BUILD_JSON EXECUTABLE_LOG PRIVATE_DIR > MANIFEST
    test_runner.py run MANIFEST [-- ARG...]

The first command copies this build's test executables.  The second prints the same
"Running ..." lines as Cargo (with the original target paths) and runs each copy in turn.
"""

import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys


EXECUTABLE_LINE = re.compile(r"^(\s*)Executable\s+(.+?)\s+\((.+)\)\s*$")


def selected_test_artifacts(build_json):
    """Cargo's test executables, in the order its JSON reports them."""
    artifacts = []
    seen = set()
    try:
        lines = Path(build_json).read_text(encoding="utf-8", errors="replace").splitlines()
    except OSError as exc:
        print(f"native test: cannot read Cargo's JSON output: {exc}", file=sys.stderr)
        raise SystemExit(1)
    for line in lines:
        try:
            message = json.loads(line)
        except json.JSONDecodeError:
            continue
        if message.get("reason") != "compiler-artifact":
            continue
        if not message.get("profile", {}).get("test"):
            continue
        if not message.get("target", {}).get("test"):
            continue
        executable = message.get("executable")
        if not executable or executable in seen:
            continue
        seen.add(executable)
        artifacts.append(message)
    return artifacts


def executable_lines(executable_log):
    """Cargo's `Executable ...` lines in the order its no-run phase prints them."""
    try:
        lines = Path(executable_log).read_text(encoding="utf-8", errors="replace").splitlines()
    except OSError:
        return []
    found = []
    for position, line in enumerate(lines):
        match = EXECUTABLE_LINE.match(line)
        if match:
            # Cargo aligns its status verbs to 12 columns: `  Executable` and `     Running`.
            running = f"     Running {match.group(2)} ({match.group(3)})"
            found.append((position, os.path.basename(match.group(3)), running))
    return found


def order_and_display(artifacts, lines):
    """Order JSON artifacts as Cargo prints them, keeping its original paths in the labels."""
    by_name = {}
    for position, name, line in lines:
        by_name.setdefault(name, []).append((position, line))
    used = set()
    ordered = []
    for index, artifact in enumerate(artifacts):
        name = os.path.basename(artifact["executable"])
        choice = next((item for item in by_name.get(name, []) if item[0] not in used), None)
        if choice is None:
            # The human log was unavailable (e.g. another --message-format): keep JSON order.
            ordered.append((len(lines) + index, artifact, f"     Running {artifact['executable']}"))
        else:
            position, line = choice
            used.add(position)
            ordered.append((position, artifact, line))
    ordered.sort(key=lambda item: item[0])
    return [(artifact, line) for _, artifact, line in ordered]


def prepare(build_json, executable_log, private_dir):
    artifacts = selected_test_artifacts(build_json)
    private = Path(private_dir).resolve()
    private.mkdir(parents=True, exist_ok=True)
    tests = []
    used_names = set()
    lines = executable_lines(executable_log)
    for index, (artifact, running) in enumerate(order_and_display(artifacts, lines)):
        source = Path(artifact["executable"])
        if not source.is_file():
            print(f"native test: Cargo's test executable is missing: {source}", file=sys.stderr)
            return 1
        name = source.name
        if name in used_names:
            name = f"{index}-{name}"
        used_names.add(name)
        destination = private / name
        shutil.copy2(source, destination)
        destination.chmod(destination.stat().st_mode | 0o111)
        manifest_dir = str(Path(artifact["manifest_path"]).parent)
        source_dir = source.parent
        library_dirs = [str(source_dir)]
        if source_dir.name == "deps":
            library_dirs.append(str(source_dir.parent))
        tests.append(
            {
                "copy": str(destination),
                "cwd": manifest_dir,
                "running": running,
                "library_dirs": library_dirs,
                "target": artifact.get("target", {}),
                "package_id": artifact.get("package_id", ""),
            }
        )
    json.dump({"tests": tests}, sys.stdout)
    sys.stdout.write("\n")
    return 0


def runtime_environment(test):
    """The parts of Cargo's test-process environment the native tests rely on."""
    env = os.environ.copy()
    env["CARGO_MANIFEST_DIR"] = test["cwd"]
    # Cargo puts the target's directories on the dynamic-library path for a test process.
    target_roots = list(test.get("library_dirs", []))
    old_library_path = env.get("LD_LIBRARY_PATH")
    if old_library_path:
        target_roots.append(old_library_path)
    if target_roots:
        env["LD_LIBRARY_PATH"] = os.pathsep.join(target_roots)
    return env


def target_selector(test):
    """The target flag Cargo names in a `test failed, to rerun pass ...` line."""
    target = test.get("target", {})
    kinds = target.get("kind", [])
    name = target.get("name", "?")
    if "lib" in kinds:
        return "--lib"
    if "bin" in kinds:
        return f"--bin {name}"
    if "test" in kinds:
        return f"--test {name}"
    if "example" in kinds:
        return f"--example {name}"
    if "bench" in kinds:
        return f"--bench {name}"
    return str(name)


def run(manifest_path, arguments):
    try:
        manifest = json.loads(Path(manifest_path).read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as exc:
        print(f"native test: cannot read the test manifest: {exc}", file=sys.stderr)
        return 1
    tests = manifest.get("tests", [])
    no_fail_fast = os.environ.get("FFXU_NATIVE_NO_FAIL_FAST") == "1"
    failures_path = os.environ.get("FFXU_NATIVE_FAILURES")
    status = 0
    for test in tests:
        print(test["running"], flush=True)
        try:
            completed = subprocess.run(
                [test["copy"], *arguments],
                cwd=test["cwd"],
                env=runtime_environment(test),
                check=False,
            )
            result = completed.returncode
        except OSError as exc:
            print(f"native test: cannot run {test['copy']}: {exc}", file=sys.stderr)
            result = 1
        if result < 0:
            result = 128 + (-result)
        if result != 0:
            status = result
            selector = target_selector(test)
            print(f"error: test failed, to rerun pass `{selector}`", file=sys.stderr, flush=True)
            if failures_path:
                with open(failures_path, "a", encoding="utf-8") as failures:
                    failures.write(selector + "\n")
            if not no_fail_fast:
                break
    return status


def summarize_failures(path):
    """Cargo's final summary after `--no-fail-fast`."""
    try:
        selectors = [line.strip() for line in Path(path).read_text(encoding="utf-8").splitlines() if line.strip()]
    except OSError:
        return 0
    if not selectors:
        return 0
    noun = "target" if len(selectors) == 1 else "targets"
    print(f"error: {len(selectors)} {noun} failed:", file=sys.stderr)
    for selector in selectors:
        print(f"    `{selector}`", file=sys.stderr)
    return 0


def main(argv):
    if len(argv) >= 2 and argv[1] == "prepare" and len(argv) == 5:
        return prepare(argv[2], argv[3], argv[4])
    if len(argv) >= 3 and argv[1] == "run" and argv[3] == "--":
        return run(argv[2], argv[4:])
    if len(argv) == 3 and argv[1] == "summarize":
        return summarize_failures(argv[2])
    print(__doc__.strip(), file=sys.stderr)
    return 2


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))