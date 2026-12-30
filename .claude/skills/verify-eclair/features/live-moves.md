# Live opponent moves

Moves played by the other player arrive through SignalR and update the board and ledger without a reload.

## Sub-features

- `live-opponent-move` updates the opponent's board when another player moves.
- `live-two-context` updates both matched players after every move.
- `live-snapshot-filter` ignores snapshots for a different game id.

## How to get to it (user POV)

- Start a game against the computer, an HTTP opponent or a matched human player.
- Watch the board and ledger after the opponent moves.

## Driving it with eclair

Preconditions:

- The Runner with BackgroundWorkers and SignalR is healthy at `http://localhost:5000`.
- Chromium is installed with `./eclair verify install`.

- **Opponent move reaches one board.** Run `./eclair verify drive castling`. Exit code 0; the HTTP opponent moves arrive in the browser ledger before each click move.
- **Moves reach both matched boards.** Run `./eclair verify drive matchmaking`. Exit code 0; the output reports live `f3 e5 g4 Qh4#` on both boards after each move.
- **Promotion and check snapshots.** Run `./eclair verify drive promotion` and `./eclair verify drive check`. Both exit 0; opponent moves update the board live.

## Gotchas

- The matchmaking journey uses two browser contexts. Both must show the same game id and ledger after every move.
- HTTP moves in journeys use the opponent player id in `X-User-Id`; the browser player id comes from the seeded local storage.
- A snapshot for another game id is ignored by design.
