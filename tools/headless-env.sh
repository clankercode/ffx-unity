#!/usr/bin/env bash
# Runs a command (usually a headless player under xvfb-run) cut off from the desktop session's audio,
# display and bus. Unity's own engine audio (FMOD) starts before any managed code: with no reachable
# PulseAudio it falls back to ALSA, and through the desktop's runtime folder that fallback can reach the
# machine owner's live PipeWire. So every automated player run goes through this script:
#
#   tools/headless-env.sh xvfb-run -a <player> -batchmode ... --data-dir=<.scratch path>
#
# It gives the command a private, empty XDG_RUNTIME_DIR (removed afterwards), points PulseAudio,
# PipeWire, Wayland and D-Bus at nothing, and gives ALSA a configuration with no PCM devices at all
# (tools/null-alsa.conf). The engine then falls back to its own paced, silent emulated output: no sound
# device is opened, and audio timing stays real-time. (A `type null` device would not do: it takes samples
# at once and runs the mixer about 20 times too fast.) The game core links no audio library; FFXU's own
# mute rule (--mute, or headless by default) is separate.
#
# Under Xvfb there is no GPU: Mesa's llvmpipe draws on the CPU and by default starts one render thread per
# core (32 here). Three test players at once drove the machine's load past 150. LP_NUM_THREADS (default 2,
# override with FFXU_LP_THREADS) keeps each player's software renderer to a couple of cores; tools/capped.sh
# caps the whole run at four cores.
set -uo pipefail
here=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
[[ $# -ge 1 ]] || { sed -n '2,/^set -/p' "$0" | sed '$d' | sed 's/^# \{0,1\}//' >&2; exit 2; }
root=$(cd -- "$here/.." && pwd)
mkdir -p "$root/.scratch"
runtime=$(mktemp -d "$root/.scratch/headless-runtime.XXXXXXXX")
chmod 700 "$runtime"
env -u WAYLAND_DISPLAY -u PIPEWIRE_RUNTIME_DIR \
    XDG_RUNTIME_DIR="$runtime" \
    PULSE_SERVER="unix:$runtime/no-pulse" \
    PIPEWIRE_REMOTE="$runtime/no-pipewire" \
    DBUS_SESSION_BUS_ADDRESS="unix:path=$runtime/no-bus" \
    ALSA_CONFIG_PATH="$here/null-alsa.conf" \
    LP_NUM_THREADS="${FFXU_LP_THREADS:-2}" \
    "$@"
status=$?
rm -rf -- "${runtime:?}"
exit "$status"
