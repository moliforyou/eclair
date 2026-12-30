# eclair

`./eclair --help` lists every command. `./eclair env up` starts Postgres + Redis. `./eclair run` builds `ChessPlatform.Runner`, which hosts WebApi **and** BackgroundWorkers, starts it in the background with its log in `.eclair/runner.log`, and returns once it serves :5000. `./eclair env doctor` names whatever is missing and the command that fixes it, and `./eclair db reset` deletes every game. Running WebApi alone gives no matchmaking or computer opponent.

Active work: the Bolero/CLI migration. Read `docs/design/bolero-migration.md` before starting any part of it. Use [GitHub Issues](https://github.com/moliforyou/eclair/issues?q=is%3Aissue%20is%3Aopen%20label%3Aready-for-agent) for current status and blockers. The historical plan at `docs/design/bolero-migration-plan.md` maps phases to issues and records decisions and measurements.

The Bolero client serves the landing page. Browser gameplay starts in P10; until then, use `./eclair game`, `tests/WebApi.Tests`, or the HTTP API on :5000.

Hooks in `.claude/hooks` format F# after each edit, check layer rules on `.fsproj` edits, and run the build, backend unit tests and `./eclair analyze` before you finish. Don't run those yourself; fix what the hooks report.

## Rules

- Warnings are errors, including NuGet audit (NU1903) and the opt-in warnings listed in `Directory.Build.props`. A newly published advisory can break `main` overnight; fix it by bumping the package, not by suppressing the warning.
- Don't silence a warning or analyzer finding with `#nowarn` or an ignore comment unless the owner agrees. Fix the code.
- Package versions live only in `Directory.Packages.props`. Project files name packages without a version.
- Commit every `packages.lock.json` that a restore changes. CI restores in locked mode and fails on drift.
- Domain stays pure: no `mutable` and nothing that throws (`failwith`, `raise`, `invalidArg`...). The repo's own analyzer in `tools/analyzers` enforces this as ECLAIR-001 and ECLAIR-002. Use recursion or a fold, and return `Result` or `Option`.
- Analyzer packages must match the FSharp.Analyzers.SDK of the `fsharp-analyzers` tool in `.config/dotnet-tools.json`. Bump the tool and the packages together.
- A brief that hands work to another agent names every shared check the change could slow or break, with its current number. `./eclair test --unit` runs in the Stop hook of every session, so give its wall time on main as a limit whenever the work adds tests.
- When CI fails on something that depends on the machine (SDK or tool versions, preinstalled software, caches), make the log show the difference from a local run before you push a fix. If it doesn't, the same push adds a step that prints it. Call the cause inferred until the log confirms it.

## Gotchas

- `tests/Infra.Tests` needs Docker running (Testcontainers); the hooks skip it.

## Agent skills

### Issue tracker

Issues are tracked in GitHub Issues for `moliforyou/eclair`. See `docs/agents/issue-tracker.md`.

### Triage labels

This repo uses the default triage labels. See `docs/agents/triage-labels.md`.

### Domain docs

This repo uses a single-context layout. See `docs/agents/domain.md`.

### Verification

Use the project-local `verify-eclair` skill in `.claude/skills/verify-eclair/SKILL.md` to verify gameplay and UI changes through `./eclair`. Its feature map is `.claude/skills/verify-eclair/features/`. Screenshot baselines live in `tests/baselines/`; `./eclair test --e2e` checks every journey and baseline and writes mismatch images to `.eclair/diffs/`. CI runs the same check in the `e2e` job and uploads diffs on failure.
