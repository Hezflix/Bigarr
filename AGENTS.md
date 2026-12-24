# Contributing to Bigarr

A .NET 10 API with a React front end (`web/`, bun), one SQLite database. CI (`.github/workflows/ci.yml`) checks the
format, the build, lint, generated API types, migrations, branch name, pull request title and history. Run it locally:

```bash
(cd web && bun install --frozen-lockfile && bun run lint && bun run build && bun run test)
dotnet format --verify-no-changes && dotnet build -c Release
(cd web && bun run gen:api) && git diff --exit-code -- web/src/api/generated
dotnet test -c Release --no-build
```

Several agents often share one small machine. Prefix each heavy command above with `scripts/heavy.sh`: it runs them one at
a time across every worktree. Waiting for a turn counts towards a command's time limit, so run it in the background. Never
use it for a server; to try the app by hand, start the build you already have:

```bash
scripts/heavy.sh dotnet build -c Release && dotnet run --project src/Bigarr.Api -c Release --no-build
```
