# eclair

eclair is a chess platform built with F# and .NET. It has a Bolero WebAssembly client, an ASP.NET Core and Falco HTTP API, SignalR live updates, a pure F# chess domain, and background workers for the computer opponent and matchmaking.

Everything runs from one command-line tool, `./eclair`. You need no Node.js or JavaScript toolchain.

## Quickstart

### Prerequisites

- Git.
- Docker with Docker Compose v2, running.
- The .NET SDK pinned in `global.json` (10.0.300). The wrapper checks for `dotnet` on `PATH`.
- On Windows, use WSL with Git Bash or another Bash shell. The `./eclair` wrapper is a Bash script.
- Free ports `5000`, `5432` and `6379`. On macOS, turn off AirPlay Receiver if it uses port `5000`.

### Start the app

From the repository root:

```bash
./eclair setup
./eclair env up
./eclair run
```

`./eclair setup` restores the .NET tools and turns on the repository hooks. `./eclair env up` starts Postgres and Redis in Docker and waits until both are healthy. `./eclair run` builds the Runner, which hosts the Web API and the background workers, starts it in the background, and waits until it serves `http://localhost:5000`.

Open `http://localhost:5000`, keep or edit the player id, and choose **Play Computer**. The game opens with you as White. Play a move on the board or type SAN in the move box.

To play against another person, open the app in a second browser profile or private window so it has a different player id, choose **Find Opponent** in both windows, and make moves.

### Stop and reset

```bash
kill $(cat .eclair/runner.pid)
./eclair env down
```

`./eclair env down --volumes` also deletes the game database volume. `./eclair db reset` deletes every game while the stack is running.

## CLI commands

Run `./eclair --help`, or `./eclair <command> --help` for command options.

| Command | Purpose |
|---|---|
| `./eclair setup` | Restore tools and turn on the repository git hooks. |
| `./eclair env up \| down \| doctor` | Start, stop or check Docker dependencies and the Runner. |
| `./eclair run` | Build and start the backend Runner on `:5000`. |
| `./eclair build` | Build the solution. |
| `./eclair test [--unit\|--infra\|--e2e]` | Build once and run unit, infra or end-to-end tests. |
| `./eclair format [--check]` | Format F# sources, or check formatting. |
| `./eclair lint` | Check formatting and project layer rules. |
| `./eclair layers` | Check project references and package rules. |
| `./eclair analyze` | Build and run F# analyzers. |
| `./eclair db reset` | Delete every game from Postgres and Redis. |
| `./eclair game ...` | Create, move, show or watch games over the API. |
| `./eclair verify ...` | Install Chromium, drive journeys, capture or compare screenshots. |

Most commands accept `--json` for one machine-readable summary line on stdout.

## Architecture

| Path | Role |
|---|---|
| `src/backend/Domain` | Pure chess rules, move validation, status and SAN. No project references and no packages. |
| `src/backend/Application` | Use cases and ports for games, moves and matchmaking. Depends only on Domain. |
| `src/backend/Contracts` | Shared F# DTOs and JSON options used by the API and client. |
| `src/backend/Infrastructure` | Postgres game repository and Redis message bus and matchmaking queue. |
| `src/backend/BackgroundWorkers` | Computer opponent worker and matchmaking pair worker. |
| `src/backend/WebApi` | Falco HTTP endpoints, SignalR hub, broadcasters and static client assets. |
| `src/backend/ChessPlatform.Runner` | Starts WebApi and BackgroundWorkers in one process. |
| `src/client` | Bolero WebAssembly client with an Elmish model, update and view. |
| `tools/eclair` | The repository CLI for building, testing, running, playing and verifying. |
| `tests` | Domain, Application, WebApi, BackgroundWorkers, Infra, Client and Eclair test suites. |
| `.claude/skills/verify-eclair` | Agent verification skill and feature map. |

The backend serves the client from the same origin. The browser talks to `/api` for game and matchmaking actions and `/hubs/game` for live moves, match events and ping. Postgres stores games. Redis carries move events, match events and the matchmaking queue.

Domain and client code compile with warnings as errors. Project references are checked by `./eclair layers`. See [CONTRIBUTING.md](CONTRIBUTING.md) for setup, rules and review.

## Verification

```bash
./eclair verify install
./eclair verify drive landing
./eclair test --e2e
```

`./eclair test --e2e` runs every browser journey and compares the seven screenshot states with the baselines in `tests/baselines/`. Mismatch images are written to `.eclair/diffs/`. See [`.claude/skills/verify-eclair/SKILL.md`](.claude/skills/verify-eclair/SKILL.md) and the feature map in `.claude/skills/verify-eclair/features/`.

The migration design record is in [docs/design/bolero-migration.md](docs/design/bolero-migration.md).

## Contributing and license

Read [CONTRIBUTING.md](CONTRIBUTING.md) and [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md). eclair is released under the [MIT License](LICENSE).
