#!/usr/bin/env bash
# Runs one heavy command (dotnet, the front build, docker build) at a time per machine, whichever worktree it comes from:
#   scripts/heavy.sh dotnet build -c Release
# Several builds at once do not share a small machine, they stall it: each takes every core and gigabytes of memory.
set -euo pipefail

if (($# == 0)); then
  echo "usage: scripts/heavy.sh <command> [arguments]" >&2
  exit 2
fi

# A command that already runs inside the queue must not wait for itself.
if [[ -n "${BIGARR_HEAVY:-}" ]]; then
  exec "$@"
fi
export BIGARR_HEAVY=1

# macOS has no flock: run right away there.
if ! command -v flock >/dev/null; then
  exec "$@"
fi

lock="${BIGARR_HEAVY_LOCK:-${XDG_CACHE_HOME:-$HOME/.cache}/bigarr/heavy.lock}"
mkdir -p "$(dirname "$lock")"
if ! flock -n "$lock" true; then
  echo "heavy.sh: another heavy command is running on this machine, waiting for it to finish" >&2
fi

# -o keeps the lock out of the command's children: a build server dotnet leaves behind would hold it for 10 minutes.
exec flock -o "$lock" "$@"
