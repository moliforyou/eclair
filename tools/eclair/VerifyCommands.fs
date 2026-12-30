module VerifyCommands

open System
open System.Diagnostics
open System.IO
open System.Net.Http
open System.Text
open System.Threading
open Microsoft.Playwright
open Png

let baseUrl = "http://localhost:5000"
let private viewportWidth = 1280
let private viewportHeight = 800
let private timeout = 30000.0f
let private baselines = "tests/baselines"
let private diffs = ".eclair/diffs"

let private at (root: string) (relative: string) =
    if Path.IsPathRooted relative then
        relative
    else
        Path.Combine (root, relative)

let private baselinePath root state =
    at root (Path.Combine (baselines, state + ".png"))

let private diffPath root state =
    at root (Path.Combine (diffs, state + ".png"))

let private display (root: string) (path: string) =
    let relative = Path.GetRelativePath (root, path)
    if relative.StartsWith ".." then path else relative

let private firstLine (message: string) =
    message.Split ('\n') |> Array.head |> (fun line -> line.Trim ())

let private missingBrowser (message: string) =
    message.Contains ("Executable doesn't exist")
    || message.Contains ("download new browsers")
    || message.Contains ("playwright install")

/// Runs Playwright's own installer in-process, so no Node or PowerShell is needed.
let install (out: TextWriter) (err: TextWriter) : int =
    let clock = Stopwatch.StartNew ()
    let originalOut = Console.Out
    let originalErr = Console.Error

    try
        try
            Console.SetOut out
            Console.SetError err
            let exitCode = Microsoft.Playwright.Program.Main [| "install" |]

            if exitCode = 0 then
                out.WriteLine $"verify install: installed the Chromium build in {clock.Elapsed.TotalSeconds:F1} s."

                0
            else
                err.WriteLine
                    $"verify install: Playwright's installer exited {exitCode}. Check network access to the Playwright CDN, then rerun ./eclair verify install."

                1
        with :? PlaywrightException as error ->
            err.WriteLine $"verify install: {error.Message.Trim ()}"

            if missingBrowser error.Message then
                err.WriteLine "Check network access to the Playwright CDN, then rerun ./eclair verify install."

            1
    finally
        Console.SetOut originalOut
        Console.SetError originalErr

let private withBrowser (err: TextWriter) (contextCount: int) (run: IPage list -> ResizeArray<string> -> int) : int =
    try
        let playwright = Playwright.CreateAsync().GetAwaiter().GetResult ()

        let browser =
            playwright.Chromium.LaunchAsync(BrowserTypeLaunchOptions ()).GetAwaiter().GetResult ()

        let newContext () =
            let options = BrowserNewContextOptions ()
            options.ViewportSize <- ViewportSize (Width = viewportWidth, Height = viewportHeight)
            browser.NewContextAsync(options).GetAwaiter().GetResult ()

        let contexts = [ for _ in 1..contextCount -> newContext () ]

        let pages = [ for context in contexts -> context.NewPageAsync().GetAwaiter().GetResult () ]

        let errors = ResizeArray<string> ()

        for page in pages do
            page.PageError.Add (fun message -> errors.Add message)

            page.Console.Add (fun (message: IConsoleMessage) ->
                if message.Type = "error" then
                    errors.Add ("console: " + message.Text)
            )

            page.SetDefaultTimeout timeout |> ignore

        try
            run pages errors
        finally
            for context in contexts do
                context.DisposeAsync().AsTask().GetAwaiter().GetResult ()

            browser.DisposeAsync().AsTask().GetAwaiter().GetResult ()
            playwright.Dispose ()
    with error when (error :? PlaywrightException) || (error :? TimeoutException) ->
        if missingBrowser error.Message then
            err.WriteLine "verify: the Chromium browser is not installed here. Run ./eclair verify install, then rerun."
        else
            err.WriteLine $"verify: the browser failed: {firstLine error.Message}"

        1

let private withPage (err: TextWriter) (run: IPage -> ResizeArray<string> -> int) : int =
    withBrowser err 1 (fun pages errors -> run (List.head pages) errors)

let private withTwoPages (err: TextWriter) (run: IPage -> IPage -> ResizeArray<string> -> int) : int =
    withBrowser err 2 (fun pages errors -> run (List.item 0 pages) (List.item 1 pages) errors)

let private open_ (page: IPage) (path: string) =
    try
        let response = page.GotoAsync(baseUrl + path).GetAwaiter().GetResult ()

        match Option.ofObj response with
        | None -> Error "the page gave no response"
        | Some response when response.Status >= 400 -> Error $"the page answered HTTP {response.Status}"
        | Some _ -> Ok ()
    with :? PlaywrightException as error ->
        if error.Message.Contains ("net::ERR") then
            Error $"nothing answers on {baseUrl}. Run ./eclair run, or ./eclair env doctor to see what is missing"
        else
            Error (firstLine error.Message)

let private waitFor (page: IPage) (selector: string) =
    try
        page.Locator(selector).WaitForAsync().GetAwaiter().GetResult ()
        Ok ()
    with error ->
        let first = firstLine error.Message
        Error $"no visible element matches {selector} within {timeout / 1000.0f} s ({first})"

let private settle (page: IPage) =
    waitFor page "[data-testid=player-id]"
    |> Result.bind (fun () -> waitFor page "[data-testid=board]")

let private pageErrors (errors: ResizeArray<string>) =
    match List.ofSeq errors with
    | [] -> Ok ()
    | first :: _ -> Error $"the page threw a script error: {first}"

/// Screenshots compare pixel by pixel, so the state must not depend on a random player id.
let private seed = "localStorage.setItem('chess_player_id', 'player_demo')"

let private findState stateName =
    match Verify.states |> List.tryFind (fun state -> state.Name = stateName) with
    | Some state -> Ok state
    | None ->
        let names = String.concat ", " Verify.stateNames
        Error $"verify: no state is named {stateName}. Known states: {names}."

let private driveLanding (out: TextWriter) (err: TextWriter) (journeyName: string) (path: string) : int =
    let clock = Stopwatch.StartNew ()

    withPage
        err
        (fun page errors ->
            match open_ page path with
            | Error problem ->
                err.WriteLine $"verify drive {journeyName}: {problem}."
                1
            | Ok () ->
                match settle page with
                | Error problem ->
                    err.WriteLine $"verify drive {journeyName}: {problem}."
                    1
                | Ok () ->
                    let playerId =
                        page.Locator("[data-testid=player-id]").InputValueAsync().GetAwaiter().GetResult ()

                    let squares =
                        page.Locator("[data-testid=board] > div").CountAsync().GetAwaiter().GetResult ()

                    let problem =
                        if not (playerId.StartsWith "player_") || playerId.Length <> 13 then
                            Some $"the player id is \"{playerId}\", expected player_ and 6 hex digits"
                        elif squares <> 64 then
                            Some $"the board has {squares} squares, expected 64"
                        else
                            match pageErrors errors with
                            | Ok () -> None
                            | Error problem -> Some problem

                    match problem with
                    | Some problem ->
                        err.WriteLine $"verify drive {journeyName}: {problem}."
                        1
                    | None ->
                        out.WriteLine
                            $"verify drive {journeyName}: passed (player id {playerId}, 64 squares, no page errors) in {clock.Elapsed.TotalSeconds:F1} s."

                        0
        )

let private postMove (gameId: string) (playerId: string) (move: Game.MoveArg) =
    try
        use http = new HttpClient (Timeout = TimeSpan.FromSeconds 10.0)

        use request =
            new HttpRequestMessage (HttpMethod.Post, baseUrl + "/api/games/" + gameId + "/move")

        request.Headers.Add ("X-User-Id", playerId)
        request.Content <- new StringContent (Game.moveBody move, Encoding.UTF8, "application/json")
        use response = http.Send request

        let body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult ()

        if int response.StatusCode = 200 then
            Ok ()
        else
            Error $"the move API answered {int response.StatusCode}: {body}"
    with error ->
        Error $"the move API failed: {firstLine error.Message}"

let private clickProbe =
    """
async () => {
  const board = document.querySelector('[data-testid=board]');
  const square = (name) => board.querySelector(`[data-square="${name}"]`);
  const g1 = square('g1');
  const f3 = square('f3');
  if (!g1 || !f3) throw new Error('the board is missing g1 or f3');
  const nextFrame = () => new Promise((resolve) => requestAnimationFrame(resolve));
  let clickTime = 0;
  const listener = (event) => { clickTime = event.timeStamp; };
  board.addEventListener('click', listener, true);
  const waitClass = (want) => new Promise((resolve, reject) => {
    if (f3.classList.contains('legal-target') === want) { resolve(); return; }
    const started = performance.now();
    const observer = new MutationObserver(() => {
      if (f3.classList.contains('legal-target') === want) { observer.disconnect(); resolve(); }
    });
    observer.observe(f3, { attributes: true, attributeFilter: ['class'] });
    const check = () => {
      if (f3.classList.contains('legal-target') === want) { observer.disconnect(); resolve(); }
      else if (performance.now() - started > 2000) { observer.disconnect(); reject(new Error('highlight timeout')); }
      else requestAnimationFrame(check);
    };
    requestAnimationFrame(check);
  });
  const samples = [];
  for (let i = 0; i < 20; i++) {
    const highlighted = waitClass(true);
    g1.click();
    await highlighted;
    const frame = await nextFrame();
    samples.push(frame - clickTime);
    const cleared = waitClass(false);
    g1.click();
    await cleared;
  }
  board.removeEventListener('click', listener, true);
  samples.sort((a, b) => a - b);
  return (samples[9] + samples[10]) / 2;
}
"""

let private driveVsComputer (out: TextWriter) (err: TextWriter) (journeyName: string) : int =
    let clock = Stopwatch.StartNew ()

    withPage
        err
        (fun page errors ->
            match open_ page "/" with
            | Error problem ->
                err.WriteLine $"verify drive {journeyName}: {problem}."
                1
            | Ok () ->
                match settle page with
                | Error problem ->
                    err.WriteLine $"verify drive {journeyName}: {problem}."
                    1
                | Ok () ->
                    let playerId =
                        page.Locator("[data-testid=player-id]").InputValueAsync().GetAwaiter().GetResult ()

                    page.Locator("[data-testid=play-computer]").ClickAsync().GetAwaiter().GetResult ()
                    |> ignore

                    match waitFor page "[data-testid=game-id]", waitFor page "[data-testid=ledger]" with
                    | Error problem, _
                    | _, Error problem ->
                        let shown =
                            try
                                let element = page.Locator ("[data-testid=error]")

                                if element.IsVisibleAsync().GetAwaiter().GetResult () then
                                    element.InnerTextAsync().GetAwaiter().GetResult().Trim ()
                                else
                                    ""
                            with _ ->
                                ""

                        let scriptErrors = String.concat "; " (List.ofSeq errors)

                        let emptyErrors = String.IsNullOrEmpty scriptErrors
                        let emptyShown = String.IsNullOrEmpty shown

                        let detail =
                            match emptyErrors, emptyShown with
                            | true, true -> ""
                            | false, true -> $" Page errors: {scriptErrors}."
                            | true, false -> $" The page shows: {shown}."
                            | false, false -> $" The page shows: {shown}. Page errors: {scriptErrors}."

                        err.WriteLine $"verify drive {journeyName}: {problem}.{detail}"
                        1
                    | Ok (), Ok () ->
                        let gameId =
                            page.Locator("[data-testid=game-id]").InnerTextAsync().GetAwaiter().GetResult().Trim ()

                        let boardBefore =
                            page.Locator("[data-testid=board]").InnerHTMLAsync().GetAwaiter().GetResult ()

                        let ledger = page.Locator ("[data-testid=ledger] li")

                        match Game.parseMove "e2e4" with
                        | None ->
                            err.WriteLine $"verify drive {journeyName}: e2e4 did not parse as a move."
                            1
                        | Some move ->
                            match postMove gameId playerId move with
                            | Error problem ->
                                err.WriteLine $"verify drive {journeyName}: {problem}."
                                1
                            | Ok () ->
                                let replyClock = Stopwatch.StartNew ()

                                let mutable moves = ledger.CountAsync().GetAwaiter().GetResult ()

                                while moves < 2 && replyClock.Elapsed < TimeSpan.FromSeconds 5.0 do
                                    Thread.Sleep 100
                                    moves <- ledger.CountAsync().GetAwaiter().GetResult ()

                                if moves < 2 then
                                    err.WriteLine
                                        $"verify drive {journeyName}: the computer reply did not reach the ledger within 5 s (the ledger has {moves} moves)."

                                    1
                                else
                                    let first = ledger.Nth(0).InnerTextAsync().GetAwaiter().GetResult().Trim ()

                                    let second = ledger.Nth(1).InnerTextAsync().GetAwaiter().GetResult().Trim ()

                                    let boardAfter =
                                        page.Locator("[data-testid=board]").InnerHTMLAsync().GetAwaiter().GetResult ()

                                    let connection =
                                        (page
                                            .Locator("[data-testid=connection]")
                                            .InnerTextAsync()
                                            .GetAwaiter()
                                            .GetResult ())
                                            .Trim()
                                            .ToLowerInvariant ()

                                    let latency =
                                        (page
                                            .Locator("[data-testid=latency]")
                                            .InnerTextAsync()
                                            .GetAwaiter()
                                            .GetResult ())
                                            .Trim ()

                                    let rebuild =
                                        try
                                            page
                                                .EvaluateAsync<int>(
                                                    "() => DotNet.invokeMethodAsync('ChessPlatform.Client', 'measureLedgerRebuild')"
                                                )
                                                .GetAwaiter()
                                                .GetResult ()
                                        with _ ->
                                            -1

                                    let clickMedian =
                                        try
                                            page.EvaluateAsync<float>(clickProbe).GetAwaiter().GetResult ()
                                        with _ ->
                                            -1.0

                                    let problem =
                                        if first <> "e4" then
                                            Some $"the first ledger move is \"{first}\", expected e4"
                                        elif String.IsNullOrWhiteSpace second then
                                            Some "the computer reply has no SAN text in the ledger"
                                        elif boardAfter = boardBefore then
                                            Some "the board did not change after the moves"
                                        elif connection <> "connected" then
                                            Some $"the connection status shows \"{connection}\", expected connected"
                                        elif not (latency.ToLowerInvariant().EndsWith " ms") || latency = "—" then
                                            Some $"the latency readout shows \"{latency}\", expected a time in ms"
                                        elif rebuild < 0 then
                                            Some "the 200-ply ledger probe did not run in the browser"
                                        elif rebuild > 10000 then
                                            Some
                                                $"the 200-ply ledger rebuild took {rebuild} ms, above the 10000 ms limit for interpreted WASM"
                                        elif clickMedian < 0.0 then
                                            Some "the click-to-highlight probe did not run in the browser"
                                        elif clickMedian > 33.0 then
                                            Some
                                                $"click to highlight took {clickMedian:F1} ms median, above the 33 ms limit"
                                        else
                                            match pageErrors errors with
                                            | Ok () -> None
                                            | Error problem -> Some problem

                                    match problem with
                                    | Some problem ->
                                        err.WriteLine $"verify drive {journeyName}: {problem}."
                                        1
                                    | None ->
                                        let resetAndLeave =
                                            try
                                                page
                                                    .Locator("[data-testid=reset-game]")
                                                    .ClickAsync()
                                                    .GetAwaiter()
                                                    .GetResult ()
                                                |> ignore

                                                let resetClock = Stopwatch.StartNew ()

                                                let mutable moves =
                                                    page
                                                        .Locator("[data-testid=ledger] li")
                                                        .CountAsync()
                                                        .GetAwaiter()
                                                        .GetResult ()

                                                while moves > 0 && resetClock.Elapsed < TimeSpan.FromSeconds 5.0 do
                                                    Thread.Sleep 100

                                                    moves <-
                                                        page
                                                            .Locator("[data-testid=ledger] li")
                                                            .CountAsync()
                                                            .GetAwaiter()
                                                            .GetResult ()

                                                if moves <> 0 then
                                                    Error $"Reset Game left {moves} ledger moves"
                                                else
                                                    page
                                                        .Locator("[data-testid=leave-game]")
                                                        .ClickAsync()
                                                        .GetAwaiter()
                                                        .GetResult ()
                                                    |> ignore

                                                    match waitFor page "[data-testid=play-computer]" with
                                                    | Error problem ->
                                                        Error $"Leave Game did not return to the landing: {problem}"
                                                    | Ok () ->
                                                        match waitFor page "[data-testid=player-id]" with
                                                        | Error problem ->
                                                            Error $"Leave Game did not show the player id: {problem}"
                                                        | Ok () -> Ok ()
                                            with error ->
                                                Error $"Reset Game or Leave Game failed: {firstLine error.Message}"

                                        match resetAndLeave with
                                        | Error problem ->
                                            err.WriteLine $"verify drive {journeyName}: {problem}."
                                            1
                                        | Ok () ->
                                            out.WriteLine
                                                $"verify drive {journeyName}: passed (game {gameId}, ledger e4 {second}, computer replied in {replyClock.ElapsedMilliseconds} ms, latency {latency}, 200-ply ledger rebuild {rebuild} ms, click to highlight {clickMedian:F1} ms, Reset Game cleared the game, Leave Game returned to the landing) in {clock.Elapsed.TotalSeconds:F1} s."

                                            0
        )

let private createGame (gameId: string) (white: string) (black: string) : Result<unit, string> =
    try
        use http = new HttpClient (Timeout = TimeSpan.FromSeconds 10.0)

        use request =
            new HttpRequestMessage (HttpMethod.Post, baseUrl + "/api/games/" + gameId + "/create")

        request.Content <- new StringContent (Game.createBody white black, Encoding.UTF8, "application/json")
        use response = http.Send request
        let body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult ()

        if int response.StatusCode = 200 || int response.StatusCode = 201 then
            Ok ()
        else
            Error $"the create game API answered {int response.StatusCode}: {body}"
    with error ->
        Error $"the create game API failed: {firstLine error.Message}"

let private openGame (page: IPage) (errors: ResizeArray<string>) (gameId: string) : Result<unit, string> =
    try
        page.AddInitScriptAsync(seed).GetAwaiter().GetResult () |> ignore

        open_ page ("/games/" + gameId)
        |> Result.bind (fun () -> waitFor page "[data-testid=game-id]")
        |> Result.bind (fun () -> waitFor page "[data-testid=board]")
        |> Result.bind (fun () -> waitFor page "[data-testid=ledger]")
        |> Result.bind (fun () -> pageErrors errors)
    with error ->
        Error $"opening game {gameId} failed: {firstLine error.Message}"

let private countMoveRequests (page: IPage) =
    let count = ref 0

    page.Request.Add (fun request ->
        if request.Method = "POST" && request.Url.EndsWith "/move" then
            count.Value <- count.Value + 1
    )

    count

let private ledgerCount (page: IPage) =
    page.Locator("[data-testid=ledger] li").CountAsync().GetAwaiter().GetResult ()

let private waitLedger (page: IPage) (expected: int) : bool =
    let clock = Stopwatch.StartNew ()
    let mutable count = ledgerCount page

    while count < expected && clock.Elapsed < TimeSpan.FromSeconds 10.0 do
        Thread.Sleep 100
        count <- ledgerCount page

    count >= expected

let private clickSquare (page: IPage) (square: string) =
    page.Locator($"[data-square={square}]").ClickAsync().GetAwaiter().GetResult ()
    |> ignore

let private clickTestId (page: IPage) (testId: string) =
    page.Locator($"[data-testid={testId}]").ClickAsync().GetAwaiter().GetResult ()
    |> ignore

let private waitClass (page: IPage) (square: string) (className: string) : bool =
    try
        page.Locator($"[data-square={square}].{className}").WaitForAsync().GetAwaiter().GetResult ()

        true
    with _ ->
        false

let private clickMove (page: IPage) (fromSquare: string) (toSquare: string) (expected: int) : Result<unit, string> =
    try
        clickSquare page fromSquare

        if not (waitClass page fromSquare "selected-square") then
            Error $"clicking {fromSquare} did not select the piece"
        elif not (waitClass page toSquare "legal-target") then
            Error $"selecting {fromSquare} did not highlight {toSquare} as a legal target"
        else
            clickSquare page toSquare

            if waitLedger page expected then
                Ok ()
            else
                Error
                    $"moving {fromSquare} to {toSquare} did not reach {expected} ledger moves (found {ledgerCount page})"
    with error ->
        Error $"the browser move {fromSquare}-{toSquare} failed: {firstLine error.Message}"

let private opponentMove
    (gameId: string)
    (opponentId: string)
    (coordinate: string)
    (expected: int)
    (page: IPage)
    : Result<unit, string>
    =
    match Game.parseMove coordinate with
    | None -> Error $"the coordinate {coordinate} did not parse as a move"
    | Some move ->
        match postMove gameId opponentId move with
        | Error problem -> Error problem
        | Ok () ->
            if waitLedger page expected then
                Ok ()
            else
                Error $"the opponent move {coordinate} did not reach {expected} ledger moves (found {ledgerCount page})"

let private lastLedgerMove (page: IPage) =
    let count = ledgerCount page

    if count = 0 then
        ""
    else
        page.Locator("[data-testid=ledger] li").Nth(count - 1).InnerTextAsync().GetAwaiter().GetResult().Trim ()

let private expectLastMove (page: IPage) (expected: string) : Result<unit, string> =
    let actual = lastLedgerMove page

    if actual = expected then
        Ok ()
    else
        Error $"the last ledger move is \"{actual}\", expected \"{expected}\""

let private pieceAt (page: IPage) (square: string) : (string * string) option =
    let locator = page.Locator ($"[data-square={square}] .piece")

    if locator.CountAsync().GetAwaiter().GetResult () = 0 then
        None
    else
        let glyph = locator.InnerTextAsync().GetAwaiter().GetResult().Trim ()

        let classes =
            locator.GetAttributeAsync("class").GetAwaiter().GetResult ()
            |> Option.ofObj
            |> Option.defaultValue ""

        Some (glyph, classes)

let private checkPiece
    (page: IPage)
    (square: string)
    (glyphText: string)
    (colorClass: string)
    (label: string)
    : Result<unit, string>
    =
    match pieceAt page square with
    | Some (glyph, classes) when glyph = glyphText && classes.Contains colorClass -> Ok ()
    | Some (glyph, classes) -> Error $"{label}: {square} shows {glyph} with class \"{classes}\""
    | None -> Error $"{label}: {square} is empty"

let private checkEmpty (page: IPage) (square: string) (label: string) : Result<unit, string> =
    match pieceAt page square with
    | None -> Ok ()
    | Some (glyph, _) -> Error $"{label}: {square} still shows {glyph}"

let private squareClasses (page: IPage) (square: string) =
    page.Locator($"[data-square={square}]").GetAttributeAsync("class").GetAwaiter().GetResult ()
    |> Option.ofObj
    |> Option.defaultValue ""

let private expectHighlight (page: IPage) (square: string) (className: string) (label: string) : Result<unit, string> =
    let classes = squareClasses page square

    if
        classes.Split (' ', StringSplitOptions.RemoveEmptyEntries)
        |> Array.contains className
    then
        Ok ()
    else
        Error $"{label}: {square} has no {className} highlight"

let private waitGone (page: IPage) (selector: string) : bool =
    let clock = Stopwatch.StartNew ()
    let locator = page.Locator selector
    let mutable present = locator.IsVisibleAsync().GetAwaiter().GetResult ()

    while present && clock.Elapsed < TimeSpan.FromSeconds 5.0 do
        Thread.Sleep 50
        present <- locator.IsVisibleAsync().GetAwaiter().GetResult ()

    not present

let private openPromotion (page: IPage) (fromSquare: string) (toSquare: string) : Result<unit, string> =
    try
        clickSquare page fromSquare

        if not (waitClass page fromSquare "selected-square") then
            Error $"clicking {fromSquare} did not select the pawn"
        elif not (waitClass page toSquare "legal-target") then
            Error $"selecting {fromSquare} did not highlight {toSquare}"
        else
            clickSquare page toSquare

            match waitFor page "[data-testid=promotion-picker]" with
            | Ok () -> Ok ()
            | Error problem -> Error $"the promotion picker did not open: {problem}"
    with error ->
        Error $"clicking {fromSquare} then {toSquare} failed: {firstLine error.Message}"

let private firstSquare (page: IPage) =
    page.Locator("[data-testid=board] > div").First.GetAttributeAsync("data-square").GetAwaiter().GetResult ()
    |> Option.ofObj
    |> Option.defaultValue ""

let private waitFirstSquare (page: IPage) (expected: string) : bool =
    let clock = Stopwatch.StartNew ()
    let mutable current = firstSquare page

    while current <> expected && clock.Elapsed < TimeSpan.FromSeconds 5.0 do
        Thread.Sleep 50
        current <- firstSquare page

    current = expected

let private runJourney
    (out: TextWriter)
    (err: TextWriter)
    (journeyName: string)
    (run: IPage -> ResizeArray<string> -> Result<string, string>)
    : int
    =
    let clock = Stopwatch.StartNew ()

    withPage
        err
        (fun page errors ->
            match run page errors with
            | Ok detail ->
                out.WriteLine $"verify drive {journeyName}: passed ({detail}) in {clock.Elapsed.TotalSeconds:F1} s."

                0
            | Error problem ->
                err.WriteLine $"verify drive {journeyName}: {problem}."
                1
        )

let private driveCastling (out: TextWriter) (err: TextWriter) (journeyName: string) : int =
    runJourney
        out
        err
        journeyName
        (fun page errors ->
            let white = "player_demo"
            let black = "opponent"
            let moveRequests = countMoveRequests page
            let kingside = "game_verify_castle_kingside"
            let queenside = "game_verify_castle_queenside"

            createGame kingside white black
            |> Result.bind (fun () -> openGame page errors kingside)
            |> Result.bind (fun () -> clickMove page "e2" "e4" 1)
            |> Result.bind (fun () -> opponentMove kingside black "a7a6" 2 page)
            |> Result.bind (fun () -> clickMove page "g1" "f3" 3)
            |> Result.bind (fun () -> opponentMove kingside black "a6a5" 4 page)
            |> Result.bind (fun () -> clickMove page "f1" "c4" 5)
            |> Result.bind (fun () -> opponentMove kingside black "b7b6" 6 page)
            |> Result.bind (fun () -> clickMove page "e1" "g1" 7)
            |> Result.bind (fun () -> expectLastMove page "O-O")
            |> Result.bind (fun () -> checkPiece page "g1" "♚" "white-piece" "kingside castle")
            |> Result.bind (fun () -> checkPiece page "f1" "♜" "white-piece" "kingside castle")
            |> Result.bind (fun () ->
                if moveRequests.Value = 4 then
                    Ok ()
                else
                    Error $"expected 4 browser move requests after kingside castling, got {moveRequests.Value}"
            )
            |> Result.bind (fun () -> createGame queenside white black)
            |> Result.bind (fun () -> openGame page errors queenside)
            |> Result.bind (fun () -> clickMove page "d2" "d4" 1)
            |> Result.bind (fun () -> opponentMove queenside black "a7a6" 2 page)
            |> Result.bind (fun () -> clickMove page "b1" "c3" 3)
            |> Result.bind (fun () -> opponentMove queenside black "a6a5" 4 page)
            |> Result.bind (fun () -> clickMove page "c1" "f4" 5)
            |> Result.bind (fun () -> opponentMove queenside black "b7b6" 6 page)
            |> Result.bind (fun () -> clickMove page "d1" "d3" 7)
            |> Result.bind (fun () -> opponentMove queenside black "b6b5" 8 page)
            |> Result.bind (fun () -> clickMove page "e1" "c1" 9)
            |> Result.bind (fun () -> expectLastMove page "O-O-O")
            |> Result.bind (fun () -> checkPiece page "c1" "♚" "white-piece" "queenside castle")
            |> Result.bind (fun () -> checkPiece page "d1" "♜" "white-piece" "queenside castle")
            |> Result.bind (fun () ->
                if moveRequests.Value = 9 then
                    Ok ()
                else
                    Error $"expected 9 browser move requests after both castles, got {moveRequests.Value}"
            )
            |> Result.bind (fun () -> pageErrors errors)
            |> Result.map (fun () ->
                $"kingside O-O and queenside O-O-O, king and rook moved on the board, {moveRequests.Value} browser move requests"
            )
        )

let private driveEnPassant (out: TextWriter) (err: TextWriter) (journeyName: string) : int =
    runJourney
        out
        err
        journeyName
        (fun page errors ->
            let white = "player_demo"
            let black = "opponent"
            let gameId = "game_verify_en_passant"
            let moveRequests = countMoveRequests page

            createGame gameId white black
            |> Result.bind (fun () -> openGame page errors gameId)
            |> Result.bind (fun () ->
                try
                    clickSquare page "e2"
                    waitClass page "e2" "selected-square" |> ignore
                    clickSquare page "e5"
                    Thread.Sleep 200

                    if moveRequests.Value = 0 && ledgerCount page = 0 then
                        Ok ()
                    else
                        Error
                            $"the illegal click sent {moveRequests.Value} move requests and left {ledgerCount page} ledger moves"
                with error ->
                    Error $"the illegal click failed: {firstLine error.Message}"
            )
            |> Result.bind (fun () -> clickMove page "e2" "e4" 1)
            |> Result.bind (fun () -> opponentMove gameId black "a7a6" 2 page)
            |> Result.bind (fun () -> clickMove page "e4" "e5" 3)
            |> Result.bind (fun () -> opponentMove gameId black "d7d5" 4 page)
            |> Result.bind (fun () -> clickMove page "e5" "d6" 5)
            |> Result.bind (fun () -> expectLastMove page "exd6")
            |> Result.bind (fun () -> checkEmpty page "d5" "en passant")
            |> Result.bind (fun () -> checkPiece page "d6" "♟" "white-piece" "en passant")
            |> Result.bind (fun () -> expectHighlight page "e5" "last-move" "en passant")
            |> Result.bind (fun () -> expectHighlight page "d6" "last-move" "en passant")
            |> Result.bind (fun () ->
                if moveRequests.Value = 3 then
                    Ok ()
                else
                    Error $"expected 3 browser move requests, got {moveRequests.Value}"
            )
            |> Result.bind (fun () -> pageErrors errors)
            |> Result.map (fun () ->
                $"exd6 en passant, captured pawn removed, last move highlighted, illegal click sent 0 requests, {moveRequests.Value} browser move requests"
            )
        )

let private drivePromotion (out: TextWriter) (err: TextWriter) (journeyName: string) : int =
    runJourney
        out
        err
        journeyName
        (fun page errors ->
            let white = "player_demo"
            let black = "opponent"
            let gameId = "game_verify_promotion"
            let moveRequests = countMoveRequests page

            createGame gameId white black
            |> Result.bind (fun () -> openGame page errors gameId)
            |> Result.bind (fun () -> clickMove page "a2" "a4" 1)
            |> Result.bind (fun () -> opponentMove gameId black "h7h6" 2 page)
            |> Result.bind (fun () -> clickMove page "a4" "a5" 3)
            |> Result.bind (fun () -> opponentMove gameId black "h6h5" 4 page)
            |> Result.bind (fun () -> clickMove page "a5" "a6" 5)
            |> Result.bind (fun () -> opponentMove gameId black "g7g6" 6 page)
            |> Result.bind (fun () -> clickMove page "a6" "b7" 7)
            |> Result.bind (fun () -> opponentMove gameId black "g6g5" 8 page)
            |> Result.bind (fun () -> openPromotion page "b7" "a8")
            |> Result.bind (fun () ->
                if moveRequests.Value = 4 then
                    Ok ()
                else
                    Error $"expected 4 browser move requests before promotion, got {moveRequests.Value}"
            )
            |> Result.bind (fun () ->
                try
                    clickTestId page "promotion-cancel"

                    if
                        waitGone page "[data-testid=promotion-picker]"
                        && ledgerCount page = 8
                        && moveRequests.Value = 4
                    then
                        Ok ()
                    else
                        Error $"cancel left {ledgerCount page} ledger moves and {moveRequests.Value} move requests"
                with error ->
                    Error $"clicking cancel failed: {firstLine error.Message}"
            )
            |> Result.bind (fun () -> openPromotion page "b7" "a8")
            |> Result.bind (fun () ->
                try
                    clickTestId page "promote-knight"

                    if waitLedger page 9 then
                        Ok ()
                    else
                        Error $"promotion did not reach 9 ledger moves (found {ledgerCount page})"
                with error ->
                    Error $"choosing knight failed: {firstLine error.Message}"
            )
            |> Result.bind (fun () -> expectLastMove page "bxa8=N")
            |> Result.bind (fun () -> checkPiece page "a8" "♞" "white-piece" "promotion")
            |> Result.bind (fun () -> checkEmpty page "b7" "promotion")
            |> Result.bind (fun () ->
                if moveRequests.Value = 5 then
                    Ok ()
                else
                    Error $"expected 5 browser move requests after promotion, got {moveRequests.Value}"
            )
            |> Result.bind (fun () -> pageErrors errors)
            |> Result.map (fun () ->
                $"bxa8=N promotion to knight, cancel sent no request, {moveRequests.Value} browser move requests"
            )
        )

let private driveCheck (out: TextWriter) (err: TextWriter) (journeyName: string) : int =
    runJourney
        out
        err
        journeyName
        (fun page errors ->
            let white = "player_demo"
            let black = "opponent"
            let gameId = "game_verify_check"
            let moveRequests = countMoveRequests page

            createGame gameId white black
            |> Result.bind (fun () -> openGame page errors gameId)
            |> Result.bind (fun () -> clickMove page "e2" "e4" 1)
            |> Result.bind (fun () -> opponentMove gameId black "f7f5" 2 page)
            |> Result.bind (fun () ->
                try
                    page.Locator("[data-testid=san-input]").FillAsync("Nf9").GetAwaiter().GetResult ()
                    |> ignore

                    clickTestId page "play-san"

                    match waitFor page "[data-testid=error]" with
                    | Error problem -> Error $"invalid SAN did not show an error: {problem}"
                    | Ok () ->
                        let shown =
                            page.Locator("[data-testid=error]").InnerTextAsync().GetAwaiter().GetResult().Trim ()

                        if shown.Contains "Nf9" && moveRequests.Value = 1 && ledgerCount page = 2 then
                            Ok ()
                        else
                            Error
                                $"invalid SAN showed \"{shown}\", sent {moveRequests.Value} requests, and left {ledgerCount page} ledger moves"
                with error ->
                    Error $"entering invalid SAN failed: {firstLine error.Message}"
            )
            |> Result.bind (fun () ->
                try
                    page.Locator("[data-testid=san-input]").FillAsync("Qh5").GetAwaiter().GetResult ()
                    |> ignore

                    clickTestId page "play-san"

                    if waitLedger page 3 then
                        Ok ()
                    else
                        Error $"valid SAN Qh5 did not reach 3 ledger moves (found {ledgerCount page})"
                with error ->
                    Error $"entering valid SAN failed: {firstLine error.Message}"
            )
            |> Result.bind (fun () -> expectLastMove page "Qh5+")
            |> Result.bind (fun () ->
                let status =
                    page.Locator("[data-testid=status]").InnerTextAsync().GetAwaiter().GetResult().Trim ()

                if status = "Black is in check" then
                    Ok ()
                else
                    Error $"the status banner shows \"{status}\", expected Black is in check"
            )
            |> Result.bind (fun () -> expectHighlight page "e8" "in-check" "check")
            |> Result.bind (fun () ->
                if moveRequests.Value = 2 then
                    Ok ()
                else
                    Error $"expected 2 browser move requests after Qh5+, got {moveRequests.Value}"
            )
            |> Result.bind (fun () ->
                if firstSquare page = "a8" then
                    Ok ()
                else
                    Error $"the unflipped board starts at {firstSquare page}, expected a8"
            )
            |> Result.bind (fun () ->
                clickTestId page "flip-board"

                if waitFirstSquare page "h1" then
                    Ok ()
                else
                    Error $"the flipped board starts at {firstSquare page}, expected h1"
            )
            |> Result.bind (fun () ->
                clickTestId page "flip-board"

                if waitFirstSquare page "a8" then
                    Ok ()
                else
                    Error $"the restored board starts at {firstSquare page}, expected a8"
            )
            |> Result.bind (fun () -> pageErrors errors)
            |> Result.map (fun () ->
                $"Nf9 rejected and Qh5 accepted through SAN, Qh5+ check, status banner and king highlight, flip perspective works, {moveRequests.Value} browser move requests"
            )
        )

let private firstError (results: Result<unit, string> list) =
    results
    |> List.tryPick (
        function
        | Error problem -> Some problem
        | Ok () -> None
    )

let private waitGameIdChange (page: IPage) (previous: string) =
    let clock = Stopwatch.StartNew ()
    let locator = page.Locator ("[data-testid=game-id]")
    let mutable current = previous

    while current = previous && clock.Elapsed < TimeSpan.FromSeconds 5.0 do
        Thread.Sleep 50

        try
            if locator.IsVisibleAsync().GetAwaiter().GetResult () then
                current <- locator.InnerTextAsync().GetAwaiter().GetResult().Trim ()
        with _ ->
            ()

    if current = previous then "" else current

let private runMatchedGame
    (errors: ResizeArray<string>)
    (whitePage: IPage)
    (blackPage: IPage)
    (gameA: string)
    (colorA: string)
    (colorB: string)
    (matchMs: int64)
    : Result<string, string>
    =
    let textOf (page: IPage) (testId: string) =
        page.Locator($"[data-testid={testId}]").InnerTextAsync().GetAwaiter().GetResult().Trim ()

    let expectBoth count move =
        if waitLedger whitePage count && waitLedger blackPage count then
            expectLastMove whitePage move
            |> Result.bind (fun () -> expectLastMove blackPage move)
        else
            Error
                $"the move {move} did not reach {count} ledger moves on both boards (white {ledgerCount whitePage}, black {ledgerCount blackPage})"

    clickMove whitePage "f2" "f3" 1
    |> Result.bind (fun () -> expectBoth 1 "f3")
    |> Result.bind (fun () -> clickMove blackPage "e7" "e5" 2)
    |> Result.bind (fun () -> expectBoth 2 "e5")
    |> Result.bind (fun () -> clickMove whitePage "g2" "g4" 3)
    |> Result.bind (fun () -> expectBoth 3 "g4")
    |> Result.bind (fun () -> clickMove blackPage "d8" "h4" 4)
    |> Result.bind (fun () -> expectBoth 4 "Qh4#")
    |> Result.bind (fun () ->
        let overlayShown =
            firstError [
                waitFor whitePage "[data-testid=game-over]"
                waitFor blackPage "[data-testid=game-over]"
            ]

        match overlayShown with
        | Some problem -> Error $"the game-over overlay did not show for both players: {problem}"
        | None ->
            let whiteTitle = textOf whitePage "game-over-title"
            let blackTitle = textOf blackPage "game-over-title"

            let whiteStatus = textOf whitePage "status"
            let blackStatus = textOf blackPage "status"

            if
                whiteTitle <> "Black Wins!"
                || blackTitle <> "Black Wins!"
                || whiteStatus <> "Checkmate, Black wins"
                || blackStatus <> "Checkmate, Black wins"
            then
                Error
                    $"the game-over overlay shows \"{whiteTitle}\" / \"{blackTitle}\" and status \"{whiteStatus}\" / \"{blackStatus}\""
            else
                Ok ()
    )
    |> Result.bind (fun () ->
        clickTestId whitePage "play-again"
        let newId = waitGameIdChange whitePage gameA

        if String.IsNullOrEmpty newId || newId = gameA then
            Error "Play Again did not open a new game"
        else
            let opened =
                firstError [
                    waitFor whitePage "[data-testid=reset-game]"
                    waitFor whitePage "[data-testid=ledger]"
                ]

            match opened with
            | Some problem -> Error $"Play Again did not open a computer game: {problem}"
            | None ->
                let moves = ledgerCount whitePage
                let newColor = textOf whitePage "player-color"

                if moves <> 0 then
                    Error $"the new computer game has {moves} ledger moves"
                elif newColor <> "Playing as White" then
                    Error $"the new computer game shows \"{newColor}\""
                else
                    pageErrors errors
                    |> Result.map (fun () ->
                        $"matched {gameA}, both boards in {matchMs} ms, colours {colorA}/{colorB}, live f3 e5 g4 Qh4# on both boards, game-over overlay on both, Play Again started computer game {newId}"
                    )
    )

let private driveMatchmaking (out: TextWriter) (err: TextWriter) (journeyName: string) : int =
    let clock = Stopwatch.StartNew ()

    withTwoPages
        err
        (fun pageA pageB errors ->
            let gameIdOf (page: IPage) =
                (page.Locator("[data-testid=game-id]").InnerTextAsync().GetAwaiter().GetResult ()).Trim ()

            let colorOf (page: IPage) =
                (page.Locator("[data-testid=player-color]").InnerTextAsync().GetAwaiter().GetResult ()).Trim ()

            let run () =
                try
                    match open_ pageA "/", open_ pageB "/" with
                    | Error problem, _
                    | _, Error problem -> Error problem
                    | Ok (), Ok () ->
                        match firstError [ settle pageA; settle pageB ] with
                        | Some problem -> Error problem
                        | None ->
                            clickTestId pageA "find-opponent"

                            match waitFor pageA "[data-testid=queue-panel]" with
                            | Error problem -> Error $"Find Opponent did not show the queue panel: {problem}"
                            | Ok () ->
                                clickTestId pageA "cancel-queue"

                                if not (waitGone pageA "[data-testid=queue-panel]") then
                                    Error "Cancel Search did not close the queue panel"
                                else
                                    clickTestId pageB "find-opponent"

                                    match waitFor pageB "[data-testid=queue-panel]" with
                                    | Error problem -> Error $"Find Opponent did not show the queue panel: {problem}"
                                    | Ok () ->
                                        Thread.Sleep 2500

                                        let stillQueued =
                                            pageB
                                                .Locator("[data-testid=queue-panel]")
                                                .IsVisibleAsync()
                                                .GetAwaiter()
                                                .GetResult ()

                                        let matched =
                                            pageB
                                                .Locator("[data-testid=game-id]")
                                                .IsVisibleAsync()
                                                .GetAwaiter()
                                                .GetResult ()

                                        if not stillQueued || matched then
                                            Error "the cancelled player was matched after Cancel Search"
                                        else
                                            let matchClock = Stopwatch.StartNew ()
                                            clickTestId pageA "find-opponent"

                                            let shown =
                                                firstError [
                                                    waitFor pageA "[data-testid=game-id]"
                                                    waitFor pageB "[data-testid=game-id]"
                                                    waitFor pageA "[data-testid=ledger]"
                                                    waitFor pageB "[data-testid=ledger]"
                                                ]

                                            match shown with
                                            | Some problem ->
                                                Error $"the matched game did not open on both boards: {problem}"
                                            | None ->
                                                let matchMs = matchClock.ElapsedMilliseconds

                                                if matchMs > 3000L then
                                                    Error
                                                        $"both boards took {matchMs} ms after the second player queued, above the 3000 ms limit"
                                                else
                                                    let gameA = gameIdOf pageA
                                                    let gameB = gameIdOf pageB

                                                    if gameA <> gameB then
                                                        Error
                                                            $"the players opened different games: {gameA} and {gameB}"
                                                    else
                                                        let colorA = colorOf pageA
                                                        let colorB = colorOf pageB

                                                        match colorA, colorB with
                                                        | "Playing as White", "Playing as Black" ->
                                                            runMatchedGame
                                                                errors
                                                                pageA
                                                                pageB
                                                                gameA
                                                                colorA
                                                                colorB
                                                                matchMs
                                                        | "Playing as Black", "Playing as White" ->
                                                            runMatchedGame
                                                                errors
                                                                pageB
                                                                pageA
                                                                gameA
                                                                colorA
                                                                colorB
                                                                matchMs
                                                        | _ ->
                                                            Error
                                                                $"the colour indicators show \"{colorA}\" and \"{colorB}\""
                with error ->
                    Error $"the matchmaking journey failed: {firstLine error.Message}"

            match run () with
            | Ok detail ->
                out.WriteLine $"verify drive {journeyName}: passed ({detail}) in {clock.Elapsed.TotalSeconds:F1} s."
                0
            | Error problem ->
                err.WriteLine $"verify drive {journeyName}: {problem}."
                1
        )

let drive (out: TextWriter) (err: TextWriter) (journeyName: string) : int =
    match Verify.journeys |> List.tryFind (fun journey -> journey.Name = journeyName) with
    | None ->
        let names = String.concat ", " Verify.journeyNames
        err.WriteLine $"verify drive: no journey is named {journeyName}. Known journeys: {names}."
        1
    | Some journey ->
        match journey.Name with
        | "vs-computer" -> driveVsComputer out err journeyName
        | "castling" -> driveCastling out err journeyName
        | "en-passant" -> driveEnPassant out err journeyName
        | "promotion" -> drivePromotion out err journeyName
        | "check" -> driveCheck out err journeyName
        | "matchmaking" -> driveMatchmaking out err journeyName
        | _ -> driveLanding out err journeyName journey.Path

let private statePlayer = "player_demo"
let private stateOpponent = "opponent"

let private leaveQueue () =
    try
        use http = new HttpClient (Timeout = TimeSpan.FromSeconds 5.0)

        use request =
            new HttpRequestMessage (HttpMethod.Delete, baseUrl + "/api/matchmaking")

        request.Headers.Add ("X-User-Id", statePlayer)
        use response = http.Send request
        ()
    with _ ->
        ()

let private waitText (page: IPage) (selector: string) (description: string) (accept: string -> bool) =
    let clock = Stopwatch.StartNew ()
    let locator = page.Locator selector
    let mutable current = ""
    let mutable ready = false

    while not ready && clock.Elapsed < TimeSpan.FromSeconds 5.0 do
        try
            if locator.IsVisibleAsync().GetAwaiter().GetResult () then
                current <- locator.InnerTextAsync().GetAwaiter().GetResult().Trim ()
                ready <- accept current
        with _ ->
            ()

        if not ready then
            Thread.Sleep 100

    if ready then
        Ok ()
    else
        Error $"the text at {selector} is \"{current}\", expected {description}"

let private waitSettled (page: IPage) =
    waitText page "[data-testid=connection]" "connected" (fun text -> text.ToLowerInvariant () = "connected")
    |> Result.bind (fun () ->
        waitText page "[data-testid=latency]" "a value in ms" (fun text -> text.ToLowerInvariant().EndsWith " ms")
    )
    |> Result.map (fun () ->
        page
            .EvaluateAsync(
                """() => { const el = document.querySelector('[data-testid=latency]'); if (el) el.textContent = '—'; }"""
            )
            .GetAwaiter()
            .GetResult ()
        |> ignore
    )

let private prepareState (page: IPage) (errors: ResizeArray<string>) (stateName: string) =
    let seededOpen path =
        page.AddInitScriptAsync(seed).GetAwaiter().GetResult () |> ignore
        open_ page path |> Result.bind (fun () -> settle page)

    let playMoves gameId moves =
        moves
        |> List.fold
            (fun state (playerId, coordinate) ->
                state
                |> Result.bind (fun () ->
                    match Game.parseMove coordinate with
                    | None -> Error $"the coordinate {coordinate} did not parse as a move"
                    | Some move -> postMove gameId playerId move
                )
            )
            (Ok ())

    let setupGame gameId moves =
        createGame gameId statePlayer stateOpponent
        |> Result.bind (fun () -> playMoves gameId moves)
        |> Result.bind (fun () -> openGame page errors gameId)
        |> Result.bind (fun () -> waitSettled page)

    match stateName with
    | "landing" -> seededOpen "/" |> Result.bind (fun () -> waitSettled page)
    | "queued" ->
        seededOpen "/"
        |> Result.bind (fun () ->
            clickTestId page "find-opponent"
            waitFor page "[data-testid=queue-panel]"
        )
        |> Result.bind (fun () -> waitSettled page)
    | "mid-game" ->
        setupGame "game_screenshot_mid" [
            statePlayer, "e2e4"
            stateOpponent, "e7e5"
            statePlayer, "g1f3"
            stateOpponent, "b8c6"
        ]
        |> Result.bind (fun () ->
            if waitLedger page 4 then
                Ok ()
            else
                Error "the mid-game ledger did not reach 4 moves"
        )
    | "piece-selected" ->
        setupGame "game_screenshot_selected" []
        |> Result.bind (fun () ->
            clickSquare page "g1"

            if
                waitClass page "g1" "selected-square"
                && waitClass page "f3" "legal-target"
                && waitClass page "h3" "legal-target"
            then
                Ok ()
            else
                Error "selecting g1 did not highlight the legal targets"
        )
    | "promotion-picker" ->
        setupGame "game_screenshot_promotion" [
            statePlayer, "a2a4"
            stateOpponent, "b7b5"
            statePlayer, "a4b5"
            stateOpponent, "a7a6"
            statePlayer, "b5a6"
            stateOpponent, "c8b7"
            statePlayer, "a6b7"
            stateOpponent, "b8c6"
        ]
        |> Result.bind (fun () ->
            clickSquare page "b7"

            if not (waitClass page "b7" "selected-square") then
                Error "selecting b7 did not highlight the promotion move"
            elif not (waitClass page "a8" "legal-target") then
                Error "a8 is not highlighted as a legal target"
            else
                clickSquare page "a8"
                waitFor page "[data-testid=promotion-picker]"
        )
    | "check" ->
        setupGame "game_screenshot_check" [ statePlayer, "e2e4"; stateOpponent, "f7f5"; statePlayer, "d1h5" ]
        |> Result.bind (fun () ->
            if waitClass page "e8" "in-check" then
                Ok ()
            else
                Error "e8 is not highlighted in check"
        )
    | "game-over" ->
        setupGame "game_screenshot_gameover" [
            statePlayer, "f2f3"
            stateOpponent, "e7e5"
            statePlayer, "g2g4"
            stateOpponent, "d8h4"
        ]
        |> Result.bind (fun () -> waitFor page "[data-testid=game-over]")
    | other -> Error $"no state preparation is defined for {other}"

let private capture (page: IPage) (errors: ResizeArray<string>) (stateName: string) =
    try
        match prepareState page errors stateName with
        | Error problem -> Error problem
        | Ok () ->
            match pageErrors errors with
            | Error problem -> Error problem
            | Ok () ->
                try
                    page.EvaluateAsync("() => document.fonts.ready").GetAwaiter().GetResult ()
                    |> ignore

                    let options = PageScreenshotOptions ()
                    options.FullPage <- Nullable true
                    Ok (page.ScreenshotAsync(options).GetAwaiter().GetResult ())
                with error ->
                    Error $"the screenshot failed: {firstLine error.Message}"
    finally
        if stateName = "queued" then
            leaveQueue ()

let screenshot (out: TextWriter) (err: TextWriter) (root: string) (stateName: string) : int =
    match findState stateName with
    | Error problem ->
        err.WriteLine problem
        1
    | Ok _ ->
        let clock = Stopwatch.StartNew ()

        withPage
            err
            (fun page errors ->
                match capture page errors stateName with
                | Error problem ->
                    err.WriteLine $"verify screenshot {stateName}: {problem}."
                    1
                | Ok bytes ->
                    match Png.decode bytes with
                    | Error problem ->
                        err.WriteLine
                            $"verify screenshot {stateName}: the screenshot is not a PNG eclair can read: {problem}."

                        1
                    | Ok image ->
                        let path = baselinePath root stateName
                        Directory.CreateDirectory (Path.Combine (root, baselines)) |> ignore
                        File.WriteAllBytes (path, bytes)

                        out.WriteLine
                            $"verify screenshot {stateName}: wrote {display root path} ({image.Width}x{image.Height}) in {clock.Elapsed.TotalSeconds:F1} s."

                        0
            )

let diff (out: TextWriter) (err: TextWriter) (root: string) (stateName: string) : int =
    match findState stateName with
    | Error problem ->
        err.WriteLine problem
        1
    | Ok _ ->
        let baseline = baselinePath root stateName

        if not (File.Exists baseline) then
            err.WriteLine
                $"verify diff {stateName}: no baseline at {display root baseline}. Run ./eclair verify screenshot {stateName} to capture one."

            1
        else
            let clock = Stopwatch.StartNew ()

            withPage
                err
                (fun page errors ->
                    match capture page errors stateName with
                    | Error problem ->
                        err.WriteLine $"verify diff {stateName}: {problem}."
                        1
                    | Ok bytes ->
                        match Png.decode (File.ReadAllBytes baseline), Png.decode bytes with
                        | Error problem, _ ->
                            err.WriteLine
                                $"verify diff {stateName}: the baseline {display root baseline} cannot be read: {problem}."

                            1
                        | _, Error problem ->
                            err.WriteLine $"verify diff {stateName}: the screenshot cannot be read: {problem}."
                            1
                        | Ok expected, Ok actual ->
                            match Verify.compare expected actual with
                            | Verify.Identical ->
                                out.WriteLine
                                    $"verify diff {stateName}: matches {display root baseline} in {clock.Elapsed.TotalSeconds:F1} s."

                                0
                            | Verify.Changed (pixels, image) ->
                                let path = diffPath root stateName
                                Directory.CreateDirectory (Path.Combine (root, diffs)) |> ignore
                                File.WriteAllBytes (path, Png.encode image)

                                let percent =
                                    (Verify.percentage expected pixels)
                                        .ToString ("F2", Globalization.CultureInfo.InvariantCulture)

                                err.WriteLine
                                    $"verify diff {stateName}: differs from {display root baseline} in {pixels} pixels, {percent} percent of the image. Diff image: {display root path}."

                                1
                            | Verify.SizeMismatch (baselineWidth, baselineHeight, actualWidth, actualHeight) ->
                                err.WriteLine
                                    $"verify diff {stateName}: the screenshot is {actualWidth}x{actualHeight}, but {display root baseline} is {baselineWidth}x{baselineHeight}. If the size change is intended, run ./eclair verify screenshot {stateName}."

                                1
                )
