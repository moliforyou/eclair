# Latency readout

The header shows the time in milliseconds for a ping round trip to the Runner.

## Sub-features

- `latency-ping` sends a ping every 3 seconds while connected.
- `latency-readout` displays a numeric value ending in `ms`.
- `latency-empty` shows `—` before the first ping completes.

## How to get to it (user POV)

- Read the latency label in the page header after the connection starts.

## Driving it with eclair

Preconditions:

- The Runner is healthy at `http://localhost:5000`.
- Chromium is installed with `./eclair verify install`.

- **Measured value.** Run `./eclair verify drive vs-computer`. Exit code 0; the output reports the latency value and the journey checks that it ends in `ms` and is not `—`.
- **Unit text.** Run `./eclair test --unit`. Exit code 0; Client tests cover the latency message update.

## Gotchas

- The exact millisecond value changes every run and between ping intervals. Never use the latency number as a baseline pixel target without freezing the display.
- The first ping starts after the hub connects; a very fast capture can see `—`.
- A failed ping is ignored and keeps the last measured value.
