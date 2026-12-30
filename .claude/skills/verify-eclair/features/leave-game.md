# Leave game

Leaving a game returns the player to the landing page and clears the active game on the client.

## Sub-features

- `leave-button` is available on the game screen.
- `leave-reset` returns to the landing with the player id and mode buttons visible.
- `leave-unsubscribe` leaves the current game id so later snapshots for it are ignored.

## How to get to it (user POV)

- Start a game.
- Choose **Leave Game**.

## Driving it with eclair

Preconditions:

- The Runner is healthy at `http://localhost:5000`.
- Chromium is installed with `./eclair verify install`.

- **Leave a computer game.** Run `./eclair verify drive vs-computer`. Exit code 0; the output reports `Leave Game returned to the landing` and the journey checks that Play Computer and the player id are visible again.
- **Leave a human game.** Open a game through matchmaking and choose Leave Game; the matchmaking journey itself ends on the Play Again computer game and does not click Leave Game.

## Gotchas

- Leaving clears local game state. It does not delete the game from Postgres.
- A late snapshot for the old game id is ignored after leaving.
- The journey resets the computer game before leaving, so the landing proof follows a known state.
