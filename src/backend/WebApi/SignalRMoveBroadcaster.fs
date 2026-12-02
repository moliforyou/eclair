namespace ChessPlatform.WebApi

open Microsoft.Extensions.Hosting
open Microsoft.Extensions.Logging
open Microsoft.AspNetCore.SignalR
open ChessPlatform.Application
open ChessPlatform.Contracts
open System.Threading

type SignalRMoveBroadcaster
    (logger: ILogger<SignalRMoveBroadcaster>, repo: IGameRepository, bus: IMessageBus, hubContext: IHubContext<GameHub>)
    =
    inherit BackgroundService()

    let handleMovePlayed (gameId: string) =
        async {
            try
                logger.LogInformation ("SignalRMoveBroadcaster: Received move event for game {GameId}", gameId)
                let! gameOpt = repo.LoadGame gameId

                match gameOpt with
                | None -> logger.LogWarning ("SignalRMoveBroadcaster: Game {GameId} not found in database", gameId)
                | Some record ->
                    let snapshot =
                        GameSnapshot.ofGame gameId record.WhitePlayerId record.BlackPlayerId record.State

                    logger.LogInformation (
                        "SignalRMoveBroadcaster: Broadcasting move for game {GameId}. New FEN: {Fen}",
                        gameId,
                        snapshot.Fen
                    )

                    do!
                        hubContext.Clients.Group(gameId).SendAsync (HubMethods.MovePlayed, snapshot)
                        |> Async.AwaitTask
            with ex ->
                logger.LogError (ex, "SignalRMoveBroadcaster: Error handling move event for game {GameId}", gameId)
        }

    override this.ExecuteAsync(stoppingToken: CancellationToken) =
        let tcs = new System.Threading.Tasks.TaskCompletionSource<unit> ()
        stoppingToken.Register (fun () -> tcs.SetResult ()) |> ignore

        let startSubscription () =
            async {
                logger.LogInformation ("SignalRMoveBroadcaster starting subscription to message bus events...")
                let! disposable = bus.SubscribeMovePlayed (handleMovePlayed)
                let! _ = Async.AwaitTask tcs.Task
                disposable.Dispose ()
                logger.LogInformation ("SignalRMoveBroadcaster stopped.")
            }

        Async.StartAsTask (startSubscription (), cancellationToken = stoppingToken) :> System.Threading.Tasks.Task
