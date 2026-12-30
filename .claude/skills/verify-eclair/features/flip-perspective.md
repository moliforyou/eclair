# Flip Perspective

Flip Perspective reverses the board orientation between White's view and Black's view.

## Sub-features

- `flip-toggle` switches the first square from a8 to h1.
- `flip-restore` returns the board to a8 when pressed again.

## How to get to it (user POV)

- Open a game.
- Choose **Flip Perspective** below the board.

## Driving it with eclair

Preconditions:

- The Runner is healthy at `http://localhost:5000`.
- Chromium is installed with `./eclair verify install`.

- **Flip and restore.** Run `./eclair verify drive check`. Exit code 0; the output reports that Flip Perspective works and the journey checks the first square changes from a8 to h1 and back to a8.

## Gotchas

- Flip changes only the display order of squares. Legal moves and the game state do not change.
- The journey checks the first square in the rendered board, not a screenshot.
