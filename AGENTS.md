# Contributing to Bigarr

A .NET 10 API with a React front end (`web/`, bun), one SQLite database. CI (`.github/workflows/ci.yml`) checks the
format, the build, lint, generated API types, migrations, branch name, pull request title and history. Run it locally:

```bash
(cd web && bun install --frozen-lockfile && bun run lint && bun run build && bun run test)
dotnet format --verify-no-changes && dotnet build -c Release
(cd web && bun run gen:api) && git diff --exit-code -- web/src/api/generated
dotnet test -c Release --no-build
```

## See the change in the app

`bun scripts/app.ts` runs this checkout's app: `start` builds it and fills a library (Discover included, no TMDB key
needed), `shot /wanted --hover '<css>'` takes a desktop and a phone picture, `stop` ends this app only.

## What the user expects without asking

- **Both sides.** Films and series are twins, often in two files. A request that names one side means both: open the
  twin and make the same change there in the same pull request, or say in it why it does not apply.
- **Only the change.** A page that moves or a setting that is renamed leaves no redirect, alias or remap behind.
- **Their language.** Answer in the language the user wrote in, over any default. Code and pull requests are in English.
- **A pull request.** Finished work is committed, pushed and opened as a ready pull request, without asking first. Its body
  follows `.github/pull_request_template.md`; a change to the UI shows its pictures (`gh pr create --attach '<file>#<alt>'`).
