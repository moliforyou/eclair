# eclair verification map

This directory is the maintained source for verifying the Bolero client. Start with [SKILL.md](../SKILL.md), launch the app with `./eclair`, then follow the feature file for the behavior you changed. Every drive step is an `./eclair` command.

## Baseline preconditions

- The Runner is healthy at `http://localhost:5000` and Chromium is installed with `./eclair verify install`.
- Run `./eclair verify drive landing` and require exit code 0 before another feature. It proves the client loads, renders 64 squares and has no page errors.
- Each journey resets its own fixed game ids before driving. Matchmaking creates fresh random game ids and uses two isolated browser contexts.
- Use `./eclair db reset` only if stale games block a check. It deletes every game.

## Driving conventions

- Start from the baseline state unless the feature file says otherwise.
- Treat each command as literal. Keep journey names and flags unchanged.
- Run one feature at a time and keep its command output as evidence.
- Use `--json` when a single summary line is easier to attach to a report.
- Do not replace a journey with direct HTTP calls that skip browser input.

## Proof and skip reporting

- Return the command, exit code and journey output line for every pass.
- Return the failed command and error line for every failure.
- Name the feature file used with the evidence.
- Report a missing baseline or missing service as an unmet precondition, not as a feature pass.

## Features

- [Landing screen](./landing.md) covers the heading, editable player id, mode buttons and board preview.
- [Find Opponent and cancel queue](./matchmaking.md) covers queueing, cancelling, matching, colour and timing.
- [Play Computer](./play-computer.md) covers starting a computer game and receiving its reply.
- [Board and status](./board.md) covers the board, colour indicator, SAN ledger and status banner.
- [Click-to-move](./board-moves.md) covers selecting a piece, legal targets and submitting a move.
- [Promotion picker](./promotion.md) covers promotion choices and cancel.
- [Typed SAN moves](./san-moves.md) covers accepted and rejected SAN commands.
- [Connection status](./connection.md) covers the live link state.
- [Latency readout](./latency.md) covers the measured ping display.
- [Leave game](./leave-game.md) covers returning from a game to the landing.
- [Live opponent moves](./live-moves.md) covers moves arriving through SignalR.
- [Reset Game and Play Again](./reset-play-again.md) covers computer-game reset and restart.
- [Flip Perspective](./flip-perspective.md) covers board orientation toggling.
- [Game-over overlay](./game-over.md) covers result text, overlay and actions.
- [Move and check highlights](./highlights.md) covers last-move and king-in-check highlighting.
