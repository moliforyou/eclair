# Last-move and king-in-check highlights

The board highlights the squares of the last move and the square of a king in check.

## Sub-features

- `last-move` marks the from and to squares of the latest move.
- `in-check` marks the king's square when the side to move is in check.

## How to get to it (user POV)

- Play a move and look at the highlighted from and to squares.
- Give check and look at the highlighted king square.

## Driving it with eclair

Preconditions:

- The Runner is healthy at `http://localhost:5000`.
- Chromium is installed with `./eclair verify install`.

- **Last-move highlight.** Run `./eclair verify drive en-passant`. Exit code 0; the output reports `last move highlighted` and the journey checks e5 and d6 carry the last-move highlight after `exd6`.
- **King-in-check highlight.** Run `./eclair verify drive check`. Exit code 0; the output reports the king highlight and the journey checks e8 carries the in-check highlight after `Qh5+`.

## Gotchas

- The last-move highlight follows the latest move from the game history, including castle, capture and promotion moves.
- The king-in-check highlight is present only for `Check`; checkmate shows the game-over overlay.
