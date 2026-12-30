# Promotion picker with cancel

When a pawn reaches the last rank, the player chooses Queen, Rook, Bishop or Knight, or cancels the move.

## Sub-features

- `promotion-open` opens the picker after clicking the promotion target.
- `promotion-cancel` closes the picker and sends no request or ledger move.
- `promotion-choose` submits the chosen piece once and records SAN with the piece suffix.

## How to get to it (user POV)

- Move a pawn to the last rank by clicking the pawn and the target square.
- Choose a piece in the promotion picker or choose Cancel.

## Driving it with eclair

Preconditions:

- The Runner is healthy at `http://localhost:5000`.
- Chromium is installed with `./eclair verify install`.

- **Open and cancel.** Run `./eclair verify drive promotion`. Exit code 0; the output reports that cancel sent no request and the ledger stayed at 8 moves.
- **Choose Knight.** The same command chooses Knight and checks the SAN move `bxa8=N`, the knight on a8, the emptied b7 square and 5 total browser move requests. Exit code 0; all checks pass.

## Gotchas

- The journey uses a fixed promotion game and resets it before driving, so reruns start from the same position.
- Choosing a promotion piece sends one move request with the promoted piece set.
- Cancelling clears the selection. The playable square must be selected again to reopen the picker.
