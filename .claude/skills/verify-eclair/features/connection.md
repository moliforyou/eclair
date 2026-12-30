# Connection status

The header shows whether the SignalR link to the Runner is connected, connecting, reconnecting or disconnected.

## Sub-features

- `connection-connect` shows `connected` after the hub starts.
- `connection-reconnect` shows `reconnecting` and then returns to `connected` after a network drop.
- `connection-closed` shows `disconnected` when the hub closes.

## How to get to it (user POV)

- Read the connection label in the page header after opening the app.
- Watch it during a network loss or Runner restart.

## Driving it with eclair

Preconditions:

- The Runner is healthy at `http://localhost:5000`.
- Chromium is installed with `./eclair verify install`.

- **Connected state.** Run `./eclair verify drive vs-computer`. Exit code 0; the journey checks that the connection label reads `connected`.
- **Unit state text.** Run `./eclair test --unit`. Exit code 0; Client tests cover connecting, connected, reconnecting and disconnected labels.

## Gotchas

- The automatic reconnect test is not a browser journey. Restarting the Runner during a drive is manual and can lose the browser session.
- A game cannot receive live moves while the link is disconnected or reconnecting.
- `./eclair env doctor` checks the Runner process, not the browser's SignalR state.
