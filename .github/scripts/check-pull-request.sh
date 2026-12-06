#!/usr/bin/env bash
# The rules of a pull request that the build cannot see. Run by .github/workflows/pull-request.yml; locally:
#   BRANCH=$(git branch --show-current) TITLE="fix(x): ..." BASE=origin/main HEAD=HEAD .github/scripts/check-pull-request.sh
set -uo pipefail

: "${BRANCH:?}" "${TITLE:?}" "${BASE:?}" "${HEAD:?}"
failed=0
fail() {
  echo "::error::$1"
  failed=1
}

# The squash merge makes the title the commit subject on main, and the subjects choose the next version
# (.github/scripts/next-version.sh): feat bumps the minor, ! marks a breaking change, anything else the patch.
if [[ ! "$BRANCH" =~ ^(feat|fix|chore)/[a-z0-9._-]+$ ]]; then
  fail "Branch '$BRANCH': name it feat/..., fix/... or chore/... (lower case)."
fi

if [[ ! "$TITLE" =~ ^(feat|fix|chore|refactor|docs|test|perf)(\([a-z0-9-]+\))?!?:\ [^[:space:]] ]]; then
  fail "Title '$TITLE': one conventional sentence, e.g. 'fix(import): keep the file when the save fails'."
elif [[ "$TITLE" == *. ]]; then
  fail "Title '$TITLE': no final period."
fi

base=$(git merge-base "$BASE" "$HEAD")

if merges=$(git rev-list --merges "$base..$HEAD") && [[ -n "$merges" ]]; then
  fail "The branch has merge commits ($(git rev-parse --short $merges | tr "\n" " ")): rebase onto main instead of merging it."
fi

# Two migrations conflict on the model snapshot: one per pull request.
migrations=$(git diff --diff-filter=A --name-only "$base" "$HEAD" -- 'src/Bigarr.Api/Infrastructure/Persistence/Migrations/*.cs' |
  grep -v -e '\.Designer\.cs$' -e 'ModelSnapshot\.cs$')
count=$(grep -c . <<<"$migrations")
if ((count > 1)); then
  fail "$count migrations added: keep one. Remove them, then run dotnet ef migrations add <Name> once (see ModelSnapshotTests)."
fi

exit "$failed"
