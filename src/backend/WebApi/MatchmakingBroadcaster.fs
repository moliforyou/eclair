namespace ChessPlatform.WebApi

open Microsoft.Extensions.Hosting
open Microsoft.Extensions.Logging
open Microsoft.AspNetCore.SignalR
open ChessPlatform.Domain
open ChessPlatform.Application
open ChessPlatform.Contracts
open System.Threading

type MatchmakingBroadcaster(logger: ILogger<MatchmakingBroadcaster>, bus: IMessageBus, hubContext: IHubContext<GameHub>)
    =
    inherit BackgroundService()

    let handleMatchFound (gameId: string, white: string, black: string) =
        async {
            try
                logger.LogInformation (
                    "MatchmakingBroadcaster: Match found for game {GameId} with White={White} Black={Black}",
                    gameId,
                    white,
                    black
                )

                let notify player color =
                    let matchFound: MatchFound = {
                        GameId = gameId
                        YourColor = color
                        WhitePlayerId = white
                        BlackPlayerId = black
                    }

                    hubContext.Clients.Group("user_" + player).SendAsync (HubMethods.MatchFound, matchFound)
                    |> Async.AwaitTask

                do! notify white White
                do! notify black Black
            with ex ->
                logger.LogError (ex, "MatchmakingBroadcaster error handling match event")
        }

    override this.ExecuteAsync(stoppingToken: CancellationToken) =
        let tcs = new System.Threading.Tasks.TaskCompletionSource<unit> ()
        stoppingToken.Register (fun () -> tcs.SetResult ()) |> ignore

        let startSubscription () =
            async {
                logger.LogInformation ("MatchmakingBroadcaster starting subscription...")
                let! disposable = bus.SubscribeMatchFound (handleMatchFound)
                let! _ = Async.AwaitTask tcs.Task
                disposable.Dispose ()
                logger.LogInformation ("MatchmakingBroadcaster stopped.")
            }

        Async.StartAsTask (startSubscription (), cancellationToken = stoppingToken) :> System.Threading.Tasks.Task
