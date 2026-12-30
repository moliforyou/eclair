# Typed SAN moves with error message

The command bar accepts algebraic chess notation and shows a clear error for malformed, illegal or ambiguous input.

## Sub-features

- `san-accept` parses valid SAN and submits one move.
- `san-reject` rejects invalid SAN with no move request and keeps the text for correction.
- `san-log` adds the move to the ledger in SAN form, including check or mate suffixes.

## How to get to it (user POV)

- Enter a move such as `Nf3` or `Qh5` in the move input.
- Choose **Play**.

## Driving it with eclair

Preconditions:

- The Runner is healthy at `http://localhost:5000`.
- Chromium is installed with `./eclair verify install`.

- **Reject bad SAN.** Run `./eclair verify drive check`. Exit code 0; the output reports that `Nf9` was rejected, sent 1 total request from the earlier click move, and left 2 ledger moves.
- **Accept good SAN.** The same command enters `Qh5` and checks the ledger move `Qh5+` with 2 total browser move requests. Exit code 0; the board updates and the check status appears.
- **Unit wording for SAN errors.** Run `./eclair test --unit`. Exit code 0; Client tests cover malformed, illegal and ambiguous SAN messages.

## Gotchas

- SAN parsing uses the current board position. Check the side to move before typing a move.
- Invalid input stays in the input for correction and sends no request.
- Typing SAN out of turn or while a promotion picker is open shows an error and sends no request.
