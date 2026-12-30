# Click-to-move with legal highlights

Clicking a piece selects it and highlights its legal target squares. Clicking a legal target submits the move.

## Sub-features

- `move-select` highlights the selected square and legal targets.
- `move-submit` sends exactly one move request for a legal target.
- `move-reject` sends no request for an illegal target or out-of-turn click.
- `move-promote` opens the promotion picker when a pawn reaches the last rank.

## How to get to it (user POV)

- Click one of your pieces on the board.
- Click a highlighted target square.
- Click an unhighlighted square or the piece again to clear the selection.

## Driving it with eclair

Preconditions:

- The Runner is healthy at `http://localhost:5000`.
- Chromium is installed with `./eclair verify install`.

- **Select and castle.** Run `./eclair verify drive castling`. Exit code 0; the journey checks the selected square and legal target, castles kingside and queenside, and counts 9 browser move requests.
- **Illegal target sends nothing.** Run `./eclair verify drive en-passant`. Exit code 0; the output reports that the illegal click sent 0 requests and the legal capture sent 3 requests.
- **Promotion target.** Run `./eclair verify drive promotion`. Exit code 0; clicking b7 then a8 opens the promotion picker.

## Gotchas

- The board is disabled when it is not your turn or the game is over.
- A promotion move submits only after a piece is chosen; see [promotion.md](./promotion.md).
- The journey counts browser move requests. It fails if selection or an illegal click sends a request.
