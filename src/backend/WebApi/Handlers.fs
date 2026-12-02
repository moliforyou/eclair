namespace ChessPlatform.WebApi

open System.Text.Json
open Falco
open ChessPlatform.Domain
open ChessPlatform.Application
open ChessPlatform.Contracts

module Handlers =

    let private respond status (body: 'T) : HttpHandler =
        Response.withStatusCode status >> Response.ofJsonOptions Json.options body

    let private refuse status error : HttpHandler = respond status { Error = error }

    let private readJson<'T> (handle: 'T -> HttpHandler) : HttpHandler =
        fun ctx ->
            task {
                let! body =
                    task {
                        try
                            let! read = Request.getJsonOptions<'T> Json.options ctx
                            return Ok read
                        with :? JsonException as error ->
                            return Error error.Message
                    }

                match body with
                | Ok read -> return! handle read ctx
                | Error message -> return! refuse 400 $"Malformed request body: {message}" ctx
            }

    let matchmakingHandler (bus: IMessageBus) : HttpHandler =
        readJson (fun (req: MatchmakingRequest) ->
            fun ctx ->
                task {
                    let userId =
                        match ctx.Request.Headers.TryGetValue ("X-User-Id") with
                        | true, v when not (System.String.IsNullOrWhiteSpace (v.ToString ())) -> v.ToString ()
                        | _ -> "anonymous"

                    do! bus.EnqueueMatchmaking (userId, req.Elo)
                    return! ctx |> Response.withStatusCode 202 |> Response.ofEmpty
                }
        )

    let cancelMatchmakingHandler (bus: IMessageBus) : HttpHandler =
        fun ctx ->
            task {
                match ctx.Request.Headers.TryGetValue ("X-User-Id") with
                | true, v when not (System.String.IsNullOrWhiteSpace (v.ToString ())) ->
                    let userId = v.ToString ()
                    do! MatchmakingUseCase.dequeue bus userId
                    return! ctx |> Response.withStatusCode 200 |> Response.ofEmpty
                | _ -> return! refuse 400 "Missing X-User-Id header" ctx
            }

    let playMoveHandler (repo: IGameRepository) (bus: IMessageBus) : HttpHandler =
        readJson (fun (move: CoordinateMove) ->
            fun ctx ->
                task {
                    let route = Request.getRoute ctx
                    let gameId = route.GetString "id"

                    let userId =
                        match ctx.Request.Headers.TryGetValue ("X-User-Id") with
                        | true, v -> v.ToString ()
                        | _ -> "anonymous"

                    match CoordinateMove.toRequest move with
                    | Error message -> return! refuse 400 message ctx
                    | Ok request ->
                        let! result = PlayMoveUseCase.execute repo bus gameId userId request

                        match result with
                        | Ok state -> return! respond 200 ({ Fen = FenParser.toFen state }: MoveAccepted) ctx
                        | Error PlayMoveUseCase.GameNotFound -> return! refuse 404 "Game not found" ctx
                        | Error PlayMoveUseCase.NotYourTurn -> return! refuse 400 "Not your turn" ctx
                        | Error (PlayMoveUseCase.DomainError e) -> return! refuse 400 (sprintf "%A" e) ctx
                        | Error PlayMoveUseCase.ConcurrencyConflict -> return! refuse 409 "Concurrency conflict" ctx
                        | Error (PlayMoveUseCase.PersistenceError msg) -> return! refuse 500 msg ctx
                }
        )

    let createGameHandler (repo: IGameRepository) (bus: IMessageBus) : HttpHandler =
        readJson (fun (req: CreateGameRequest) ->
            fun ctx ->
                task {
                    let route = Request.getRoute ctx
                    let gameId = route.GetString "id"

                    let snapshotOf state =
                        GameSnapshot.ofGame gameId req.WhitePlayerId req.BlackPlayerId state

                    if req.WhitePlayerId = req.BlackPlayerId then
                        return! refuse 400 "White and Black players must be different" ctx
                    else
                        let record = {
                            GameId = gameId
                            State = Game.newGame ()
                            WhitePlayerId = req.WhitePlayerId
                            BlackPlayerId = req.BlackPlayerId
                        }

                        let! result = repo.CreateGame record

                        match result with
                        | Ok _ ->
                            do! bus.PublishGameUpdated gameId
                            return! respond 201 (snapshotOf record.State) ctx
                        | Error SaveGameError.ConcurrencyConflict ->
                            let! existingOpt = repo.LoadGame gameId

                            match existingOpt with
                            | Some existing ->
                                let resetRecord = {
                                    record with
                                        State = {
                                            Game.newGame () with
                                                Version = existing.State.Version
                                        }
                                }

                                let! saveResult = repo.SaveGame (resetRecord, existing.State.Version)

                                match saveResult with
                                | Ok _ ->
                                    do! bus.PublishGameUpdated gameId
                                    return! respond 200 (snapshotOf resetRecord.State) ctx
                                | Error _ -> return! refuse 500 "Failed to reset game" ctx
                            | None -> return! refuse 500 "Failed to load game for reset" ctx
                        | Error (SaveGameError.PersistenceFailure msg) -> return! refuse 500 msg ctx
                }
        )

    let getGameHandler (repo: IGameRepository) : HttpHandler =
        fun ctx ->
            task {
                let route = Request.getRoute ctx
                let gameId = route.GetString "id"

                let! gameOpt = repo.LoadGame gameId

                match gameOpt with
                | Some record ->
                    return!
                        respond
                            200
                            (GameSnapshot.ofGame gameId record.WhitePlayerId record.BlackPlayerId record.State)
                            ctx
                | None -> return! refuse 404 "Game not found" ctx
            }
