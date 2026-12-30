# Game-over overlay

When the game ends, an overlay covers the board with the result and actions.

## Sub-features

- `overlay-title` names White Wins, Black Wins, Stalemate or Draw.
- `overlay-detail` names checkmate, stalemate or the draw reason.
- `overlay-actions` offers Play Again and Reset Game for computer games.
- `overlay-disabled` stops board moves after the game ends.

## How to get to it (user POV)

- Finish a game by checkmate, stalemate or draw.
- Read the overlay and choose Play Again or Reset Game.

## Driving it with eclair

Preconditions:

- The Runner is healthy at `http://localhost:5000`.
- Chromium is installed with `./eclair verify install`.

- **Both players see the overlay.** Run `./eclair verify drive matchmaking`. Exit code 0; after `f3 e5 g4 Qh4#` the journey checks both contexts show the overlay title `Black Wins!` and status `Checkmate, Black wins`.
- **Play Again from the overlay.** The same command chooses Play Again and checks the new computer game. Exit code 0.
- **Overlay wording and actions.** Run `./eclair test --unit`. Exit code 0; Client tests cover all result titles, details and the Reset Game and Play Again actions.

## Gotchas

- The overlay appears for checkmate, stalemate and draw, not for check.
- The board stops accepting clicks once the game is over.
- The matchmaking overlay is checked on both White and Black pages.
