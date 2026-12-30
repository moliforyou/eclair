# Reset Game and Play Again

Reset Game restarts the current computer game. Play Again starts a new game against the computer from the game-over overlay.

## Sub-features

- `reset-computer` is available on computer games and resets the same game id.
- `play-again` starts a fresh computer game with no moves and the player as White.
- `overlay-reset` offers Reset Game on a computer game-over overlay.

## How to get to it (user POV)

- Start a computer game and choose **Reset Game** during play or on the overlay.
- Finish a game and choose **Play Again** on the game-over overlay.

## Driving it with eclair

Preconditions:

- The Runner with BackgroundWorkers is healthy at `http://localhost:5000`.
- Chromium is installed with `./eclair verify install`.

- **Reset a computer game.** Run `./eclair verify drive vs-computer`. Exit code 0; the output reports `Reset Game cleared the game` and the journey checks that the ledger returns to zero moves.
- **Play Again starts a computer game.** Run `./eclair verify drive matchmaking`. Exit code 0; the journey finishes fool's mate, chooses Play Again, and checks a new game id, the Reset Game button, zero ledger moves and White colour.
- **Overlay action wiring.** Run `./eclair test --unit`. Exit code 0; Client tests cover the overlay Reset Game and Play Again actions.

## Gotchas

- Play Again always creates a new game id against the computer. Reset Game keeps the existing game id.
- Reset Game is hidden on human games. The overlay Reset Game button appears only for computer games.
- The matchmaking journey proves Play Again on the page that played Black after the matched game; the new computer game makes that player White.
