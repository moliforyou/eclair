# Play Computer

Play Computer starts a single-player game against the computer opponent.

## Sub-features

- `computer-start` opens a new game with the player as White and the computer as Black.
- `computer-reply` plays a computer move after the player moves.

## How to get to it (user POV)

- Enter a player id on the landing page.
- Choose **Play Computer**.

## Driving it with eclair

Preconditions:

- The Runner with background workers is running at `http://localhost:5000`.
- Chromium is installed with `./eclair verify install`.

- **Start a computer game.** Run `./eclair verify drive vs-computer`. Exit code 0; the output reports a game id and the ledger starts with `e4`.
- **Receive the computer reply.** The same command waits for the computer to add a second ledger move and reports the reply SAN. Exit code 0; the board changes and the ledger has two moves.
- **Read the position from the API.** Run `./eclair game show <game-id>` with the game id from the journey output. The status, board and moves match the browser state.

## Gotchas

- The journey prints a time beside `computer replied in`. That timer keeps running while the later ledger and click probes run, so it is not the pure reply latency.
- The computer reply needs BackgroundWorkers. Running WebApi alone gives no reply.
- The computer game id is random for each run. Use the id printed in the journey output for `./eclair game show`.
