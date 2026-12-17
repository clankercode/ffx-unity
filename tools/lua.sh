#!/usr/bin/env bash
# B530 lua-eval: run a throwaway Lua script in a running (hidden, dev) player, one command.
#   tools/lua.sh [--host local-box|test-box] [--run DIR] [--budget MS] [--timeout MS] [--session NAME] 'code'
#   tools/lua.sh -f probe.lua [...]
#   cat probe.lua | tools/lua.sh [...]
#   tools/lua.sh start [--host H] [--idle SEC] [--devsave N] [-- args...]   start a session player
#   tools/lua.sh stop                                                      stop it (quit request, then its recorded PID)
#   tools/lua.sh once [--host H] [--idle SEC] [--devsave N] 'code'           boot, eval, quit
# Prints one JSON object; exit 0 iff ok. Without start/once it evals against the session player
# started earlier (recorded in .scratch/lua-eval/client-session.json) or --run DIR.
# Players only via tools/test-box.sh (not published); the channel is the run folder's lua-eval/ pair (mode 0600),
# reached locally on local-box or over ssh on test-box. No secrets, no paths leave the run folder.
set -euo pipefail
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
exec python3 -I "$root/tools/lua_eval.py" "$@"
