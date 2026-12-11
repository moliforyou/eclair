# Use Bolero for the client

The migration needed local move validation and highlights while keeping the browser and server on one F#/.NET toolchain. We chose Bolero on Blazor WebAssembly so the browser can run the same compiled chess rules as the server without a network round trip for move validation. The trade-off is a larger first download: the published client skeleton transferred [about 3.6 MB](../design/bolero-migration-plan.md#p8-client-skeleton-hosting-and-css-guardrails), and the browser caches those files after the first visit.

## Considered options

- **Falco + htmx** would keep one toolchain and simplify the client, but move interactions would require a server round trip.
- **Fable + Feliz** would keep move interactions local and reduce startup cost, but would retain a JavaScript toolchain alongside .NET.
