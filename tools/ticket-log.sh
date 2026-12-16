#!/usr/bin/env bash
# Ticket log: keep every lane's written text (prompts, review prompts, reports, reviews, state, notes, scripts)
# in a local git repo outside this project, so it survives .scratch clean-ups and can be read back later (e.g.
# when the same bug class turns up in an FFX-2 port). Owner request 2026-12-16.
#
#   tools/ticket-log.sh sync [lane ...]   copy .scratch/landed/<lane>/ text (all lanes if none named), commit
#   tools/ticket-log.sh index             rewrite INDEX.md only
#
# The log is local and never pushed: reports may quote game text. Pictures, clips and logs stay in
# .scratch/landed/. Files already in the log are updated when the lane's copy changed.
set -euo pipefail
here=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
main=$(cd -- "$(git -C "$here" rev-parse --path-format=absolute --git-common-dir)/.." && pwd)
log=${FFXU_TICKET_LOG:-$(dirname -- "$main")/ffxu-ticket-log}
landed=$main/.scratch/landed
briefs=$main/docs/lanes/briefs

init_log() {
    [[ -d $log/.git ]] && return 0
    mkdir -p -- "$log/lanes"
    git -C "$log" init --quiet
    cat >"$log/README.md" <<'EOF'
# FFXU ticket log

Every lane's written record, copied from the ffx-unity main tree's `.scratch/landed/<lane>/` by
`tools/ticket-log.sh` (run by `tools/wt.sh rm`). Local only: never push it, since reports can quote game text.

- `INDEX.md`: one line per lane: B-number, lane, brief title, which files it has.
- `lanes/<lane>/`: PROMPT.md (what the lane was told), REVIEW-PROMPT.md, REPORT.md, REVIEW.md, STATE.md,
  notes and the lane's own scripts. Logs, pictures and clips are not copied.
- `common/`: shared prompt parts and lead prompts.
- The briefs themselves are in the ffx-unity repo, `docs/lanes/briefs/`.
EOF
}

# text only: markdown, scripts and small notes; no logs, Library, pictures, clips or big dumps
copy_lane() {
    local lane=$1 src=$landed/$1
    [[ -d $src ]] || { printf 'ticket-log: no %s\n' "$src" >&2; return 0; }
    rsync -a --prune-empty-dirs --max-size=256k \
        --chmod=Du+w,Fu+w --exclude='logs/' --exclude='Library/' --exclude='*.log' --exclude='player-log-tail.txt' \
        --include='*/' --include='*.md' --include='*.sh' --include='*.py' --include='*.lua' \
        --include='*.diff' --include='*.patch' --include='*.txt' --exclude='*' \
        -- "$src/" "$log/lanes/$lane/"
    # .txt files over 64k are run output, not notes
    find "$log/lanes/$lane" -type f -name '*.txt' -size +64k -delete
}

brief_for() {  # prints the brief file for a lane name, if any (B450-exe-icon.md for exe-icon)
    local f
    f=$(ls -- "$briefs"/B*-"$1".md 2>/dev/null | sort -V | tail -1) || true
    printf '%s' "$f"
}

write_index() {
    local tmp=$log/INDEX.md.tmp lane d b title files
    {
        printf '# Ticket log index\n\nLane, B-number and brief title, then the files kept. Newest lanes are not sorted first;\n'
        printf 'search with `grep -ri <words> lanes/`.\n\n'
        for d in "$log"/lanes/*/; do
            lane=$(basename -- "$d")
            b=$(brief_for "$lane")
            if [[ -n $b ]]; then
                title=$(head -1 -- "$b" | sed 's/^# *//')
            else
                title=$(head -1 -- "$d/PROMPT.md" 2>/dev/null | sed 's/^# *//') || true
                [[ -n $title ]] || title="$lane (no brief found)"
            fi
            files=$(cd -- "$d" && ls -- PROMPT.md REVIEW-PROMPT.md REPORT.md REVIEW.md STATE.md BRIEF.md 2>/dev/null | tr "\n" " ") || true
            printf -- '- `%s` %s. %s\n' "$lane" "$title" "${files:-(notes only)}"
        done
    } >"$tmp"
    mv -- "$tmp" "$log/INDEX.md"
}

commit_log() {
    git -C "$log" add -A
    if git -C "$log" diff --cached --quiet; then printf 'ticket-log: nothing new\n'; return 0; fi
    git -C "$log" -c user.name=ffxu-lead -c user.email=ffxu-lead@localhost commit --quiet -m "$1"
    printf 'ticket-log: %s (%s)\n' "$1" "$(git -C "$log" rev-parse --short HEAD)"
}

case ${1:-} in
    sync)
        shift; init_log
        mkdir -p -- "$log/common"
        [[ -f $main/.scratch/lane-prompts/common.md ]] && cp -- "$main/.scratch/lane-prompts/common.md" "$log/common/"
        [[ -f $main/.scratch/cron-progress-build-prompt.txt ]] && cp -- "$main/.scratch/cron-progress-build-prompt.txt" "$log/common/"
        if [[ $# -eq 0 ]]; then
            for d in "$landed"/*/; do copy_lane "$(basename -- "$d")"; done
            msg="sync all lanes"
        else
            for l in "$@"; do copy_lane "$l"; done
            msg="lanes: $*"
        fi
        write_index
        commit_log "$msg"
        ;;
    index) init_log; write_index; commit_log "index" ;;
    *) sed -n '2,10p' "$0" | sed 's/^# \{0,1\}//' >&2; exit 2 ;;
esac
