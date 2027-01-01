#!/usr/bin/env python3
"""Run Cargo's native test executables without holding the shared target lock.

native.sh builds the tests under the shared-target lock, asks Cargo for the executable
paths as JSON (`prepare`), and releases the lock.  This script copies those executables to
a private directory and runs the copies with Cargo's package working directories and test
arguments (`run`).  Another checkout may then build the shared target while the tests run.

    test_runner.py prepare BUILD_JSON EXECUTABLE_LOG PRIVATE_DIR > MANIFEST
    test_runner.py has-doctests MANIFEST
    test_runner.py filter-log LOG_PATH PREFIX
    test_runner.py run MANIFEST [-- ARG...]
    test_runner.py summarize FAILURES_PATH

The first command copies this build's test executables.  The `run` command prints the same
"Running ..." lines as Cargo (with the original target paths) and runs each copy in turn.
"""

import json
import os
from pathlib import Path
import re
import shutil
import signal
import subprocess
import sys


ANSI_ESCAPE = re.compile(r"\x1b\[[0-9;]*[A-Za-z]")
EXECUTABLE_LINE = re.compile(r"^(\s*)Executable\s+(.+?)\s+\((.+)\)\s*$")
KIND_ORDER = {
    "lib": 0,
    "rlib": 0,
    "cdylib": 0,
    "dylib": 0,
    "staticlib": 0,
    "proc-macro": 0,
    "bin": 1,
    "test": 2,
    "example": 3,
    "bench": 4,
}


def strip_ansi(text):
    return ANSI_ESCAPE.sub("", text)


def _target_has_doctests(target):
    if "doctest" in target:
        return bool(target["doctest"])
    kinds = target.get("kind", [])
    return any(kind in ("lib", "rlib", "proc-macro") for kind in kinds)


def selected_test_artifacts(build_json):
    """Cargo's test executables (in JSON order) and whether any selected package has doctests."""
    compiler_artifacts = []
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
        compiler_artifacts.append(message)
        if not message.get("profile", {}).get("test"):
            continue
        executable = message.get("executable")
        if not executable or executable in seen:
            continue
        seen.add(executable)
        artifacts.append(message)
    selected_pkgs = {a.get("package_id") for a in artifacts if a.get("package_id")}
    has_doctests = any(
        _target_has_doctests(m.get("target", {}))
        for m in compiler_artifacts
        if (not selected_pkgs or m.get("package_id") in selected_pkgs)
    )
    return artifacts, has_doctests


def executable_lines(executable_log):
    """Cargo's `Executable ...` lines in the order its no-run phase prints them."""
    try:
        lines = Path(executable_log).read_text(encoding="utf-8", errors="replace").splitlines()
    except OSError:
        return []
    found = []
    for position, line in enumerate(lines):
        match = EXECUTABLE_LINE.match(strip_ansi(line))
        if match:
            # Cargo aligns its status verbs to 12 columns: `  Executable` and `     Running`.
            running = f"     Running {match.group(2)} ({match.group(3)})"
            found.append((position, os.path.basename(match.group(3)), running))
    return found


def _fallback_sort_key(artifact):
    """Deterministic Cargo-like execution order when `Executable` lines are absent (e.g. -q)."""
    manifest_path = artifact.get("manifest_path", "")
    pkg_name = Path(manifest_path).parent.name if manifest_path else artifact.get("package_id", "")
    target = artifact.get("target", {})
    kinds = target.get("kind", [])
    rank = min((KIND_ORDER.get(kind, 5) for kind in kinds), default=5)
    return (pkg_name, rank, target.get("name", ""), artifact.get("executable", ""))


def order_and_display(artifacts, lines):
    """Order JSON artifacts as Cargo prints them, keeping its original paths in the labels."""
    by_name = {}
    for position, name, line in lines:
        by_name.setdefault(name, []).append((position, line))
    used = set()
    matched = []
    unmatched = []
    for artifact in artifacts:
        name = os.path.basename(artifact["executable"])
        choice = next((item for item in by_name.get(name, []) if item[0] not in used), None)
        if choice is None:
            unmatched.append(
                (_fallback_sort_key(artifact), artifact, f"     Running {artifact['executable']}")
            )
        else:
            position, line = choice
            used.add(position)
            matched.append((position, artifact, line))
    matched.sort(key=lambda item: item[0])
    unmatched.sort(key=lambda item: item[0])
    return [(artifact, line) for _, artifact, line in matched] + [
        (artifact, line) for _, artifact, line in unmatched
    ]


def prepare(build_json, executable_log, private_dir):
    artifacts, has_doctests = selected_test_artifacts(build_json)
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
    json.dump({"tests": tests, "has_doctests": has_doctests}, sys.stdout)
    sys.stdout.write("\n")
    return 0


def has_doctests_cmd(manifest_path):
    try:
        manifest = json.loads(Path(manifest_path).read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as exc:
        print(f"native test: cannot read the test manifest: {exc}", file=sys.stderr)
        return 1
    return 0 if manifest.get("has_doctests") else 1


def filter_log(log_path, prefix):
    """Print log lines except those whose ANSI-stripped form starts with `prefix`."""
    try:
        with open(log_path, encoding="utf-8", errors="replace") as handle:
            for line in handle:
                if strip_ansi(line).startswith(prefix):
                    continue
                sys.stdout.write(line)
    except OSError as exc:
        print(f"native test: cannot read log {log_path}: {exc}", file=sys.stderr)
        return 1
    sys.stdout.flush()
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


def _package_name(test):
    package_id = test.get("package_id", "")
    if "#" in package_id:
        head = package_id.split("#", 1)[0]
        tail = head.rsplit("/", 1)[-1]
        if "@" in tail:
            return tail.split("@", 1)[0]
        if tail:
            return tail
    cwd = test.get("cwd", "")
    return Path(cwd).name if cwd else ""


def target_selector(test):
    """The target flag Cargo names in a `test failed, to rerun pass ...` line."""
    target = test.get("target", {})
    kinds = target.get("kind", [])
    name = target.get("name", "?")
    if "lib" in kinds:
        flag = "--lib"
    elif "bin" in kinds:
        flag = f"--bin {name}"
    elif "test" in kinds:
        flag = f"--test {name}"
    elif "example" in kinds:
        flag = f"--example {name}"
    elif "bench" in kinds:
        flag = f"--bench {name}"
    else:
        flag = str(name)
    pkg = _package_name(test)
    return f"-p {pkg} {flag}" if pkg else flag


def run(manifest_path, arguments):
    try:
        manifest = json.loads(Path(manifest_path).read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as exc:
        print(f"native test: cannot read the test manifest: {exc}", file=sys.stderr)
        return 1
    tests = manifest.get("tests", [])
    no_fail_fast = os.environ.get("FFXU_NATIVE_NO_FAIL_FAST") == "1"
    quiet = os.environ.get("FFXU_NATIVE_QUIET") == "1"
    failures_path = os.environ.get("FFXU_NATIVE_FAILURES")
    status = 0
    for test in tests:
        if not quiet:
            print(test["running"], file=sys.stderr, flush=True)
        sys.stdout.flush()
        sys.stderr.flush()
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
            if result != 101:  # what a test program with failed tests exits with: this one crashed or was ended
                print(f"error: test program ended with exit status {result}: `{selector}`", file=sys.stderr)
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
    if len(argv) == 5 and argv[1] == "prepare":
        return prepare(argv[2], argv[3], argv[4])
    if len(argv) == 3 and argv[1] == "has-doctests":
        return has_doctests_cmd(argv[2])
    if len(argv) == 4 and argv[1] == "filter-log":
        return filter_log(argv[2], argv[3])
    if len(argv) >= 4 and argv[1] == "run" and argv[3] == "--":
        return run(argv[2], argv[4:])
    if len(argv) == 3 and argv[1] == "summarize":
        return summarize_failures(argv[2])
    print(__doc__.strip(), file=sys.stderr)
    return 2


if __name__ == "__main__":
    try:
        raise SystemExit(main(sys.argv))
    except KeyboardInterrupt:
        signal.signal(signal.SIGINT, signal.SIG_DFL)
        os.kill(os.getpid(), signal.SIGINT)
