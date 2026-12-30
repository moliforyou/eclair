module Cli

type TestScope =
    | UnitSuites
    | InfraSuites
    | E2eSuites
    | AllSuites

type Command =
    | Build
    | Test of TestScope
    | Format of check: bool
    | Lint
    | Analyze
    | Layers of projects: string list
    | EnvUp
    | EnvDown of volumes: bool * dryRun: bool
    | EnvDoctor
    | Run of release: bool
    | DbReset of dryRun: bool
    | GameNew of white: string * black: string * moves: Game.MoveArg list
    | GameMove of gameId: string * move: Game.MoveArg * player: string
    | GameShow of gameId: string
    | GameWatch of gameId: string
    | VerifyInstall
    | VerifyDrive of journey: string
    | VerifyScreenshot of state: string
    | VerifyDiff of state: string
    | Setup

[<NoEquality; NoComparison>]
type Entry = {
    Name: string
    Usage: string
    Summary: string
    Details: string
    Options: (string * string) list
    Example: string
    Parse: string list -> Command option
}

let private noArgs command args =
    match args with
    | [] -> Some command
    | _ -> None

let private isValue (arg: string) = not (arg.StartsWith '-')

type private NewGameFlags = {
    VsComputer: bool
    White: string option
    Black: string option
    Moves: Game.MoveArg list option
}

let rec private newGameFlags flags args =
    match args with
    | [] -> Some flags
    | "--vs-computer" :: rest when not flags.VsComputer -> newGameFlags { flags with VsComputer = true } rest
    | "--white" :: id :: rest when flags.White.IsNone && isValue id -> newGameFlags { flags with White = Some id } rest
    | "--black" :: id :: rest when flags.Black.IsNone && isValue id -> newGameFlags { flags with Black = Some id } rest
    | "--moves" :: moves :: rest when flags.Moves.IsNone ->
        Game.parseMoves moves
        |> Option.bind (fun moves -> newGameFlags { flags with Moves = Some moves } rest)
    | _ -> None

let private newGame flags =
    let white = Option.defaultValue "white" flags.White

    match flags with
    | { VsComputer = false } ->
        Some (GameNew (white, Option.defaultValue "black" flags.Black, Option.defaultValue [] flags.Moves))
    | { Moves = Some _ }
    | { White = Some _; Black = Some _ } -> None
    | { Black = Some black } -> Some (GameNew (Game.computer, black, []))
    | _ -> Some (GameNew (white, Game.computer, []))

let rec private moveArgs positional player args =
    match args with
    | [] -> Some (List.rev positional, player)
    | "--as" :: name :: rest when Option.isNone player && isValue name -> moveArgs positional (Some name) rest
    | arg :: rest when isValue arg -> moveArgs (arg :: positional) player rest
    | _ -> None

let private journeyList = String.concat ", " Verify.journeyNames
let private stateList = String.concat ", " Verify.stateNames

let entries = [
    {
        Name = "build"
        Usage = "build"
        Summary = "Build the solution."
        Details = "Runs dotnet build ChessPlatform.slnx. Warnings are errors."
        Options = []
        Example = "./eclair build"
        Parse = noArgs Build
    }
    {
        Name = "test"
        Usage = "test [--unit|--infra|--e2e]"
        Summary = "Build once, then run the test suites in parallel."
        Details =
            "Builds the solution, then runs each tests/*/*.fsproj with dotnet test --no-build. Each suite prints its output as one block when it finishes. With no flag, runs the unit and infra suites. With --e2e, runs every verify journey and screenshot diff against the running app instead."
        Options = [
            "--unit", "Run only the unit suites: every suite except tests/Infra.Tests."
            "--infra", "Run only tests/Infra.Tests. It needs Docker running (Testcontainers)."
            "--e2e",
            "Run verify drive for every journey and verify diff for every state. Needs the app running (./eclair run) and the browser (./eclair verify install)."
        ]
        Example = "./eclair test --unit"
        Parse =
            fun args ->
                match List.distinct (List.sort args) with
                | []
                | [ "--infra"; "--unit" ] -> Some (Test AllSuites)
                | [ "--unit" ] -> Some (Test UnitSuites)
                | [ "--infra" ] -> Some (Test InfraSuites)
                | [ "--e2e" ] -> Some (Test E2eSuites)
                | _ -> None
    }
    {
        Name = "format"
        Usage = "format [--check]"
        Summary = "Format the F# in src, tests and tools with Fantomas."
        Details = "Runs dotnet fantomas src tests tools."
        Options = [ "--check", "Change nothing. Exit 1 if any file needs formatting." ]
        Example = "./eclair format --check"
        Parse =
            function
            | [] -> Some (Format false)
            | [ "--check" ] -> Some (Format true)
            | _ -> None
    }
    {
        Name = "lint"
        Usage = "lint"
        Summary = "Check formatting and layer rules without changing files."
        Details = "Runs format --check, then layers."
        Options = []
        Example = "./eclair lint"
        Parse = noArgs Lint
    }
    {
        Name = "analyze"
        Usage = "analyze"
        Summary = "Build, then run the F# analyzers over every project."
        Details =
            $"Runs fsharp-analyzers on every .fsproj under src, tools and tests, with the FSharpAnalyzer packages listed in {Analyzers.versionsFile}. Any warning or error fails the run, and so does a project that does not type check. Hints are not enforced."
        Options = []
        Example = "./eclair analyze"
        Parse = noArgs Analyze
    }
    {
        Name = "layers"
        Usage = "layers [fsproj...]"
        Summary = "Check project references and packages against the layer rules."
        Details =
            $"With no arguments, checks every .fsproj under src and tools. Projects under tests are exempt. The rules live in {LayerRules.ruleFile}. Exits 1 if any project breaks them."
        Options = [ "fsproj...", "Check only these project files." ]
        Example = "./eclair layers src/backend/Domain/ChessPlatform.Domain.fsproj"
        Parse =
            fun args ->
                if args |> List.exists _.StartsWith('-') then
                    None
                else
                    Some (Layers args)
    }
    {
        Name = "env"
        Usage = "env up | down [--volumes] [--dry-run] | doctor"
        Summary = "Start, stop or check Postgres, Redis and the Runner."
        Details =
            "up runs docker compose up -d --wait, which returns once both are healthy. down runs docker compose down. doctor checks that Docker is running, Postgres and Redis are healthy, the Runner owns port 5000, and the Runner build is newer than its sources. It prints each failure with the command that fixes it, and exits 1 if any check fails."
        Options = [
            "--volumes", "down: also delete the volumes, which deletes every game in Postgres."
            "--dry-run", "down: print what would be stopped and removed, and change nothing."
        ]
        Example = "./eclair env doctor --json"
        Parse =
            function
            | [ "up" ] -> Some EnvUp
            | "down" :: flags when flags |> List.forall (fun flag -> flag = "--volumes" || flag = "--dry-run") ->
                Some (EnvDown (List.contains "--volumes" flags, List.contains "--dry-run" flags))
            | [ "doctor" ] -> Some EnvDoctor
            | _ -> None
    }
    {
        Name = "run"
        Usage = "run [--release]"
        Summary = "Start the backend (WebApi and BackgroundWorkers) in the background and wait until it serves :5000."
        Details =
            "Builds src/backend/ChessPlatform.Runner, starts it detached with its output in .eclair/runner.log and its pid in .eclair/runner.pid, then waits until GET http://localhost:5000/api/games/__probe answers 404. If the Runner already owns port 5000, says so and exits 0. If another process owns it, names that process and exits 1. If the Runner exits, answers anything but 404, or takes over 30 s, eclair stops it, prints the end of its log and exits 1. It needs Postgres and Redis, so run ./eclair env up first. Stop it with kill $(cat .eclair/runner.pid)."
        Options = [ "--release", "Build and run the Release configuration instead of Debug." ]
        Example = "./eclair run"
        Parse =
            function
            | [] -> Some (Run false)
            | [ "--release" ] -> Some (Run true)
            | _ -> None
    }
    {
        Name = "db"
        Usage = "db reset [--dry-run]"
        Summary = "Delete every game: truncate the Postgres Games table and flush Redis."
        Details =
            "Runs TRUNCATE games in the chess-postgres container and FLUSHALL in the chess-redis container, through docker exec, then prints how many games and keys it deleted. Both containers must be running (./eclair env up). The Runner can stay up."
        Options = [
            "--dry-run", "Print how many games and Redis keys reset would delete, and change nothing."
        ]
        Example = "./eclair db reset --dry-run"
        Parse =
            function
            | [ "reset" ] -> Some (DbReset false)
            | [ "reset"; "--dry-run" ] -> Some (DbReset true)
            | _ -> None
    }
    {
        Name = "game"
        Usage =
            "game new [--vs-computer] [--white <player>] [--black <player>] [--moves \"e2e4 e7e5 ...\"] | move <id> <from><to>[q|r|b|n] --as <player> | show <id> | watch <id>"
        Summary = "Create, play, show and watch games through the Runner's HTTP API and SignalR hub on :5000."
        Details =
            "new creates a game with a fresh id and prints it. White defaults to the player white and Black to black. --vs-computer makes the side you leave out the player computer, which the Runner moves for. --moves plays the given moves in turn, as White then Black. move plays one move as the given player, which is the id sent in X-User-Id. A move is the from and to squares, plus the promotion piece if any: e2e4, e7e8q. Moves are not SAN, because reading SAN needs the position, and eclair references no app project. show prints the players, the status, the FEN, the board and the moves. watch prints each MovePlayed event the hub sends for the game until Ctrl-C. With --json, watch prints each event as one JSON line before the summary line. Every game command needs the Runner (./eclair run)."
        Options = [
            "--vs-computer",
            "new: the side you leave out of --white and --black is the computer, so give at most one of them. Not with --moves, because the computer replies to each move itself."
            "--white, --black", "new: the player ids for White and Black."
            "--moves", "new: moves to play after creating the game, in one argument, separated by spaces."
            "--as", "move: the player id that plays the move."
        ]
        Example = "./eclair game new --white a --black b --moves \"e2e4 e7e5\""
        Parse =
            function
            | "new" :: flags ->
                newGameFlags
                    {
                        VsComputer = false
                        White = None
                        Black = None
                        Moves = None
                    }
                    flags
                |> Option.bind newGame
            | "move" :: args ->
                match moveArgs [] None args with
                | Some ([ id; move ], Some player) ->
                    Game.parseMove move |> Option.map (fun move -> GameMove (id, move, player))
                | _ -> None
            | [ "show"; id ] when isValue id -> Some (GameShow id)
            | [ "watch"; id ] when isValue id -> Some (GameWatch id)
            | _ -> None
    }
    {
        Name = "verify"
        Usage = "verify install | drive <journey> | screenshot <state> | diff <state>"
        Summary =
            "Drive the client in headless Chromium: install its browser, run journeys, capture or compare screenshots."
        Details =
            $"""Needs the app served on http://localhost:5000 (./eclair run) and the browser (./eclair verify install). install runs Playwright's own installer in-process, so no Node or PowerShell is needed. drive checks a journey against the running app, finding elements by data-testid. screenshot captures a state as a full-page 1280x800 PNG to tests/baselines/<state>.png. diff captures the state again and compares it pixel by pixel with that baseline; when they differ it writes a red-marked diff image to .eclair/diffs/<state>.png and exits 1. Known journeys: {journeyList}. Known states: {stateList}."""
        Options = [
            "install", "Download the Chromium build that Playwright 1.63.0 uses."
            "drive <journey>", "Run a journey against the running app and exit 1 on the first failure."
            "screenshot <state>", "Capture a state and write its baseline under tests/baselines."
            "diff <state>", "Compare the running state with its baseline; writes a diff image on mismatch."
        ]
        Example = "./eclair verify drive landing"
        Parse =
            function
            | [ "install" ] -> Some VerifyInstall
            | [ "drive"; journey ] when List.contains journey Verify.journeyNames -> Some (VerifyDrive journey)
            | [ "screenshot"; state ] when List.contains state Verify.stateNames -> Some (VerifyScreenshot state)
            | [ "diff"; state ] when List.contains state Verify.stateNames -> Some (VerifyDiff state)
            | _ -> None
    }
    {
        Name = "setup"
        Usage = "setup"
        Summary = "Restore the dotnet tools and turn on the repo's git hooks."
        Details = "Runs dotnet tool restore, then git config core.hooksPath .githooks. Run it once after cloning."
        Options = []
        Example = "./eclair setup"
        Parse = noArgs Setup
    }
]

let globalOptions = [
    "--json", "End with one JSON summary line on stdout. All other output goes to stderr."
    "--help, -h", "Show help for eclair or for one command."
]

[<NoEquality; NoComparison>]
type Request =
    | Execute of Command * json: bool
    | Help of Entry option
    | Misuse of message: string

let private isHelp arg = arg = "--help" || arg = "-h"

let parse (argv: string list) =
    let args = argv |> List.filter (fun arg -> arg <> "--json" && not (isHelp arg))

    let find name =
        entries |> List.tryFind (fun entry -> entry.Name = name)

    let unknown name =
        Misuse $"unknown command \"{name}\". Run ./eclair --help to list the commands."

    match args with
    | []
    | [ "help" ] -> Help None
    | [ "help"; name ] -> find name |> Option.map (Some >> Help) |> Option.defaultValue (unknown name)
    | name :: rest ->
        match find name with
        | None -> unknown name
        | Some entry when List.exists isHelp argv -> Help (Some entry)
        | Some entry ->
            match entry.Parse rest with
            | Some command -> Execute (command, List.contains "--json" argv)
            | None ->
                Misuse
                    $"""{name} does not take "{String.concat " " rest}". Run ./eclair {name} --help to see its usage."""

let private table rows =
    let width = rows |> List.map (fst >> String.length) |> List.max

    rows
    |> List.map (fun (name: string, text) -> $"  {name.PadRight width}  {text}")

let overview () =
    [
        "eclair: one command for building, testing and running eclair."
        ""
        "Usage: ./eclair <command> [options]"
        ""
        "Commands:"
        yield! table (entries |> List.map (fun entry -> entry.Name, entry.Summary))
        ""
        "Global options:"
        yield! table globalOptions
        ""
        "Example: ./eclair test --unit"
        "Run ./eclair <command> --help for a command's options and an example."
    ]
    |> String.concat "\n"

let detail entry =
    [
        $"Usage: ./eclair {entry.Usage}"
        ""
        entry.Summary
        entry.Details
        ""
        "Options:"
        yield! table (entry.Options @ globalOptions)
        ""
        $"Example: {entry.Example}"
    ]
    |> String.concat "\n"
