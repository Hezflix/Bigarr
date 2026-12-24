#!/usr/bin/env bash
# Runs one shard of the .NET tests, already built in Release: test-shard.sh <shard> <total>, the first shard being 1.
# The classes are listed from the built assemblies and dealt out in turn, so a new one is in exactly one shard without
# being declared anywhere. They are taken by short name: by full name the slow folders fell on the same shard.
set -euo pipefail

shard=${1:?shard} total=${2:?total}
((shard >= 1 && shard <= total)) || { echo "::error::shard $shard of $total"; exit 1; }

list=$(mktemp)
status=0
for project in Bigarr.Api.Tests Bigarr.Parsing.Tests; do
  dll="tests/$project/bin/Release/net10.0/$project.dll"
  dotnet vstest "$dll" --ListFullyQualifiedTests "--ListTestsTargetPath:$list" > /dev/null

  # Namespace.Class.Method, without the arguments of a theory, gives Namespace.Class.
  mapfile -t classes < <(tr -d '\r' < "$list" | sed -e 's/(.*//' -e 's/\.[^.]*$//' | grep . |
    awk -F. '{ print $NF, $0 }' | LC_ALL=C sort -u | cut -d" " -f2)
  if ((${#classes[@]} == 0)); then
    echo "::error::$project lists no tests"
    exit 1
  fi

  filter=
  count=0
  for ((i = shard - 1; i < ${#classes[@]}; i += total)); do
    filter+="${filter:+|}FullyQualifiedName~${classes[i]}."
    count=$((count + 1))
  done
  echo "$project: $count of ${#classes[@]} classes"
  ((count > 0)) || continue

  dotnet test "tests/$project" -c Release --no-build --filter "$filter" \
    --logger "trx;LogFileName=$project-$shard.trx" --results-directory TestResults \
    -- RunConfiguration.TreatNoTestsAsError=true || status=1
done
exit "$status"
