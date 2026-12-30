namespace ChessPlatform.Client

open System
open System.Diagnostics
open System.Net.Http
open System.Text
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open Microsoft.AspNetCore.SignalR
open Microsoft.AspNetCore.SignalR.Client
open Microsoft.Extensions.DependencyInjection
open ChessPlatform.Contracts

type private ReconnectPolicy() =
    let delays = [|
        TimeSpan.Zero
        TimeSpan.FromSeconds 1.0
        TimeSpan.FromSeconds 2.0
        TimeSpan.FromSeconds 3.0
        TimeSpan.FromSeconds 5.0
    |]

    interface IRetryPolicy with
        member _.NextRetryDelay(context: RetryContext) =
            let index = min (int context.PreviousRetryCount) (delays.Length - 1)
            Nullable delays[index]

type Live(origin: string) =
    let http = new HttpClient (Timeout = TimeSpan.FromSeconds 10.0)
    let mutable dispatch: Msg -> unit = ignore
    let mutable connection: HubConnection option = None
    let mutable currentGame: string option = None
    let mutable ping: CancellationTokenSource option = None

    let stopPing () =
        match ping with
        | Some source ->
            source.Cancel ()
            source.Dispose ()
            ping <- None
        | None -> ()

    let join (hub: HubConnection) =
        task {
            match currentGame with
            | Some gameId ->
                try
                    do! hub.InvokeAsync (HubMethods.JoinGame, box gameId)
                with _ ->
                    ()
            | None -> ()
        }

    let ready = TaskCompletionSource<HubConnection> ()

    let enter (snapshot: GameSnapshot) =
        task {
            currentGame <- Some snapshot.GameId
            let! hub = ready.Task
            do! hub.InvokeAsync (HubMethods.JoinGame, box snapshot.GameId)
            dispatch (GameStarted (Ok (Model.fromSnapshot snapshot)))
        }

    let startPing (hub: HubConnection) =
        stopPing ()
        let source = new CancellationTokenSource ()
        ping <- Some source

        task {
            try
                while not source.IsCancellationRequested && hub.State = HubConnectionState.Connected do
                    let clock = Stopwatch.StartNew ()

                    try
                        do! hub.InvokeAsync (HubMethods.Ping)
                        clock.Stop ()
                        dispatch (LatencyMeasured (int clock.ElapsedMilliseconds))
                    with _ ->
                        ()

                    do! Task.Delay (3000, source.Token)
            with
            | :? OperationCanceledException
            | :? ObjectDisposedException -> ()
        }
        |> ignore

    let failureText (error: exn) =
        let inner = error.GetBaseException ()

        if inner.Message = error.Message then
            error.Message
        else
            $"{error.Message} ({inner.Message})"

    let build () =
        HubConnectionBuilder()
            .WithUrl(origin + "/hubs/game")
            .AddJsonProtocol(fun (protocol: JsonHubProtocolOptions) ->
                protocol.PayloadSerializerOptions <- Json.options
            )
            .WithAutomaticReconnect(ReconnectPolicy ())
            .Build ()

    member _.Start(dispatcher: Msg -> unit) =
        dispatch <- dispatcher

        if connection.IsNone then
            let hub = build ()

            hub.On<GameSnapshot> (HubMethods.MovePlayed, fun snapshot -> dispatch (SnapshotReceived snapshot))
            |> ignore

            hub.add_Reconnecting (fun (_: exn) ->
                stopPing ()
                dispatch (ConnectionChanged Reconnecting)
                Task.CompletedTask
            )
            |> ignore

            hub.add_Reconnected (fun (_: string) ->
                task {
                    do! join hub
                    dispatch (ConnectionChanged Connected)
                    startPing hub
                }
            )
            |> ignore

            hub.add_Closed (fun (_: exn) ->
                stopPing ()
                dispatch (ConnectionChanged Disconnected)
                Task.CompletedTask
            )
            |> ignore

            connection <- Some hub

            task {
                let mutable connected = false

                while not connected do
                    dispatch (ConnectionChanged Connecting)

                    try
                        do! hub.StartAsync ()
                        dispatch (ConnectionChanged Connected)
                        do! join hub
                        startPing hub
                        ready.TrySetResult hub |> ignore
                        connected <- true
                    with _ ->
                        dispatch (ConnectionChanged Disconnected)
                        do! Task.Delay 2000
            }
            |> ignore

    member _.PlayComputer(playerId: string) =
        task {
            try
                let gameId = "game_" + Guid.NewGuid().ToString("N").Substring (0, 12)

                let request: CreateGameRequest = {
                    WhitePlayerId = playerId
                    BlackPlayerId = "computer"
                }

                let body = JsonSerializer.Serialize (request, Json.options)
                use content = new StringContent (body, Encoding.UTF8, "application/json")
                let! response = http.PostAsync (origin + "/api/games/" + gameId + "/create", content)
                let! text = response.Content.ReadAsStringAsync ()

                if not response.IsSuccessStatusCode then
                    dispatch (Failed $"The server answered {int response.StatusCode}: {text}")
                else
                    match JsonSerializer.Deserialize<GameSnapshot> (text, Json.options) |> Option.ofObj with
                    | None -> dispatch (Failed "The server sent a game that eclair cannot read.")
                    | Some snapshot -> do! enter snapshot
            with error ->
                dispatch (Failed $"Could not start a game against the computer: {failureText error}")
        }
        |> ignore

    member _.OpenGame(gameId: string) =
        task {
            try
                let! response = http.GetAsync (origin + "/api/games/" + Uri.EscapeDataString gameId)
                use response = response
                let! text = response.Content.ReadAsStringAsync ()

                if not response.IsSuccessStatusCode then
                    dispatch (
                        Failed $"The server answered {int response.StatusCode} while loading game {gameId}: {text}"
                    )
                else
                    match JsonSerializer.Deserialize<GameSnapshot> (text, Json.options) |> Option.ofObj with
                    | None -> dispatch (Failed "The server sent a game that eclair cannot read.")
                    | Some snapshot -> do! enter snapshot
            with error ->
                dispatch (Failed $"Could not open game {gameId}: {failureText error}")
        }
        |> ignore

    member _.SubmitMove (gameId: string) (playerId: string) (move: CoordinateMove) =
        task {
            try
                use request =
                    new HttpRequestMessage (HttpMethod.Post, origin + "/api/games/" + gameId + "/move")

                request.Headers.Add ("X-User-Id", playerId)
                let body = JsonSerializer.Serialize (move, Json.options)
                request.Content <- new StringContent (body, Encoding.UTF8, "application/json")
                let! response = http.SendAsync request
                use response = response
                let! text = response.Content.ReadAsStringAsync ()

                if not response.IsSuccessStatusCode then
                    dispatch (Failed $"The move was refused ({int response.StatusCode}): {text}")
            with error ->
                dispatch (Failed $"Could not send the move: {failureText error}")
        }
        |> ignore

    member _.LeaveGame() = currentGame <- None
