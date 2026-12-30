# Find Opponent and cancel queue

A player can join the matchmaking queue, cancel the search, or be matched with another queued player into a shared game.

## Sub-features

- `queue-enter` shows the queue panel with the player id and Cancel Search.
- `queue-cancel` closes the queue panel and removes the player from the queue.
- `queue-match` opens the matched game for both players with the same game id.
- `queue-colour` shows each player their own colour.
- `queue-timing` opens both boards within 3 seconds of the second player queueing.

## How to get to it (user POV)

- Choose **Find Opponent** on the landing page.
- Choose **Cancel Search** while queued.
- Choose **Find Opponent** again, or queue from a second browser as another player.

## Driving it with eclair

Preconditions:

- The Runner and matchmaking worker are running on `http://localhost:5000`.
- Chromium is installed with `./eclair verify install`.
- No other verification run is using the same queue.

- **Queue and cancel.** Run `./eclair verify drive matchmaking`. Exit code 0; the journey clicks Find Opponent, sees the queue panel, clicks Cancel Search and waits 2.5 seconds with the second player queued alone to prove the cancelled player is not matched.
- **Match both players.** The same command has the cancelled player queue again. Exit code 0; both contexts open the same game id within 3000 ms and the output reports the measured milliseconds.
- **Check colours.** The same command checks the two colour indicators and prints `Playing as White` and `Playing as Black` in its output.
- **Check queue state directly.** Run `./eclair game new --white alice --black bob --moves "e2e4 e7e5"` only for API-level games; matchmaking itself is proven by the browser journey.

## Gotchas

- The matchmaking worker polls every 2 seconds, so a match can take up to about 2 seconds after the second player queues. The journey fails above 3000 ms.
- The cancel proof waits 2.5 seconds on purpose. Do not shorten or remove it.
- The journey uses two isolated browser contexts and generates fresh player ids. It does not touch the fixed game ids of other journeys.
- Timing is sensitive to a busy machine. Run one matchmaking journey at a time for a clean timing record.
