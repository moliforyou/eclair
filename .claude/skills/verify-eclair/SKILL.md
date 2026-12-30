---
name: verify-eclair
description: Verify eclair gameplay in headless Chromium through the eclair CLI. Use when you change the Bolero client, matchmaking, board interactions, moves, game over, or visual states.
---

# Verify eclair

Drive the running Bolero client through `./eclair` commands and return command output as evidence. Do not write ad hoc browser scripts.

## Launch

Run every command from the repository root. Prerequisites are Git, Docker, and the .NET SDK named in `global.json` on `PATH`. If the checkout has a local `.dotnet` directory, put it first on `PATH` before invoking `./eclair`. If a prepared sandbox provides `.local/browser-deps/env.sh`, source it and set `PLAYWRIGHT_BROWSERS_PATH="$PWD/.local/verify-install-cache"` so Chromium can launch.

1. Run `./eclair env doctor` to check Docker, Postgres, Redis, port 5000 and the Runner build.
2. If Postgres or Redis is not running and Docker is available, run `./eclair env up`.
3. Run `./eclair verify install` once per machine to install the Playwright Chromium build.
4. Run `./eclair run`. It builds `ChessPlatform.Runner`, starts it in the background and exits 0 when the app answers on `http://localhost:5000`. Its pid is in `.eclair/runner.pid` and its log is `.eclair/runner.log`.

The app is ready when `./eclair run` exits 0 and `./eclair verify drive landing` exits 0. A healthy port alone is not enough; the landing board must render without page errors.

In a prepared sandbox where Docker is missing but Postgres and Redis are already running, `./eclair env doctor` reports the Docker check as failed while the services work. Run `./eclair run`; if it exits 0 and `./eclair verify drive landing` passes, the instance is ready. Do not start another stack.

If `./eclair run` says the Runner is already running while `./eclair env doctor` reports that the Runner build is older than its sources, stop the pid in `.eclair/runner.pid` and run `./eclair run` again. If you are not allowed to stop a service you did not start, report the stale Runner as an unmet precondition.

## Doctor

Run `./eclair env doctor --json`. It is read-only. Require the `docker`, `postgres`, `redis`, `port5000` and `build` checks to pass. Each failure names its fix. If the Runner build is older than its sources, stop the pid in `.eclair/runner.pid` and run `./eclair run` again.

Run `./eclair verify drive landing` as the browser smoke test. It fails with a specific problem when the app is down, the browser is missing, or the page throws a script error.

## Drive

Use the journey that matches the feature file under `features/`.

- List journeys with `./eclair verify --help`.
- Run one journey with `./eclair verify drive <journey>`.
- Add `--json` for one machine-readable summary line on stdout.
- Known journeys are `landing`, `vs-computer`, `castling`, `en-passant`, `promotion`, `check` and `matchmaking`.
- Run every journey and screenshot comparison with `./eclair test --e2e` once baselines exist.
- Compare one visual state with `./eclair verify diff <state>`. Capture a new baseline only when the look is approved, with `./eclair verify screenshot <state>`.
- Use `./eclair game new`, `./eclair game move` and `./eclair game show` for API-level game checks.

Each journey uses real browser clicks, SAN input, HTTP moves and SignalR updates. It checks the resulting board, ledger, status, overlay or error state before it exits 0. Never replace a journey with an HTTP call that skips the client path.

## Evidence

Record the exact command, exit code and stdout/stderr for every feature you verify. On success, the journey prints one line that names the observed game id, moves, timings or state transitions. Return that line as proof.

Proof standards:

- Exercise the user path. A pass must come from `./eclair verify drive` or another `./eclair` command against the running app.
- Capture the action and the result. Journey output names the move that was played and the resulting ledger, status or overlay. For a failure, return the command, exit code and error line.
- Check side effects. Matchmaking and live moves prove both browser contexts show the same game and ledger. `./eclair game show <id>` can read the same game state from the Runner.
- Keep artifacts. Mismatch images stay at `.eclair/diffs/<state>.png`. Screenshot baselines live at `tests/baselines/<state>.png`. Do not edit or delete evidence during cleanup.
- Do not report a skipped entry point as verified through another path. Report the failed command and the unmet precondition.

## Cleanup

Stop only what this run started.

- If this run started the Runner, stop it with `kill $(cat .eclair/runner.pid)`.
- If this run started Postgres and Redis with `./eclair env up`, stop them with `./eclair env down`.
- Do not kill processes by name.
- Remove scratch files you created, but keep command evidence, `.eclair/diffs/` images and `tests/baselines/` images.
- Use `./eclair db reset` only when verification games must be deleted. It deletes every game in Postgres and Redis.

## Helpers

There are no helper scripts. The CLI is the whole harness.

- `./eclair --help` lists every command.
- `./eclair verify --help` lists journeys, states and verification options.
- `./eclair env --help` explains starting, stopping and checking services.
- `./eclair test --help` explains unit, infra and end-to-end suites.
- `./eclair game --help` explains API-level game creation and moves.
