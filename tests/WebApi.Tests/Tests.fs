module Tests

open System
open System.Net
open System.Net.Http
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open Expecto
open Microsoft.AspNetCore.Http.Connections
open Microsoft.AspNetCore.Http.Connections.Client
open Microsoft.AspNetCore.SignalR
open Microsoft.AspNetCore.SignalR.Client
open Microsoft.Extensions.Logging.Abstractions
open Microsoft.AspNetCore.Hosting
open Microsoft.AspNetCore.Mvc.Testing
open Microsoft.AspNetCore.TestHost
open Microsoft.Extensions.DependencyInjection
open ChessPlatform.Domain
open ChessPlatform.Application
open ChessPlatform.Contracts
open ChessPlatform.WebApi

type MockRepo(initialState: GameRecord option, saveResult: Result<unit, SaveGameError>) =
    interface IGameRepository with
        member _.LoadGame _ = async { return initialState }
        member _.SaveGame(_, _) = async { return saveResult }
        member _.CreateGame _ = async { return Ok () }

type IntegrationRepo(initialRecord: GameRecord) =
    let mutable current = initialRecord

    interface IGameRepository with
        member _.LoadGame _ = async { return Some current }

        member _.SaveGame(record, _) =
            async {
                current <- record
                return Ok ()
            }

        member _.CreateGame record =
            async {
                current <- record
                return Ok ()
            }

type ConflictingCreateRepo(existing: GameRecord) =
    let mutable saved = None
    member _.Saved = saved

    interface IGameRepository with
        member _.LoadGame _ = async { return Some existing }

        member _.SaveGame(record, expectedVersion) =
            async {
                saved <- Some (record, expectedVersion)
                return Ok ()
            }

        member _.CreateGame _ =
            async { return Error SaveGameError.ConcurrencyConflict }

type MockBus() =
    let mutable enqueued = []
    let mutable dequeued = []
    let mutable gameUpdates = []
    member _.Enqueued = enqueued
    member _.Dequeued = dequeued
    member _.GameUpdates = gameUpdates

    interface IMessageBus with
        member _.PublishMovePlayed(_, _) = async { () }

        member _.PublishGameUpdated gameId =
            async { gameUpdates <- gameId :: gameUpdates }

        member _.EnqueueMatchmaking(user, elo) =
            async { enqueued <- (user, elo) :: enqueued }

        member _.SubscribeMovePlayed _ =
            async {
                return
                    { new System.IDisposable with
                        member _.Dispose() = ()
                    }
            }

        member _.PublishMatchFound(_, _, _) = async { () }

        member _.SubscribeMatchFound _ =
            async {
                return
                    { new System.IDisposable with
                        member _.Dispose() = ()
                    }
            }

        member _.DequeueMatchmakingPair() = async { return None }

        member _.RemoveFromMatchmakingQueue user = async { dequeued <- user :: dequeued }


type AppFactory(repo: IGameRepository, ?bus: IMessageBus) =
    inherit WebApplicationFactory<Program.Marker>()

    let bus = defaultArg bus (MockBus () :> IMessageBus)

    override this.ConfigureWebHost(builder) =
        builder.UseSolutionRelativeContentRoot ("src/backend/WebApi") |> ignore

        builder.ConfigureServices (fun services ->
            services.AddSingleton<IGameRepository> (fun _ -> repo) |> ignore
            services.AddSingleton<IMessageBus> (fun _ -> bus) |> ignore
        )
        |> ignore

let square file rank : Square = { File = file; Rank = rank }

let coordinateMove (fromFile, fromRank) (toFile, toRank) : CoordinateMove = {
    From = square fromFile fromRank
    To = square toFile toRank
    Promotion = None
}

let e2e4 = coordinateMove (4, 1) (4, 3)
let e7e5 = coordinateMove (4, 6) (4, 4)

let startFen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1"

let newRecord gameId = {
    GameId = gameId
    State = Game.newGame ()
    WhitePlayerId = "w1"
    BlackPlayerId = "b1"
}

let jsonBody (json: string) =
    new StringContent (json, Text.Encoding.UTF8, "application/json") :> HttpContent

let contractBody (body: 'T) =
    jsonBody (JsonSerializer.Serialize (body, Json.options))

let send (client: HttpClient) (verb: HttpMethod) (path: string) (player: string option) (body: HttpContent option) =
    let request = new HttpRequestMessage (verb, path)
    player |> Option.iter (fun id -> request.Headers.Add ("X-User-Id", id))
    body |> Option.iter (fun content -> request.Content <- content)
    client.SendAsync request

let postMove client gameId player (move: CoordinateMove) =
    send client HttpMethod.Post $"/api/games/{gameId}/move" (Some player) (Some (contractBody move))

let read<'T when 'T: not null and 'T: not struct> (response: HttpResponseMessage) =
    task {
        let! body = response.Content.ReadAsStringAsync ()

        match JsonSerializer.Deserialize<'T> (body, Json.options) with
        | null -> return failtest $"the body is JSON null: {body}"
        | read -> return read
    }

let expectStatus (response: HttpResponseMessage) status =
    task {
        let! body = response.Content.ReadAsStringAsync ()
        Expect.equal response.StatusCode status $"status, with body: {body}"
    }

let expectError (response: HttpResponseMessage) status (text: string) =
    task {
        do! expectStatus response status
        let! error = read<ErrorBody> response
        Expect.stringContains error.Error text "error text"
    }

let expectEmpty (response: HttpResponseMessage) =
    task {
        let! body = response.Content.ReadAsStringAsync ()
        Expect.equal body "" "body"
    }

[<Tests>]
let tests =
    testList "WebApi HTTP E2E Tests" [

        testTask "POST /api/games/{id}/move - 200 OK with the new FEN on a valid move" {
            let client =
                (new AppFactory (MockRepo (Some (newRecord "game1"), Ok ()))).CreateClient ()

            let! (response: HttpResponseMessage) = postMove client "game1" "w1" e2e4

            do! expectStatus response HttpStatusCode.OK
            let! (accepted: MoveAccepted) = read<MoveAccepted> response

            Expect.equal accepted.Fen "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq e3 0 1" "FEN after 1. e4"
        }

        testTask "POST /api/games/{id}/move - 404 Not Found if game missing" {
            let client = (new AppFactory (MockRepo (None, Ok ()))).CreateClient ()

            let! (response: HttpResponseMessage) = postMove client "game1" "w1" e2e4

            do! expectError response HttpStatusCode.NotFound "Game not found"
        }

        testTask "POST /api/games/{id}/move - 400 Bad Request on invalid domain move" {
            let client =
                (new AppFactory (MockRepo (Some (newRecord "game1"), Ok ()))).CreateClient ()

            let! (response: HttpResponseMessage) = postMove client "game1" "w1" (coordinateMove (4, 1) (4, 4))

            do! expectError response HttpStatusCode.BadRequest "No legal move matches the request"
        }

        testTask "POST /api/games/{id}/move - 409 Conflict on OCC failure" {
            let repo =
                MockRepo (Some (newRecord "game1"), Error SaveGameError.ConcurrencyConflict)

            let client = (new AppFactory (repo)).CreateClient ()

            let! (response: HttpResponseMessage) = postMove client "game1" "w1" e2e4

            do! expectError response HttpStatusCode.Conflict "Concurrency conflict"
        }

        testTask "POST /api/games/{id}/move - Multi-move game integration flow" {
            let client =
                (new AppFactory (IntegrationRepo (newRecord "game_int_1"))).CreateClient ()

            let! (white: HttpResponseMessage) = postMove client "game_int_1" "w1" e2e4
            do! expectStatus white HttpStatusCode.OK
            let! (black: HttpResponseMessage) = postMove client "game_int_1" "b1" e7e5
            do! expectStatus black HttpStatusCode.OK

            let! (response: HttpResponseMessage) = send client HttpMethod.Get "/api/games/game_int_1" None None
            do! expectStatus response HttpStatusCode.OK
            let! (snapshot: GameSnapshot) = read<GameSnapshot> response

            Expect.equal
                snapshot
                {
                    GameId = "game_int_1"
                    Fen = "rnbqkbnr/pppp1ppp/8/4p3/4P3/8/PPPP1PPP/RNBQKBNR w KQkq e6 0 2"
                    Turn = White
                    WhitePlayerId = "w1"
                    BlackPlayerId = "b1"
                    Moves = [ e2e4; e7e5 ]
                    Status = GameStatus.InProgress
                }
                "snapshot after 1. e4 e5"
        }

        testTask "GET /api/games/{id} - checkmate is a union case on the wire" {
            let client =
                (new AppFactory (IntegrationRepo (newRecord "fools_mate"))).CreateClient ()

            for player, move in
                [
                    "w1", coordinateMove (5, 1) (5, 2)
                    "b1", e7e5
                    "w1", coordinateMove (6, 1) (6, 3)
                    "b1", coordinateMove (3, 7) (7, 3)
                ] do
                let! (response: HttpResponseMessage) = postMove client "fools_mate" player move
                do! expectStatus response HttpStatusCode.OK

            let! (response: HttpResponseMessage) = send client HttpMethod.Get "/api/games/fools_mate" None None
            let! (body: string) = response.Content.ReadAsStringAsync ()
            let! (snapshot: GameSnapshot) = read<GameSnapshot> response

            Expect.equal snapshot.Status (GameStatus.Checkmate Black) "status"
            Expect.stringContains body "\"status\":{\"case\":\"Checkmate\",\"winner\":\"Black\"}" "status on the wire"
        }

        testTask "POST /api/games/{id}/move - 400 Bad Request on out-of-bounds coordinates" {
            let client =
                (new AppFactory (MockRepo (Some (newRecord "game1"), Ok ()))).CreateClient ()

            let! (response: HttpResponseMessage) = postMove client "game1" "w1" (coordinateMove (10, 1) (4, -5))

            do! expectError response HttpStatusCode.BadRequest "Coordinates must be between 0 and 7"
        }

        testTask "POST /api/games/{id}/move - 400 Bad Request on invalid promotion piece" {
            let client =
                (new AppFactory (MockRepo (Some (newRecord "game1"), Ok ()))).CreateClient ()

            let! (response: HttpResponseMessage) =
                send
                    client
                    HttpMethod.Post
                    "/api/games/game1/move"
                    (Some "w1")
                    (Some (jsonBody """{"from":{"file":4,"rank":1},"to":{"file":4,"rank":3},"promotion":"Emperor"}"""))

            do! expectError response HttpStatusCode.BadRequest "Emperor"
        }

        testList "POST /api/games/{id}/move - 400 Bad Request on a malformed body" [
            for name, json in
                [
                    "not JSON", "e2e4"
                    "an empty body", ""
                    "a missing field", """{"from":{"file":4,"rank":1},"to":{"file":4,"rank":3}}"""
                    "the old row and column shape", """{"FromRow":1,"FromCol":4,"ToRow":3,"ToCol":4,"Promotion":""}"""
                    "a square that is not a number",
                    """{"from":{"file":"e","rank":1},"to":{"file":4,"rank":3},"promotion":null}"""
                ] do
                testTask name {
                    let client =
                        (new AppFactory (MockRepo (Some (newRecord "game1"), Ok ()))).CreateClient ()

                    let! (response: HttpResponseMessage) =
                        send client HttpMethod.Post "/api/games/game1/move" (Some "w1") (Some (jsonBody json))

                    do! expectError response HttpStatusCode.BadRequest "Malformed request body"
                }
        ]

        testTask "POST /api/games/{id}/move - 400 when X-User-Id header is missing" {
            let client =
                (new AppFactory (MockRepo (Some (newRecord "game1"), Ok ()))).CreateClient ()

            let! (response: HttpResponseMessage) =
                send client HttpMethod.Post "/api/games/game1/move" None (Some (contractBody e2e4))

            do! expectError response HttpStatusCode.BadRequest "Not your turn"
        }

        testTask "POST /api/games/{id}/create - 201 Created with the new game, and publishes GameUpdated" {
            let (bus: MockBus) = MockBus ()
            let client = (new AppFactory (MockRepo (None, Ok ()), bus)).CreateClient ()

            let request: CreateGameRequest = {
                WhitePlayerId = "w1"
                BlackPlayerId = "computer"
            }

            let! (response: HttpResponseMessage) =
                send client HttpMethod.Post "/api/games/game_new/create" None (Some (contractBody request))

            do! expectStatus response HttpStatusCode.Created
            let! (snapshot: GameSnapshot) = read<GameSnapshot> response

            Expect.equal
                snapshot
                {
                    GameId = "game_new"
                    Fen = startFen
                    Turn = White
                    WhitePlayerId = "w1"
                    BlackPlayerId = "computer"
                    Moves = []
                    Status = GameStatus.InProgress
                }
                "new game"

            Expect.equal bus.GameUpdates [ "game_new" ] "Should publish GameUpdated for the new game"
        }

        testTask "POST /api/games/{id}/create - 200 resets an existing game" {
            let existing = {
                newRecord "game_existing" with
                    State = { Game.newGame () with Version = 5 }
                    WhitePlayerId = "old_w"
                    BlackPlayerId = "old_b"
            }

            let repo = ConflictingCreateRepo (existing)
            let (bus: MockBus) = MockBus ()
            let client = (new AppFactory (repo, bus)).CreateClient ()

            let request: CreateGameRequest = {
                WhitePlayerId = "new_w"
                BlackPlayerId = "computer"
            }

            let! (response: HttpResponseMessage) =
                send client HttpMethod.Post "/api/games/game_existing/create" None (Some (contractBody request))

            do! expectStatus response HttpStatusCode.OK
            let! (snapshot: GameSnapshot) = read<GameSnapshot> response

            Expect.equal
                (snapshot.WhitePlayerId, snapshot.BlackPlayerId, snapshot.Fen, snapshot.Moves)
                ("new_w", "computer", startFen, [])
                "the reset game"

            Expect.equal bus.GameUpdates [ "game_existing" ] "Should publish GameUpdated for the reset game"

            match repo.Saved with
            | Some (record, expectedVersion) ->
                Expect.equal record.WhitePlayerId "new_w" "Reset should apply the new white player"
                Expect.equal expectedVersion 5 "Reset should use the existing version for OCC"
            | None -> failtest "Reset should have saved the game"
        }

        testTask "POST /api/games/{id}/create - 400 Bad Request if White and Black players are the same" {
            let client = (new AppFactory (MockRepo (None, Ok ()))).CreateClient ()

            let request: CreateGameRequest = {
                WhitePlayerId = "playerA"
                BlackPlayerId = "playerA"
            }

            let! (response: HttpResponseMessage) =
                send client HttpMethod.Post "/api/games/game123/create" None (Some (contractBody request))

            do! expectError response HttpStatusCode.BadRequest "White and Black players must be different"
        }

        testTask "POST /api/games/{id}/create - 400 Bad Request on a malformed body" {
            let client = (new AppFactory (MockRepo (None, Ok ()))).CreateClient ()

            let! (response: HttpResponseMessage) =
                send client HttpMethod.Post "/api/games/game123/create" None (Some (jsonBody """{"white":"a"}"""))

            do! expectError response HttpStatusCode.BadRequest "Malformed request body"
        }

        testTask "GET /api/games/{id} - 404 when the game does not exist" {
            let client = (new AppFactory (MockRepo (None, Ok ()))).CreateClient ()

            let! (response: HttpResponseMessage) = send client HttpMethod.Get "/api/games/missing_game" None None

            do! expectError response HttpStatusCode.NotFound "Game not found"
        }

        testTask "POST /api/matchmaking - 202 Accepted and queues player" {
            let (bus: MockBus) = MockBus ()
            let client = (new AppFactory (MockRepo (None, Ok ()), bus)).CreateClient ()

            let! (response: HttpResponseMessage) =
                send client HttpMethod.Post "/api/matchmaking" (Some "player123") (Some (contractBody { Elo = 1600 }))

            do! expectStatus response HttpStatusCode.Accepted
            do! expectEmpty response
            Expect.equal bus.Enqueued [ ("player123", 1600) ] "Should have enqueued player123 with ELO 1600"
        }

        testTask "POST /api/matchmaking - 400 Bad Request on a malformed body" {
            let (bus: MockBus) = MockBus ()
            let client = (new AppFactory (MockRepo (None, Ok ()), bus)).CreateClient ()

            let! (response: HttpResponseMessage) =
                send client HttpMethod.Post "/api/matchmaking" (Some "player123") (Some (jsonBody """{"elo":"high"}"""))

            do! expectError response HttpStatusCode.BadRequest "Malformed request body"
            Expect.equal bus.Enqueued [] "Should not enqueue anyone"
        }

        testTask "DELETE /api/matchmaking - 200 OK and dequeues player when X-User-Id present" {
            let (bus: MockBus) = MockBus ()
            let client = (new AppFactory (MockRepo (None, Ok ()), bus)).CreateClient ()

            let! (response: HttpResponseMessage) =
                send client HttpMethod.Delete "/api/matchmaking" (Some "player123") None

            do! expectStatus response HttpStatusCode.OK
            do! expectEmpty response
            Expect.equal bus.Dequeued [ "player123" ] "Should have dequeued player123"
        }

        testTask "DELETE /api/matchmaking - 400 Bad Request when X-User-Id header is missing" {
            let client = (new AppFactory (MockRepo (None, Ok ()))).CreateClient ()

            let! (response: HttpResponseMessage) = send client HttpMethod.Delete "/api/matchmaking" None None

            do! expectError response HttpStatusCode.BadRequest "Missing X-User-Id header"
        }
    ]

type SubscribingBus() =
    let mutable moveHandler: (string -> Async<unit>) option = None
    let mutable matchHandler: (string * string * string -> Async<unit>) option = None
    member _.MoveHandler = moveHandler
    member _.MatchHandler = matchHandler

    interface IMessageBus with
        member _.PublishMovePlayed(gameId, _) =
            moveHandler
            |> Option.map (fun handle -> handle gameId)
            |> Option.defaultValue (async { () })

        member _.PublishGameUpdated _ = async { () }
        member _.EnqueueMatchmaking(_, _) = async { () }

        member _.SubscribeMovePlayed h =
            async {
                moveHandler <- Some h

                return
                    { new System.IDisposable with
                        member _.Dispose() = ()
                    }
            }

        member _.PublishMatchFound(gameId, white, black) =
            matchHandler
            |> Option.map (fun handle -> handle (gameId, white, black))
            |> Option.defaultValue (async { () })

        member _.SubscribeMatchFound h =
            async {
                matchHandler <- Some h

                return
                    { new System.IDisposable with
                        member _.Dispose() = ()
                    }
            }

        member _.DequeueMatchmakingPair() = async { return None }

        member _.RemoveFromMatchmakingQueue _ = async { () }


type RecordingHubContext() =
    let mutable sent: (string * string) list = []

    let proxy target =
        { new IClientProxy with
            member _.SendCoreAsync(method, _args, _ct) =
                sent <- (target, method) :: sent
                Task.CompletedTask
        }

    member _.Sent = List.rev sent

    interface IHubContext<GameHub> with
        member _.Clients =
            { new IHubClients with
                member _.All = proxy "all"
                member _.AllExcept _ = proxy "all-except"
                member _.Client(id: string) : IClientProxy = proxy ("client:" + id)
                member _.Clients _ = proxy "clients"
                member _.Group name = proxy ("group:" + name)
                member _.GroupExcept(name, _) = proxy ("group-except:" + name)
                member _.Groups _ = proxy "groups"
                member _.User id = proxy ("user:" + id)
                member _.Users _ = proxy "users"
            }

        member _.Groups =
            { new IGroupManager with
                member _.AddToGroupAsync(_, _, _) = Task.CompletedTask
                member _.RemoveFromGroupAsync(_, _, _) = Task.CompletedTask
            }

let waitFor (predicate: unit -> bool) =
    task {
        let mutable tries = 0

        while not (predicate ()) && tries < 200 do
            do! Task.Delay 10
            tries <- tries + 1
    }

let connectToHub (factory: AppFactory) =
    task {
        let server = factory.Server

        let connection =
            HubConnectionBuilder()
                .WithUrl(
                    Uri (server.BaseAddress, "/hubs/game"),
                    fun (options: HttpConnectionOptions) ->
                        options.Transports <- HttpTransportType.LongPolling

                        options.HttpMessageHandlerFactory <-
                            Func<HttpMessageHandler, HttpMessageHandler> (fun _ -> server.CreateHandler ())
                )
                .AddJsonProtocol(fun protocol -> protocol.PayloadSerializerOptions <- Json.options)
                .Build ()

        do! connection.StartAsync ()
        return connection
    }

let receive<'T> (connection: HubConnection) (methodName: string) =
    let received = TaskCompletionSource<'T> ()

    connection.On<'T> (methodName, fun (message: 'T) -> received.TrySetResult message |> ignore)
    |> ignore

    received.Task.WaitAsync (TimeSpan.FromSeconds 10.0)

[<Tests>]
let broadcasterTests =
    testList "Broadcaster Tests" [
        testTask "a move played over HTTP reaches a hub client in the game group as a GameSnapshot" {
            let bus = SubscribingBus ()
            let factory = new AppFactory (IntegrationRepo (newRecord "g1"), bus)
            let client = factory.CreateClient ()
            do! waitFor (fun () -> Option.isSome bus.MoveHandler)

            let! (watcher: HubConnection) = connectToHub factory
            let movePlayed = receive<GameSnapshot> watcher HubMethods.MovePlayed
            do! watcher.InvokeAsync (HubMethods.JoinGame, box "g1")

            let! (response: HttpResponseMessage) = postMove client "g1" "w1" e2e4
            do! expectStatus response HttpStatusCode.OK
            let! (snapshot: GameSnapshot) = movePlayed

            Expect.equal
                snapshot
                {
                    GameId = "g1"
                    Fen = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq e3 0 1"
                    Turn = Black
                    WhitePlayerId = "w1"
                    BlackPlayerId = "b1"
                    Moves = [ e2e4 ]
                    Status = GameStatus.InProgress
                }
                "MovePlayed payload"

            do! watcher.DisposeAsync ()
        }

        testTask "MatchFound reaches each player's lobby group with that player's colour" {
            let bus = SubscribingBus ()
            let factory = new AppFactory (MockRepo (None, Ok ()), bus)
            let! (white: HubConnection) = connectToHub factory
            let! (black: HubConnection) = connectToHub factory
            do! waitFor (fun () -> Option.isSome bus.MatchHandler)

            let toWhite = receive<MatchFound> white HubMethods.MatchFound
            let toBlack = receive<MatchFound> black HubMethods.MatchFound
            do! white.InvokeAsync (HubMethods.JoinLobby, box "w1")
            do! black.InvokeAsync (HubMethods.JoinLobby, box "b1")

            do! (bus :> IMessageBus).PublishMatchFound ("g1", "w1", "b1")

            let expected: MatchFound = {
                GameId = "g1"
                YourColor = White
                WhitePlayerId = "w1"
                BlackPlayerId = "b1"
            }

            let! (whiteMatch: MatchFound) = toWhite
            let! (blackMatch: MatchFound) = toBlack
            Expect.equal whiteMatch expected "white's MatchFound"
            Expect.equal blackMatch { expected with YourColor = Black } "black's MatchFound"

            do! white.DisposeAsync ()
            do! black.DisposeAsync ()
        }

        testTask "the hub answers Ping" {
            let factory = new AppFactory (MockRepo (None, Ok ()))
            let! (connection: HubConnection) = connectToHub factory

            do! connection.InvokeAsync(HubMethods.Ping).WaitAsync (TimeSpan.FromSeconds 10.0)

            do! connection.DisposeAsync ()
        }

        testTask "SignalRMoveBroadcaster sends nothing when the game is missing" {
            let repo = MockRepo (None, Ok ())
            let bus = SubscribingBus ()
            let hub = RecordingHubContext ()

            let broadcaster =
                new SignalRMoveBroadcaster (NullLogger<SignalRMoveBroadcaster>.Instance, repo, bus, hub)

            do! broadcaster.StartAsync CancellationToken.None
            do! waitFor (fun () -> Option.isSome bus.MoveHandler)

            let handler =
                Expect.wantSome bus.MoveHandler "The broadcaster should subscribe to moves"

            do! Async.StartAsTask (handler "ghost-game")

            Expect.equal hub.Sent [] "Should not broadcast anything for an unknown game"

            do! broadcaster.StopAsync CancellationToken.None
        }
    ]

let productionClient () =
    (new AppFactory (MockRepo (None, Ok ())))
        .WithWebHostBuilder(fun builder -> builder.UseEnvironment "Production" |> ignore)
        .CreateClient ()

let isIndexHtml (response: HttpResponseMessage) =
    task {
        let! body = response.Content.ReadAsStringAsync ()

        return
            response.StatusCode = HttpStatusCode.OK
            && body.Contains "_framework/blazor.webassembly.js"
    }

[<Tests>]
let hostingTests =
    testList "Client hosting in Production" [
        testTask "GET / and a client route serve the client's index.html" {
            let client = productionClient ()

            for path in [ "/"; "/games/abc" ] do
                let! (response: HttpResponseMessage) = client.GetAsync path
                let! served = isIndexHtml response
                Expect.isTrue served $"GET {path} should serve index.html, got {response.StatusCode}"
        }

        testTask "GET /api/unknown and /hubs/unknown are 404s, not index.html" {
            let client = productionClient ()

            for path in [ "/api/unknown"; "/hubs/unknown" ] do
                let! (response: HttpResponseMessage) = client.GetAsync path
                Expect.equal response.StatusCode HttpStatusCode.NotFound $"GET {path}"
        }

        testTask "POST /hubs/game/negotiate is answered by the hub, not index.html" {
            let client = productionClient ()

            let! (response: HttpResponseMessage) = client.PostAsync ("/hubs/game/negotiate?negotiateVersion=1", null)

            do! expectStatus response HttpStatusCode.OK
            let! body = response.Content.ReadAsStringAsync ()
            Expect.stringContains body "availableTransports" "the hub's negotiate response"
        }
    ]

[<EntryPoint>]
let main args =
    runTestsWithCLIArgs [] args (testList "WebApi Tests" [ tests; broadcasterTests; hostingTests ])
