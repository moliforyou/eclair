module VerifyCommands

open System
open System.Diagnostics
open System.IO
open Microsoft.Playwright
open Png

let baseUrl = "http://localhost:5000"
let private viewportWidth = 1280
let private viewportHeight = 800
let private timeout = 15000.0f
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

let private withPage (err: TextWriter) (run: IPage -> ResizeArray<string> -> int) : int =
    try
        let playwright = Playwright.CreateAsync().GetAwaiter().GetResult ()

        let browser =
            playwright.Chromium.LaunchAsync(BrowserTypeLaunchOptions ()).GetAwaiter().GetResult ()

        let context = browser.NewContextAsync().GetAwaiter().GetResult ()
        let page = context.NewPageAsync().GetAwaiter().GetResult ()
        let errors = ResizeArray<string> ()
        page.PageError.Add (fun message -> errors.Add message)
        page.SetDefaultTimeout timeout |> ignore

        try
            run page errors
        finally
            context.DisposeAsync().AsTask().GetAwaiter().GetResult ()
            browser.DisposeAsync().AsTask().GetAwaiter().GetResult ()
            playwright.Dispose ()
    with :? PlaywrightException as error ->
        if missingBrowser error.Message then
            err.WriteLine "verify: the Chromium browser is not installed here. Run ./eclair verify install, then rerun."
        else
            err.WriteLine $"verify: the browser failed: {firstLine error.Message}"

        1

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
    with :? PlaywrightException as error ->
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

let private capture (page: IPage) (errors: ResizeArray<string>) (path: string) =
    page.AddInitScriptAsync(seed).GetAwaiter().GetResult () |> ignore

    open_ page path
    |> Result.bind (fun () -> settle page)
    |> Result.bind (fun () -> pageErrors errors)
    |> Result.map (fun () ->
        page.EvaluateAsync("() => document.fonts.ready").GetAwaiter().GetResult ()
        |> ignore

        let options = PageScreenshotOptions ()
        options.FullPage <- Nullable true
        page.ScreenshotAsync(options).GetAwaiter().GetResult ()
    )

let private findState stateName =
    match Verify.states |> List.tryFind (fun state -> state.Name = stateName) with
    | Some state -> Ok state
    | None ->
        let names = String.concat ", " Verify.stateNames
        Error $"verify: no state is named {stateName}. Known states: {names}."

let drive (out: TextWriter) (err: TextWriter) (journeyName: string) : int =
    match Verify.journeys |> List.tryFind (fun journey -> journey.Name = journeyName) with
    | None ->
        let names = String.concat ", " Verify.journeyNames
        err.WriteLine $"verify drive: no journey is named {journeyName}. Known journeys: {names}."
        1
    | Some journey ->
        let clock = Stopwatch.StartNew ()

        withPage
            err
            (fun page errors ->
                match open_ page journey.Path with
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

let screenshot (out: TextWriter) (err: TextWriter) (root: string) (stateName: string) : int =
    match findState stateName with
    | Error problem ->
        err.WriteLine problem
        1
    | Ok state ->
        let clock = Stopwatch.StartNew ()

        withPage
            err
            (fun page errors ->
                match capture page errors state.Path with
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
    | Ok state ->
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
                    match capture page errors state.Path with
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
