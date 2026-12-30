# Landing screen

The landing page shows the eclair title, an editable player id, Play Computer and Find Opponent buttons, and a preview of the starting board.

## Sub-features

- `landing-title` shows the eclair heading and subtitle.
- `landing-player-id` loads a stored player id or creates `player_` plus six hex digits and lets the user edit it.
- `landing-modes` offers Play Computer and Find Opponent.
- `landing-board` renders all 64 squares of the starting position.

## How to get to it (user POV)

- Open the root URL in a browser.
- Edit the value in the `player-id` input.
- Choose Play Computer or Find Opponent.

## Driving it with eclair

Preconditions:

- The Runner is healthy at `http://localhost:5000`.
- Chromium is installed with `./eclair verify install`.

- **Load the landing.** Run `./eclair verify drive landing`. Exit code 0; the output reports a generated `player_` id with six hex digits, 64 board squares and no page errors.
- **Check stored identity and editing.** Run `./eclair test --unit`. Exit code 0; the Client tests cover player id input changes and saving.
- **Machine-readable proof.** Run `./eclair verify drive landing --json`. Exit code 0; stdout ends with one JSON summary line.

## Gotchas

- The journey seeds no player id, so each run reports a fresh random id. The exact id is evidence, not a fixed value.
- The board on the landing is a preview. Starting a mode opens a game board with a game id.
