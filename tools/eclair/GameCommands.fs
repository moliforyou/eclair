module GameCommands

open System
open System.IO
open System.Net.Http
open System.Text
open System.Text.Json
open System.Threading.Tasks
open Microsoft.AspNetCore.SignalR.Client
open Game

[<NoEquality; NoComparison>]
type Io = {
    Out: TextWriter
    Err: TextWriter
    Json: bool
    Command: string
}

let private baseUrl = "http://localhost:5000"

type private Reply =
    | Answered of status: int * body: string
    | Unreachable of reason: string

let private send (method: HttpMethod) path player (body: string option) =
    use http = new HttpClient (Timeout = TimeSpan.FromSeconds 10.0)
    use request = new HttpRequestMessage (method, baseUrl + path)

    player
    |> Option.iter (fun (id: string) -> request.Headers.Add ("X-User-Id", id))

    body
    |> Option.iter (fun json -> request.Content <- new StringContent (json, Encoding.UTF8, "application/json"))

    try
        use response = http.Send request
        Answered (int response.StatusCode, response.Content.ReadAsStringAsync().GetAwaiter().GetResult ())
    with
    | :? HttpRequestException as error -> Unreachable (error.Message.TrimEnd '.')
    | :? TaskCanceledException -> Unreachable "no answer within 10 s"

let private unreachable reason =
    $"nothing answers on {baseUrl} ({reason})", "Run ./eclair run, or ./eclair env doctor to see what is missing."

let private refused status (body: string) fix =
    let error =
        parseJson body
        |> Option.bind errorText
        |> Option.defaultValue (if body.Length = 0 then "no body" else body)

    $"the server answered {status}: {error}", fix

let private noGame = "No game has that id. Create one with ./eclair game new."

let private serverSide = "Read .eclair/runner.log for the server's side."

let private problem outcome =
    match outcome with
    | Error (problem: string, _) -> Some problem
    | Ok _ -> None

let private fix outcome =
    match outcome with
    | Error (_, fix: string) -> Some fix
    | Ok _ -> None

let private exitCode outcome = if Result.isOk outcome then 0 else 1

let private complain io outcome =
    match outcome with
    | Error (problem, fix) -> io.Err.WriteLine $"{io.Command}: {problem}. {fix}"
    | Ok _ -> ()

let private log io = if io.Json then io.Err else io.Out

let private postMove gameId move player =
    match send HttpMethod.Post $"/api/games/{gameId}/move" (Some player) (Some (moveBody move)) with
    | Answered (200, body) -> Ok (parseJson body |> Option.bind readFen)
    | Answered (404, body) -> Error (refused 404 body noGame)
    | Answered (status, body) ->
        Error (refused status body $"Run ./eclair game show {gameId} to see the position and whose turn it is.")
    | Unreachable reason -> Error (unreachable reason)

let private fetch gameId =
    match send HttpMethod.Get $"/api/games/{gameId}" None None with
    | Answered (200, body) ->
        match
            parseJson body
            |> Option.bind (fun node -> readSnapshot node |> Option.map (fun read -> node, read))
        with
        | Some read -> Ok read
        | None ->
            Error (
                $"the server sent a game that eclair cannot read: {body}",
                "Update the field paths in tools/eclair/Game.fs to match the server."
            )
    | Answered (404, body) -> Error (refused 404 body noGame)
    | Answered (status, body) -> Error (refused status body serverSide)
    | Unreachable reason -> Error (unreachable reason)

let newGame io white black moves =
    let gameId = Guid.NewGuid().ToString("N").Substring (0, 12)

    let created =
        match send HttpMethod.Post $"/api/games/{gameId}/create" None (Some (createBody white black)) with
        | Answered ((200 | 201), _) ->
            (log io).WriteLine $"{io.Command}: created game {gameId} (white {white}, black {black})."
            Ok ()
        | Answered (400, body) -> Error (refused 400 body "Give White and Black different player ids.")
        | Answered (status, body) -> Error (refused status body serverSide)
        | Unreachable reason -> Error (unreachable reason)

    let rec play played remaining =
        match remaining with
        | [] -> List.rev played, Ok ()
        | move :: rest ->
            let player = if played.Length % 2 = 0 then white else black

            match postMove gameId move player with
            | Ok _ -> play (move :: played) rest
            | Error (problem, fix) ->
                List.rev played,
                Error ($"move {played.Length + 1} {formatMove move} as {player} failed: {problem}", fix)

    let played, outcome =
        match created with
        | Ok () -> play [] moves
        | Error failure -> [], Error failure

    if not played.IsEmpty then
        (log io).WriteLine $"{io.Command}: played {moveList played}."

    if Result.isOk outcome then
        let next = if played.Length % 2 = 0 then white else black

        let human =
            if next <> computer then next
            elif next = white then black
            else white

        (log io).WriteLine
            $"Show it with ./eclair game show {gameId}, or play with ./eclair game move {gameId} <from><to> --as {human}."

    if io.Json then
        io.Out.WriteLine (
            JsonSerializer.Serialize {|
                command = io.Command
                gameId = if Result.isOk created then Some gameId else None
                white = white
                black = black
                moves = played |> List.map formatMove
                problem = problem outcome
                fix = fix outcome
                exitCode = exitCode outcome
            |}
        )

    complain io outcome
    exitCode outcome

let playMove io gameId move player =
    let outcome = postMove gameId move player

    match outcome with
    | Ok fen ->
        let position = fen |> Option.map (sprintf " FEN %s") |> Option.defaultValue ""
        (log io).WriteLine $"{io.Command}: played {formatMove move} as {player}.{position}"
    | Error _ -> ()

    if io.Json then
        io.Out.WriteLine (
            JsonSerializer.Serialize {|
                command = io.Command
                gameId = gameId
                move = formatMove move
                player = player
                fen = outcome |> Result.toOption |> Option.flatten
                problem = problem outcome
                fix = fix outcome
                exitCode = exitCode outcome
            |}
        )

    complain io outcome
    exitCode outcome

let show io gameId =
    let outcome = fetch gameId

    match outcome, io.Json with
    | Ok (_, snapshot), false -> describe gameId snapshot |> List.iter io.Out.WriteLine
    | _ -> ()

    if io.Json then
        io.Out.WriteLine (
            JsonSerializer.Serialize {|
                command = io.Command
                gameId = gameId
                game = outcome |> Result.toOption |> Option.map fst
                problem = problem outcome
                fix = fix outcome
                exitCode = exitCode outcome
            |}
        )

    complain io outcome
    exitCode outcome

let private stamp (time: DateTimeOffset) = time.ToString "HH:mm:ss.fff"

let private printEvent io gameId (payload: JsonElement) =
    let received = DateTimeOffset.Now
    let node = parseJson (payload.GetRawText ())

    match node |> Option.bind readSnapshot, io.Json with
    | _, true ->
        io.Out.WriteLine (
            JsonSerializer.Serialize {|
                event = "MovePlayed"
                gameId = gameId
                receivedAt = received
                game = node
            |}
        )
    | Some snapshot, false -> io.Out.WriteLine $"{stamp received} {describeEvent snapshot}"
    | None, false ->
        io.Err.WriteLine $"{io.Command}: a MovePlayed event has a shape eclair cannot read: {payload.GetRawText ()}"

let watch io (gameId: string) =
    let finished = TaskCompletionSource<Result<unit, string * string>> ()

    use _ =
        Console.CancelKeyPress.Subscribe (fun e ->
            e.Cancel <- true
            finished.TrySetResult (Ok ()) |> ignore
        )

    let connection = HubConnectionBuilder().WithUrl($"{baseUrl}/hubs/game").Build ()

    use _ =
        connection.On<JsonElement> ("MovePlayed", Action<JsonElement> (printEvent io gameId))

    connection.add_Closed (fun (error: exn | null) ->
        let reason =
            error
            |> Option.ofObj
            |> Option.map _.Message.TrimEnd('.')
            |> Option.defaultValue "the server closed it"

        finished.TrySetResult (Error ($"the connection to the hub closed ({reason})", "Run ./eclair env doctor."))
        |> ignore

        Task.CompletedTask
    )

    let outcome =
        try
            connection.StartAsync().GetAwaiter().GetResult ()
            connection.InvokeAsync("JoinGame", box gameId).GetAwaiter().GetResult ()

            fetch gameId
            |> Result.bind (fun (_, snapshot) ->
                (log io).WriteLine
                    $"{io.Command}: watching game {gameId} on {baseUrl}/hubs/game. Press Ctrl-C to stop."

                (log io).WriteLine $"{stamp DateTimeOffset.Now} now: {describeEvent snapshot}"

                finished.Task.GetAwaiter().GetResult ()
            )
        with :? HttpRequestException as error ->
            Error (unreachable (error.Message.TrimEnd '.'))

    connection.DisposeAsync().AsTask().GetAwaiter().GetResult ()

    if io.Json then
        io.Out.WriteLine (
            JsonSerializer.Serialize {|
                command = io.Command
                gameId = gameId
                problem = problem outcome
                fix = fix outcome
                exitCode = exitCode outcome
            |}
        )

    complain io outcome
    exitCode outcome
