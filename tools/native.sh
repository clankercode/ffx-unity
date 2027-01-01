#!/usr/bin/env bash
# Build and test the native Unity plugin under the shared resource cap.
set -euo pipefail
repo="$(cd -- "$(dirname -- "$0")/.." && pwd)"
FFXU_LOCK_COMMAND="$0 $*"
# one Cargo target and one ffx-rust source path for every worktree (tools/wt.sh): the same source
# path keeps the shared target's cache valid (14 GB not rebuilt per lane); Cargo locks the target
root=$repo
# shellcheck source=tools/shared.sh
. "$repo/tools/shared.sh"   # $shared and take_build_lock
# shellcheck source=tools/mem-guard.sh
. "$repo/tools/mem-guard.sh"   # mem_capped: a memory limit for each job, and a wait for free memory before it
export CARGO_TARGET_DIR="${CARGO_TARGET_DIR:-$shared/.build/cargo-target}"
export FFX_NO_STEAM=1
cap=(mem_capped native-build) cap_test=(mem_capped native-test)
# The stamps of passing runs (tools/test-buckets.py; docs/dev-tools.md, "Test buckets"), keyed by the sources' contents
# before and after the run. A caller's own ffx-rust (FFX_RUST_DIR) is not the pinned one: it leaves none. A problem here
# is said and costs the stamp, never the run.
own_ffx_rust=${FFX_RUST_DIR:-}
native_buckets() { python3 -I "$repo/tools/test-buckets.py" --root "$repo" --proven "${proven:-}" "$@"; }
native_before() {   # <plugin-key, or keys native ...>
    [[ -z $own_ffx_rust && -n ${proven:-} ]] || return 0
    native_buckets "$@" || printf 'native: no stamp for this run (tools/test-buckets.py failed)\n' >&2
}
native_prove() {
    native_buckets "$@" || printf 'native: no stamp for this run (tools/test-buckets.py failed)\n' >&2
}
command="${1:-}"
platform="${2:-linux}"
if [[ "$command" == test ]]; then
    shift || true
    if [[ "${1:-}" == linux || "${1:-}" == windows ]]; then
        platform="$1"
        shift
    else
        platform=linux
    fi
    test_args=("$@")
fi
target=x86_64-pc-windows-msvc
case "$platform" in
    linux) unity_os=Linux; plugin=libffx_unity_core.so; artifact="$CARGO_TARGET_DIR/release/$plugin" ;;
    windows) unity_os=Windows; plugin=ffx_unity_core.dll; artifact="$CARGO_TARGET_DIR/$target/release/$plugin" ;;
    # Lane B574: the Linux plug-in for release packages. A plain `build linux` links against this machine's glibc
    # (2.43 here: atan2f@GLIBC_2.43), which the Steam Deck and current LTS distributions don't have. This one links
    # against Unity's own glibc 2.35 sysroot with Unity's LLVM (the same pair the IL2CPP player is built with), so the
    # plug-in needs nothing newer than the player itself. The explicit --target keeps its artifacts in their own
    # folder of the shared Cargo target, so the host build's cache is untouched.
    linux-portable) unity_os=Linux; plugin=libffx_unity_core.so
        artifact="$CARGO_TARGET_DIR/x86_64-unknown-linux-gnu/release/$plugin" ;;
    *) printf 'Unknown platform: %s\n' "$platform" >&2; exit 2 ;;
esac
own="$repo/.build/native/$platform/$plugin"   # this checkout's own copy of the plug-in it built last
# cargo is a heavy build: one at a time on the machine, with Unity builds too (install-unity only copies a file)
# Cargo's fingerprint for a workspace member is the same in every checkout (it hashes the path relative to the
# workspace), and freshness is by file times. So with one shared target, a checkout whose files are older than
# another checkout's last build gets that build's library and test binary as "fresh" (2026-12-05: progress build
# 025 shipped battle-menus' unlanded plug-in, and its native tests ran baaj-models' test binary). When the last
# build came from another checkout, mark this checkout's crates newer, so Cargo rebuilds them from this source
# (only our crates; the shared ffx-rust copy is the same everywhere and stays cached).
own_crates_newest() {
    local stamp="$CARGO_TARGET_DIR/.ffxu-last-checkout"
    if [[ "$(cat "$stamp" 2>/dev/null)" != "$repo" ]]; then
        find "$repo/native/ffx-unity-core" "$repo/native/ffx-import" "$repo/native/ffx-state-cs" \
             "$repo/native/ffxu-cli" "$repo/native/include" -type f -exec touch -- {} +
        mkdir -p "$CARGO_TARGET_DIR"
        printf '%s\n' "$repo" > "$stamp"
        printf 'native: the shared Cargo target was last built from another checkout; rebuilding this one'"'"'s crates\n' >&2
    fi
}
default_crates=(ffx-unity-core ffx-import ffx-state-cs)
default_pkg_args=()
for crate in "${default_crates[@]}"; do
    default_pkg_args+=(-p "$crate")
done
if [[ "$command" == test ]]; then
    # Game-gated tests (the editors' round trips, the archive readers, the headless boot, ffx-import)
    # run only with the game; without FFX_GAME_DIR they returned early and passed unseen in lanes and
    # releases (B134/B138/B232). Resolve/validate game dir and test routing before taking the build
    # lock so a misconfigured folder or unknown/ambiguous --test target fails at once.
    if [[ -n "${FFX_GAME_DIR:-}" ]]; then
        if [[ ! -f "$FFX_GAME_DIR/FFX.exe" || ! -f "$FFX_GAME_DIR/data/FFX_Data.vbf" ]]; then
            printf 'native test: configured FFX_GAME_DIR is missing FFX.exe or data/FFX_Data.vbf\n' >&2
            exit 1
        fi
        export FFX_GAME_DIR
    elif [[ -z ${FFX_GAME_DIR+x} ]]; then
        if game="$("$repo/tools/find-game.sh" 2>/dev/null)"; then
            export FFX_GAME_DIR="$game"
        fi
    else
        # FFX_GAME_DIR="" (set, empty): explicitly run without a game folder.
        unset FFX_GAME_DIR
    fi

    # Extra arguments after the optional platform go to cargo test (B205:
    # `tools/native.sh test linux --test fast_paths_census`). Default runs default_crates
    # (ffx-unity-core, ffx-import, ffx-state-cs); an explicit -p/--package/--workspace/--all
    # is passed through, and an unqualified --test NAME targets the single default crate that
    # owns tests/NAME.rs (or tests/NAME/main.rs), failing loudly if zero or multiple crates own it.
    has_pkg=0
    test_targets=()
    for ((i = 0; i < ${#test_args[@]}; i++)); do
        case "${test_args[i]}" in
            --) break ;;
            -p|--package)
                has_pkg=1
                (( ++i ))
                ;;
            -p?*|--package=*|--workspace|--all)
                has_pkg=1
                ;;
            --test)
                if (( i + 1 >= ${#test_args[@]} )); then
                    printf 'native test: --test requires a test target name\n' >&2
                    exit 2
                fi
                test_targets+=("${test_args[i + 1]}")
                (( ++i ))
                ;;
            --test=*)
                test_targets+=("${test_args[i]#--test=}")
                ;;
        esac
    done
    pkg_args=()
    if (( ! has_pkg )); then
        if (( ${#test_targets[@]} > 0 )); then
            routed_crate=""
            for target_name in "${test_targets[@]}"; do
                if [[ -z "$target_name" || "$target_name" == */* ]]; then
                    printf "native test: invalid --test target name '%s'\n" "$target_name" >&2
                    exit 2
                fi
                owners=()
                for crate in "${default_crates[@]}"; do
                    if [[ -f "$repo/native/$crate/tests/$target_name.rs" || -f "$repo/native/$crate/tests/$target_name/main.rs" ]]; then
                        owners+=("$crate")
                    fi
                done
                if (( ${#owners[@]} == 0 )); then
                    printf "native test: no default crate (%s) owns --test '%s'; pass -p <crate> if it lives elsewhere\n" \
                        "${default_crates[*]}" "$target_name" >&2
                    exit 2
                elif (( ${#owners[@]} > 1 )); then
                    printf "native test: --test '%s' is owned by multiple crates (%s); pass -p <crate>\n" \
                        "$target_name" "${owners[*]}" >&2
                    exit 2
                fi
                if [[ -z "$routed_crate" ]]; then
                    routed_crate="${owners[0]}"
                elif [[ "$routed_crate" != "${owners[0]}" ]]; then
                    printf 'native test: --test targets span multiple crates (%s, %s); run them separately or pass -p <crate>\n' \
                        "$routed_crate" "${owners[0]}" >&2
                    exit 2
                fi
            done
            pkg_args=(-p "$routed_crate")
        else
            pkg_args=("${default_pkg_args[@]}")
        fi
    fi
fi
# How this test invocation selects targets and what the test binaries themselves must receive.
# Cargo runs each executable it just built; after the build we run private copies instead.
parse_test_invocation() {
    local args=("$@")
    test_no_run=0
    test_doc_only=0
    test_target_selected=0
    test_has_filter=0
    test_no_fail_fast=0
    test_quiet=0
    test_help=0
    libtest_args=()
    local i arg
    for ((i = 0; i < ${#args[@]}; i++)); do
        arg=${args[i]}
        case "$arg" in
            --)
                for ((i++; i < ${#args[@]}; i++)); do libtest_args+=("${args[i]}"); done
                break
                ;;
            --no-run|--unit-graph) test_no_run=1 ;;
            --doc) test_doc_only=1; test_target_selected=1 ;;
            --no-fail-fast) test_no_fail_fast=1 ;;
            -h|--help) test_help=1; test_target_selected=1 ;;
            --lib|--bins|--tests|--examples|--benches|--all-targets)
                test_target_selected=1
                ;;
            --test|--bin|--example|--bench)
                test_target_selected=1
                (( ++i ))
                ;;
            --test=*|--bin=*|--example=*|--bench=*)
                test_target_selected=1
                ;;
            -p|--package|--exclude|-j|--jobs|-F|--features|--color|--config|-Z|--profile|--target|--target-dir|-m|--manifest-path|--message-format|--lockfile|--lockfile-path)
                (( ++i ))
                ;;
            -q|--quiet)
                test_quiet=1
                libtest_args+=(--quiet)
                ;;
            -*) ;;
            *)
                # Cargo skips doctests when a positional TESTNAME filter is passed before `--`
                # (unless `--doc` is explicitly given).
                test_has_filter=1
                libtest_args+=("$arg")
                ;;
        esac
    done
}
# Whether the run is of whole test programs as the buckets have them: no test name, no features or profile of its own.
whole_targets() {
    local i
    (( ${#libtest_args[@]} == test_quiet )) || return 1
    for ((i = 0; i < ${#test_args[@]}; i++)); do
        case ${test_args[i]} in
            -p|--package|--test) (( ++i )) ;;
            --test=*|--package=*|--lib|--bins|--doc|--no-fail-fast|-q|--quiet) ;;
            *) return 1 ;;
        esac
    done
    return 0
}
if [[ "$command" == test ]]; then
    parse_test_invocation "${test_args[@]}"
fi
case "$command" in
    build|test|clippy)
        FFX_RUST_DIR="$("$repo/tools/ffx-rust-source.sh" --write-config)"
        export FFX_RUST_DIR
        take_build_lock
        mem_wait "native $command"   # said here: a later wait would be hidden in the test's build log
        # Cargo locks the shared target only while it compiles; a test run then executes the built
        # files for minutes. Build and clippy hold the target throughout. Test holds it while the test
        # executables are compiled and copied out, then releases it while the private copies run (the
        # release 123 failures came from another checkout replacing binaries/rlibs mid-run).
        mkdir -p "$CARGO_TARGET_DIR"
        exec 8> "$CARGO_TARGET_DIR/.ffxu-target.lock"
        if ! flock -n 8; then
            printf 'native: waiting for the shared Cargo target (another checkout is building or testing)\n' >&2
            flock 8
        fi
        own_crates_newest
        ;;
esac
cd "$repo/native"
# Release plug-ins (windows, linux-portable) are shipped: no build machine's paths in their panic messages. Only paths
# that are the same for every checkout are mapped (the Cargo home, the main tree with its patched ffx-rust export),
# so the shared target's cache stays valid across worktrees. tools/package.sh's census fails on any left over.
remap="--remap-path-prefix=${CARGO_HOME:-$HOME/.cargo}=cargo --remap-path-prefix=$shared=ffxu"
case "$command" in
    build)
        before=""
        if [[ "$platform" == linux ]]; then before=$(native_before plugin-key); fi
        if [[ "$platform" == linux ]]; then
            "${cap[@]}" cargo build -j "${CARGO_BUILD_JOBS:-4}" --release -p ffx-unity-core
        elif [[ "$platform" == linux-portable ]]; then
            # Unity's LLVM 15 and glibc 2.35 sysroot (the IL2CPP toolchain; tools/unity.sh names the same payloads).
            sysroots=${UNITY_SYSROOT_CACHE:-${XDG_DATA_HOME:-$HOME/.local/share}/unity3d/cache/sysroots}
            # Globs, not `ls | head`: under pipefail an early-closing reader fails the script with SIGPIPE.
            found=("$sysroots"/llvm-linux-x64/15.0.6_*); llvm=${found[0]}
            found=("$sysroots"/linux-x86_64/2.35-*); gcc_base=${found[0]}
            sysroot=$gcc_base/x86_64-unity-linux-gnu/sysroot
            if [[ ! -x $llvm/bin/clang || ! -d $sysroot ]]; then
                printf 'native: Unity'"'"'s LLVM 15 and glibc 2.35 sysroot are not in %s (docs/dev-tools.md, "An IL2CPP player").\n' \
                    "$sysroots" >&2
                exit 1
            fi
            # Unity's ld.lld links against libxml2.so.2, which newer distributions renamed (tools/unity.sh does the same)
            compat="$repo/.scratch/portable-toolchain/lib"
            mkdir -p "$compat"
            libs=$(ldconfig -p)
            if ! grep -q 'libxml2\.so\.2 ' <<< "$libs"; then
                xml=$(awk '/libxml2\.so\.[0-9]+ .*x86-64/ {print $NF; exit}' <<< "$libs")
                [[ -n $xml ]] && ln -sfn "$xml" "$compat/libxml2.so.2"
            fi
            export LD_LIBRARY_PATH="$compat${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
            # The toolchain's own triple and GCC folder: crtbeginS.o and libgcc live beside the sysroot, not in it.
            flags="--target=x86_64-unity-linux-gnu --gcc-toolchain=$gcc_base --sysroot=$sysroot"
            export CC_x86_64_unknown_linux_gnu="$llvm/bin/clang" CFLAGS_x86_64_unknown_linux_gnu="$flags"
            export CARGO_TARGET_X86_64_UNKNOWN_LINUX_GNU_LINKER="$llvm/bin/clang"
            # pkg-config (alsa-sys, libudev-sys) must answer from the sysroot too: the host's answer adds
            # -L/usr/lib/x86_64-linux-gnu, and lld then takes the host's libm (atan2f@GLIBC_2.43) over the sysroot's.
            export PKG_CONFIG_SYSROOT_DIR=$sysroot PKG_CONFIG_ALLOW_CROSS=1
            export PKG_CONFIG_LIBDIR=$sysroot/usr/lib/pkgconfig:$sysroot/usr/lib64/pkgconfig:$sysroot/usr/share/pkgconfig
            link=""
            for f in $flags -fuse-ld=lld; do link+=" -C link-arg=$f"; done
            export CARGO_TARGET_X86_64_UNKNOWN_LINUX_GNU_RUSTFLAGS="${link# } $remap"
            "${cap[@]}" cargo build -j "${CARGO_BUILD_JOBS:-4}" --release -p ffx-unity-core --target x86_64-unknown-linux-gnu
            # The point of this build: refuse a library that still needs a newer glibc than the sysroot's.
            newest=$(objdump -T "$artifact" | { grep -v ' w ' || true; } | { grep -o 'GLIBC_[0-9.]*' || true; } | sort -uV | tail -1)
            [[ -n $newest ]] || { printf 'native: no GLIBC symbol versions in %s (objdump -T)\n' "$artifact" >&2; exit 1; }
            if [[ $(printf '%s\nGLIBC_2.35\n' "$newest" | sort -V | tail -1) != GLIBC_2.35 ]]; then
                printf 'native: %s needs %s (more than glibc 2.35)\n' "$artifact" "$newest" >&2
                exit 1
            fi
            printf 'native: portable plug-in needs at most %s\n' "$newest"
        else
            export PATH="$FFX_RUST_DIR/tools/shims:$PATH"
            eval "$("$FFX_RUST_DIR/tools/xwin-env.sh" "$target")"
            # Lane B574: link the C runtime statically. Without it the DLL imports VCRUNTIME140.dll, which Unity's
            # own player does not need, so a Windows PC without the VC++ redistributable could not load the plug-in.
            # Only this target's flags change (Linux builds and build scripts keep theirs).
            export CARGO_TARGET_X86_64_PC_WINDOWS_MSVC_RUSTFLAGS="${CARGO_TARGET_X86_64_PC_WINDOWS_MSVC_RUSTFLAGS:-} -C target-feature=+crt-static $remap"
            "${cap[@]}" cargo xwin build -j "${CARGO_BUILD_JOBS:-4}" --release -p ffx-unity-core --target "$target"
        fi
        # The Cargo target is shared by every worktree, so its plug-in is whichever checkout built last. Copy this
        # checkout's build out while the build lock is held; install-unity installs only that copy (2026-12-04: a lane
        # installed another lane's library and lost an x-left run).
        install -Dm755 -- "$artifact" "$own"
        git -C "$repo" rev-parse --short HEAD > "$own.rev"
        if [[ -n $before ]]; then native_prove prove-plugin --before="$before" --plugin "$own"; fi
        printf 'Built %s (this checkout'"'"'s copy: %s)\n' "$artifact" "$own"
        ;;
    test)
        skips="$(mktemp "${TMPDIR:-/tmp}/ffxu-native-skips.XXXXXX")"
        work=
        _native_test_cleanup() {
            rm -f -- "${skips:-}"
            if [[ -n "${work:-}" ]]; then
                rm -rf -- "$work"
            fi
            build_lock_exit
        }
        trap _native_test_cleanup EXIT
        export FFXU_TEST_SKIPS="$skips"
        status=0
        # What this run can prove: whole test programs, with the game (a game test without it returns early and passes).
        before="" proof=()
        if (( ! test_help && ! test_no_run )) && [[ $platform == linux && -n ${FFX_GAME_DIR:-} ]] && whole_targets; then
            before=$(native_before keys native)
        fi
        if (( test_help || test_no_run || test_doc_only )); then
            # Compile-only and documentation-only runs keep Cargo's own path (and lock) unchanged.
            "${cap_test[@]}" cargo test -j "${CARGO_BUILD_JOBS:-4}" --release "${pkg_args[@]}" "${test_args[@]}" || status=$?
            if (( test_doc_only && status == 0 && ! has_pkg )); then proof=(--doc); fi
        else
            work="$(mktemp -d "${TMPDIR:-/tmp}/ffxu-native-test.XXXXXX")"
            private="$work/bin"
            mkdir -p -- "$private"
            # Build the test executables with the shared target locked. --no-run goes before the
            # test binary's own `--` arguments, then the same build in JSON gives their exact paths.
            compile_args=()
            separated=0
            for arg in "${test_args[@]}"; do
                if [[ "$arg" == -- ]]; then
                    compile_args+=(--no-run)
                    separated=1
                fi
                compile_args+=("$arg")
            done
            (( separated )) || compile_args+=(--no-run)
            compile_status=0
            "${cap[@]}" cargo test -j "${CARGO_BUILD_JOBS:-4}" --release "${pkg_args[@]}" \
                "${compile_args[@]}" > "$work/build.log" 2>&1 || compile_status=$?
            # Cargo's --no-run prints an `Executable` line per target; a real test run prints
            # `Running` instead (test_runner.py writes those below). Keep the former out of the log,
            # and keep Cargo's build messages and compile errors on stderr like `cargo test`.
            python3 -I "$repo/native/test_runner.py" filter-log "$work/build.log" "  Executable " >&2
            if (( compile_status != 0 )); then
                status=$compile_status
            else
                json_args=()
                separated=0
                for ((i = 0; i < ${#test_args[@]}; i++)); do
                    arg=${test_args[i]}
                    if (( ! separated )); then
                        if [[ "$arg" == -- ]]; then
                            json_args+=(--no-run --message-format=json)
                            separated=1
                        elif [[ "$arg" == --message-format=* ]]; then
                            continue
                        elif [[ "$arg" == --message-format ]]; then
                            (( ++i ))
                            continue
                        fi
                    fi
                    json_args+=("$arg")
                done
                (( separated )) || json_args+=(--no-run --message-format=json)
                json_status=0
                "${cap[@]}" cargo test -j "${CARGO_BUILD_JOBS:-4}" --release "${pkg_args[@]}" \
                    "${json_args[@]}" > "$work/cargo.json" 2> "$work/cargo-json.err" || json_status=$?
                if (( json_status != 0 )); then
                    cat -- "$work/cargo-json.err" >&2
                    status=$json_status
                else
                    prepare_status=0
                    python3 -I "$repo/native/test_runner.py" prepare \
                        "$work/cargo.json" "$work/build.log" "$private" > "$work/manifest.json" || prepare_status=$?
                    if (( prepare_status != 0 )); then
                        status=$prepare_status
                    else
                        doc_wanted=0
                        doc_status=0
                        if (( ! test_target_selected && ! test_has_filter )) && python3 -I "$repo/native/test_runner.py" has-doctests "$work/manifest.json"; then
                            # No target selection means Cargo also runs library doctests when a
                            # selected package has a library target. Build and run those while the
                            # target lock is still held, and replay their output after unit tests.
                            doc_wanted=1
                            doc_args=()
                            separated=0
                            for arg in "${test_args[@]}"; do
                                if [[ "$arg" == -- ]]; then
                                    doc_args+=(--doc)
                                    separated=1
                                fi
                                doc_args+=("$arg")
                            done
                            (( separated )) || doc_args+=(--doc)
                            "${cap_test[@]}" cargo test -j "${CARGO_BUILD_JOBS:-4}" --release \
                                "${pkg_args[@]}" "${doc_args[@]}" > "$work/doc.log" 2>&1 || doc_status=$?
                            if (( doc_status == 0 && ! has_pkg )); then proof+=(--doc); fi
                        fi
                        # Compiling is done: another checkout may use the shared target while the copies run.
                        flock -u 8
                        exec 8>&-
                        export FFXU_NATIVE_NO_FAIL_FAST="$test_no_fail_fast"
                        export FFXU_NATIVE_QUIET="$test_quiet"
                        export FFXU_NATIVE_FAILURES="$work/failed-targets"
                        : > "$FFXU_NATIVE_FAILURES"
                        "${cap_test[@]}" python3 -I "$repo/native/test_runner.py" run \
                            "$work/manifest.json" -- "${libtest_args[@]}" || status=$?
                        # A runner that was itself ended (a signal, out of memory) or failed without naming a program
                        # proves nothing: the programs after that point never ran.
                        if (( status == 0 )) || { (( status < 128 )) && [[ -s $work/failed-targets ]]; }; then
                            proof+=(--manifest "$work/manifest.json" --failures "$work/failed-targets")
                            if (( ! test_no_fail_fast )); then proof+=(--fail-fast); fi
                        fi
                        unset FFXU_NATIVE_NO_FAIL_FAST FFXU_NATIVE_QUIET FFXU_NATIVE_FAILURES
                        if (( doc_wanted )) && (( status == 0 || test_no_fail_fast )); then
                            # One Cargo test run prints `Finished` once, before the unit tests; the
                            # doctest phase has no second one.
                            python3 -I "$repo/native/test_runner.py" filter-log "$work/doc.log" "    Finished "
                            if (( doc_status != 0 )); then
                                # in words too: a failed program keeps its exit status, which would hide this
                                printf 'error: the doc tests failed (exit %s)\n' "$doc_status" >&2
                            fi
                            if (( status == 0 )); then
                                status=$doc_status
                            fi
                        fi
                        if (( test_no_fail_fast )) && [[ -s "$work/failed-targets" ]]; then
                            python3 -I "$repo/native/test_runner.py" summarize "$work/failed-targets"
                        fi
                    fi
                fi
            fi
        fi
        skipped="$(grep . "$skips" 2>/dev/null | sort -u | grep -c . || true)"
        if [[ "$skipped" -gt 0 ]]; then
            grep . "$skips" | sort -u | sed 's/^/  skipped (no game): /'
            printf 'native test: %s game-gated tests skipped: no game folder\n' "$skipped"
        elif [[ -n "${FFX_GAME_DIR:-}" ]]; then
            printf 'native test: 0 game-gated tests skipped (game folder present)\n'
        else
            printf 'native test: 0 game-gated tests skipped: no game folder\n'
        fi
        rm -f -- "$skips"
        if [[ -n $before && $skipped == 0 && ${#proof[@]} -gt 0 ]]; then native_prove prove-native --before="$before" "${proof[@]}"; fi
        exit "$status"
        ;;
    clippy)
        before=$(native_before keys native clippy)
        "${cap[@]}" cargo clippy -j "${CARGO_BUILD_JOBS:-4}" "${default_pkg_args[@]}" --all-targets -- -D warnings
        if [[ -n $before ]]; then native_prove prove-native --before="$before" --clippy; fi
        ;;
    install-unity)
        if [[ ! -f "$own" ]]; then
            printf 'No plug-in built in this checkout (%s): run tools/native.sh build %s first.\n' "$own" "$platform" >&2
            exit 1
        fi
        dest="$repo/unity/FFXUnity/Assets/FFXU/Plugins/$unity_os/x86_64"
        install -Dm755 -- "$own" "$dest/$plugin"
        printf 'Installed %s, built at %s\n' "$dest/$plugin" "$(cat "$own.rev" 2>/dev/null || echo '?')"
        ;;
    *) printf 'Usage: tools/native.sh {build [linux|linux-portable|windows]|test [linux [cargo test args]]|clippy|install-unity [linux|linux-portable|windows]}\n' >&2; exit 2 ;;
esac
