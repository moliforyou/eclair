# Contributing to eclair

Thanks for helping. This guide covers setup, the CLI, layer rules, hooks, tests and pull request review.

## Setup

Prerequisites are Git, Docker with Compose v2, the .NET SDK named in `global.json` (10.0.300), and Bash on Windows through WSL or Git Bash.

```bash
./eclair setup
./eclair env up
./eclair run
```

`./eclair setup` runs `dotnet tool restore` and sets `core.hooksPath` to `.githooks`. The pre-commit hook runs `./eclair lint`.

Useful checks:

```bash
./eclair format --check
./eclair lint
./eclair layers
./eclair analyze
./eclair test --unit
```

## CLI commands

Run `./eclair --help` or `./eclair <command> --help`. The main commands are:

- `./eclair setup` restores tools and installs hooks.
- `./eclair env up | down | doctor` manages Postgres, Redis and Runner checks.
- `./eclair run` builds and starts the Runner on `:5000`.
- `./eclair build`, `./eclair test`, `./eclair format`, `./eclair lint`, `./eclair analyze` and `./eclair layers` are the build and check commands.
- `./eclair test --unit` runs every suite except `Infra.Tests`.
- `./eclair test --infra` runs `Infra.Tests`, which needs Docker for Testcontainers.
- `./eclair test --e2e` runs every browser journey and screenshot comparison.
- `./eclair db reset` deletes every game.
- `./eclair game new|move|show|watch` drives games through the API and SignalR.
- `./eclair verify install|drive|screenshot|diff` drives headless Chromium and manages screenshot baselines.

Every command accepts `--json` when a single summary line is useful.

## Layer rules

`./eclair layers` checks project references and packages against the table in `tools/eclair/LayerRules.fs`.

| Layer | May reference | Packages |
|---|---|---|
| Domain | Nothing | None |
| Application | Domain | None |
| Contracts | Domain | Only `FSharp.SystemTextJson` |
| Infrastructure | Domain, Application | Any |
| WebApi | Domain, Application, Infrastructure, Contracts, Client | Any |
| BackgroundWorkers | Domain, Application, Infrastructure | Any |
| Runner | WebApi, BackgroundWorkers | Any |
| Client | Domain, Contracts | Any |
| Eclair | Nothing | Any |
| DomainAnalyzers | Nothing | Any |

Domain is pure. It has no `mutable` values and throws nothing. The ECLAIR-001 and ECLAIR-002 analyzers enforce this. Change the layer table only for a deliberate design change.

## Rules

- Warnings are errors, including NuGet audit findings. Fix the cause; do not add `#nowarn` or ignore comments without owner agreement.
- Package versions live only in `Directory.Packages.props`. Project files name packages without a version.
- Commit every `packages.lock.json` that a restore changes. CI restores in locked mode.
- Keep `docs/design/bolero-migration.md` as the migration design record.
- Update `tests/baselines/` only with `./eclair verify screenshot <state>` and include the changed images in the pull request. Never weaken a journey to make a baseline match.
- Analyzer packages must match the FSharp.Analyzers.SDK version of the `fsharp-analyzers` tool in `.config/dotnet-tools.json`.

## Hooks

`.githooks/pre-commit` runs `./eclair lint`.

The Claude hooks in `.claude/settings.json` format F# after edits and run checks before the session stops. Fix the reported errors instead of bypassing the hooks.

## Tests

- `./eclair test --unit` runs all fast suites. Keep it passing and watch its wall time when you add tests.
- `./eclair test --infra` uses Testcontainers and needs Docker.
- `./eclair test --e2e` needs `./eclair env up`, `./eclair run` and `./eclair verify install`. It runs the browser journeys first, then the screenshot diffs, and stops if a stage fails.
- `./eclair verify drive <journey>` runs one journey against the running app. Use the `verify-eclair` skill in `.claude/skills/verify-eclair/SKILL.md` for feature recipes and evidence standards.

CI runs the formatting, layer, build, analyzer and unit/infra checks in the `backend` job. The `e2e` job starts dependencies, installs Chromium, starts the Runner, runs `./eclair test --e2e` and uploads `.eclair/diffs/*.png` when it fails. The owner makes the `e2e` check required in branch protection.

## Pull requests

- Keep a pull request focused on one change and link the issue it closes.
- Run `./eclair format --check`, `./eclair lint`, `./eclair analyze` and `./eclair test --unit` before you push.
- Run affected browser journeys or `./eclair test --e2e` when you change the client, CSS, game flow or the verification harness.
- Include evidence in the description: commands run, results and timings for performance-sensitive changes.
- Screenshot and baseline changes need owner review, along with design and migration changes.
- Do not merge with failing checks or warnings. Address review comments before merging.

## Code of conduct

All participation follows [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md).

## License

By contributing, you agree that your contributions are licensed under the [MIT License](LICENSE).
