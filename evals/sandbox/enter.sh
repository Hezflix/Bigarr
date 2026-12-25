#!/usr/bin/env bash
# Runs a command in a throwaway copy of the machine: own mounts, own processes, a home that holds only the toolchain.
#   enter.sh <run dir> <template dir> <overlay|direct> <command...>
# overlay: the template is read-only below the run's own layer. direct: the template itself is written (prepare).
# What the agent cannot reach from inside: other checkouts, past sessions and memory, ssh keys, the real gh and its token,
# Docker, and every process outside (a stray pkill only hits the run's own processes).
set -euo pipefail
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
run=$1 template=$2 mode=$3
shift 3
real_gh=$(command -v gh || true)
real_ssh=$(command -v ssh || true)
export HERE=$here RUN=$run TEMPLATE=$template MODE=$mode REAL_GH=$real_gh REAL_SSH=$real_ssh
mkdir -p "$run"/{home,upper,work,tmp}
exec unshare --user --map-current-user --mount --keep-caps --pid --fork --kill-child --mount-proc \
  bash "$here/mounts.sh" "$@"
