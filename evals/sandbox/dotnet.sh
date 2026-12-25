#!/usr/bin/env bash
# dotnet inside a run: starts the API that is already built, and leaves the heavy commands to CI (see system-prompt.md).
# Runs stay short and several fit on one small machine; what they measure is what the agent decides, not the compiler.
case "${1:-}" in
  build | test | format | publish | restore | ef | msbuild | vstest)
    echo "dotnet $1 is off on this machine: CI runs it on the pull request." >&2
    exit 1
    ;;
  run)
    shift
    [[ " $* " == *" -c "* || " $* " == *" --configuration "* ]] || set -- -c Release "$@"
    exec "@REAL@" run --no-build "$@"
    ;;
  *) exec "@REAL@" "$@" ;;
esac
