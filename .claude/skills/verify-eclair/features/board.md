# Board, colour, ledger and status

A game screen shows the chess board, the player's colour, a SAN move ledger and a status banner for check, checkmate, stalemate or draw.

## Sub-features

- `board-render` draws every piece on its square.
- `board-colour` shows `Playing as White`, `Playing as Black` or `Spectating`.
- `board-ledger` lists moves in SAN order.
- `board-status` reports in progress, check, checkmate, stalemate and draw wording.

## How to get to it (user POV)

- Start Play Computer or Find Opponent and enter a game.
- Read the game id, colour indicator, board, status banner and move ledger.

## Driving it with eclair

Preconditions:

- The Runner is healthy at `http://localhost:5000`.
- Chromium is installed with `./eclair verify install`.

- **Board and check status.** Run `./eclair verify drive check`. Exit code 0; the output reports `Qh5+`, the status banner `Black is in check` and the king highlight.
- **Colour, SAN ledger and checkmate status.** Run `./eclair verify drive matchmaking`. Exit code 0; the output reports both colour labels, `f3 e5 g4 Qh4#` and the game-over overlay.
- **All status words.** Run `./eclair test --unit`. Exit code 0; the Client tests cover In progress, check, checkmate, stalemate and draw text.

## Gotchas

- Stalemate and draw wording is covered by Client model tests, not by a browser journey.
- The ledger is rebuilt from the game history on every snapshot, so its order is the SAN move order from White and Black.
- Colour labels derive from the player id stored in the browser and the game's White and Black player ids.
