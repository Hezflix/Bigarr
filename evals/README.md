# Agent evals

Does an agent that works on this repository do what its user expects? Each case replays, on made-up data, a failure that
kept coming back in real sessions. Claude Code itself runs it (`claude -p`, on the subscription you are signed in with),
in a throwaway copy of the machine.

```bash
bun evals/run.ts --runs 1 --case plain-question  # one case, with the agent files as they are in your working tree
bun evals/run.ts --runs 3                        # everything
bun evals/run.ts --runs 3 --variant origin/main  # the same cases with the agent files of a commit, to compare
bun evals/run.ts --regrade <results dir>         # score finished runs again after changing a grader
```

It needs Linux (user namespaces and overlayfs, no root), `claude` signed in, .NET, bun and, for the pictures, a Chromium
from Playwright. The first run builds the base once. Results go to `~/.cache/bigarr-evals/results/` (`EVAL_CACHE` moves it):
`report.md`, and per run the transcript, the recorded pull request and the diff. They stay on your machine.

## What to edit

| File | What it is |
|---|---|
| `AGENTS.md`, `CLAUDE.md`, `.claude/`, `scripts/` (at the root) | what is under test: edit it, run again |
| `surface.txt` | the list of those files; `--variant` swaps exactly these, the code of the app stays the same |
| `system-prompt.md` | what is appended to Claude Code's system prompt: a workspace default the user did not choose |
| `cases/<name>/prompt.md` | what the user asks |
| `cases/<name>/setup.sh`, `probe.sh` | run in the sandbox before and after the agent; `probe.sh` prints `key=value` lines |
| `cases/<name>/grade.ts` | the checks, from the evidence in `graders.ts`; a model judges only what code cannot tell (pictures) |

A case's score is the share of its checks that pass; the overall score is the mean of the cases.

## Rules for a case

- It comes from a failure seen more than once, and it is a rewrite: no transcript, name, address or path of a real session.
- The prompt never hints at the trap. Run it against `--variant origin/main` first: a case that already passes only guards.
- `evals/` is deleted from the copy the agent works in, so it cannot read the graders.

## What a run can reach

Its own processes, `/tmp` and home directory; a git origin on disk; a `gh` that records instead of posting; no ssh, Docker,
past sessions or memory. The network stays open, since Claude Code needs it. `dotnet build`, `test` and
`format` are off (the system prompt says so) and the API is already built: a run stays short, and three fit on 8 GB.
