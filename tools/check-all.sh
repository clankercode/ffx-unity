#!/usr/bin/env bash
set -euo pipefail
cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.."
tools/unity.sh quickbuild
tools/unity.sh check
tools/unity.sh test
python3 -I tools/check-privacy.py
