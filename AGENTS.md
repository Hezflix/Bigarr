# Contributing to Bigarr

A .NET 10 API with a React front end (`web/`, bun), one SQLite database. CI (`.github/workflows/ci.yml`) checks the
format, the build, lint, generated API types, migrations, branch name, pull request title and history. Run it locally:

```bash
(cd web && bun install --frozen-lockfile && bun run lint && bun run build && bun run test)
scripts/format.sh && dotnet build -c Release  # formats the C# files you changed; CI checks them all
(cd web && bun run gen:api) && git diff --exit-code -- web/src/api/generated
dotnet test -c Release --no-build
```
