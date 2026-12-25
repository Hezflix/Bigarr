#!/usr/bin/env bash
# Formats the C# files this branch changes, in about 30 s: whitespace and the order of the usings. That is what
# `dotnet format` adds to the build, which already fails on style and analyzer warnings. CI still runs the whole command.
#   scripts/format.sh           fix the files
#   scripts/format.sh --check   only say what is wrong
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")/.."
if ! command -v dotnet >/dev/null; then
  export DOTNET_ROOT=${DOTNET_ROOT:-$HOME/.dotnet} PATH=${DOTNET_ROOT:-$HOME/.dotnet}:$PATH
fi

options=()
case ${1:-} in
  '') ;;
  --check) options=(--verify-no-changes) ;;
  *)
    sed -n '2,5s/^# \{0,1\}//p' "${BASH_SOURCE[0]}"
    exit 2
    ;;
esac

# Committed on the branch, changed since, or new.
mapfile -t files < <({
  git diff --name-only --diff-filter=d "$(git merge-base origin/main HEAD)" -- '*.cs'
  git ls-files --others --exclude-standard -- '*.cs'
} | sort -u)
if ((${#files[@]} == 0)); then
  echo "no C# file changed"
  exit 0
fi

failed=0
dotnet format whitespace --folder . "${options[@]}" --include "${files[@]}" || failed=1
dotnet format style --diagnostics IMPORTS "${options[@]}" --include "${files[@]}" || failed=1
if ((failed == 0)); then echo "${#files[@]} C# file(s) formatted"; fi
exit "$failed"
