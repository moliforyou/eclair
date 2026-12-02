namespace ChessPlatform.Infrastructure

open ChessPlatform.Domain
open ChessPlatform.Application
open StackExchange.Redis
open System.Text.Json

type MoveDto = {
    From: Position
    To: Position
    Promotion: string option
}

type MatchFoundPayload = {
    GameId: string
    WhitePlayerId: string
    BlackPlayerId: string
}

type RedisBus(connectionString: string) =
    let redis = ConnectionMultiplexer.Connect (connectionString)
    let db = redis.GetDatabase ()
    let subscriber = redis.GetSubscriber ()

    let popPairScript =
        """
if redis.call('ZCARD', KEYS[1]) < 2 then
    return {}
end
return redis.call('ZPOPMIN', KEYS[1], 2)
"""

    interface IMessageBus with
        member this.PublishMovePlayed(gameId: string, move: Move) =
            async {
                let channel = RedisChannel.Literal ($"game:{gameId}:events")
                let from, target = Game.moveFromTo move

                let promotion =
                    match move with
                    | Promotion (_, _, piece)
                    | PromotionCapture (_, _, _, piece) -> Some (string piece)
                    | Normal _
                    | Capture _
                    | Castle _
                    | EnPassant _ -> None

                let json =
                    JsonSerializer.Serialize {
                        From = from
                        To = target
                        Promotion = promotion
                    }

                let! _ = subscriber.PublishAsync (channel, RedisValue json) |> Async.AwaitTask
                return ()
            }

        member this.PublishGameUpdated(gameId: string) =
            async {
                let channel = RedisChannel.Literal ($"game:{gameId}:events")

                let! _ =
                    subscriber.PublishAsync (channel, RedisValue """{"Event":"GameUpdated"}""")
                    |> Async.AwaitTask

                return ()
            }

        member this.EnqueueMatchmaking(userId: string, elo: int) =
            async {
                let key = RedisKey "matchmaking:queue"
                let member' = RedisValue userId
                let score = float elo
                let! _ = db.SortedSetAddAsync (key, member', score) |> Async.AwaitTask
                return ()
            }

        member this.SubscribeMovePlayed(handler: string -> Async<unit>) =
            async {
                let channel = RedisChannel.Pattern ("game:*:events")

                let! queue = subscriber.SubscribeAsync (channel) |> Async.AwaitTask

                queue.OnMessage (fun msg ->
                    let ch = msg.Channel.ToString ()
                    let parts = ch.Split (':')

                    if parts.Length = 3 && parts.[0] = "game" && parts.[2] = "events" then
                        let gameId = parts.[1]
                        Async.Start (handler gameId)
                )

                let disposable =
                    { new System.IDisposable with
                        member _.Dispose() = queue.Unsubscribe ()
                    }

                return disposable
            }

        member this.PublishMatchFound(gameId: string, whitePlayerId: string, blackPlayerId: string) =
            async {
                let channel = RedisChannel.Literal "matchmaking:matches"

                let payload = {
                    GameId = gameId
                    WhitePlayerId = whitePlayerId
                    BlackPlayerId = blackPlayerId
                }

                let json = JsonSerializer.Serialize (payload)
                let! _ = subscriber.PublishAsync (channel, RedisValue json) |> Async.AwaitTask
                return ()
            }

        member this.SubscribeMatchFound(handler: string * string * string -> Async<unit>) =
            async {
                let channel = RedisChannel.Literal "matchmaking:matches"
                let! queue = subscriber.SubscribeAsync (channel) |> Async.AwaitTask

                queue.OnMessage (fun msg ->
                    try
                        let payload =
                            JsonSerializer.Deserialize<MatchFoundPayload> (msg.Message.ToString ())

                        match Option.ofObj payload with
                        | Some p -> Async.Start (handler (p.GameId, p.WhitePlayerId, p.BlackPlayerId))
                        | None -> ()
                    with _ ->
                        ()
                )

                let disposable =
                    { new System.IDisposable with
                        member _.Dispose() = queue.Unsubscribe ()
                    }

                return disposable
            }

        member this.DequeueMatchmakingPair() =
            async {
                let key = RedisKey "matchmaking:queue"

                let! (popped: RedisResult) = db.ScriptEvaluateAsync (popPairScript, [| key |]) |> Async.AwaitTask
                let entries: RedisValue array | null = RedisResult.op_Explicit popped

                return
                    match entries with
                    | [| p1; elo1; p2; elo2 |] -> Some ((string p1, int elo1), (string p2, int elo2))
                    | _ -> None
            }

        member this.RemoveFromMatchmakingQueue(userId: string) =
            async {
                let key = RedisKey "matchmaking:queue"
                let member' = RedisValue userId
                let! _ = db.SortedSetRemoveAsync (key, member') |> Async.AwaitTask
                return ()
            }
