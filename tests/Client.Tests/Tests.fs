module Tests

open System
open System.IO
open Expecto
open Microsoft.AspNetCore.Components.Rendering
open Microsoft.AspNetCore.Components.RenderTree
open Microsoft.FSharp.Reflection
open Bolero
open ChessPlatform.Domain
open ChessPlatform.Contracts
open ChessPlatform.Client

let private wwwroot =
    Path.GetFullPath (Path.Combine (__SOURCE_DIRECTORY__, "../../src/client/wwwroot"))

let private stylesheets = [
    for path in Directory.GetFiles (wwwroot, "*.css") |> Array.sort ->
        nonNull (Path.GetFileName path), Stylesheet.rules (File.ReadAllText path)
]

let private square file rank : Square = { File = file; Rank = rank }

let private move fromFile fromRank toFile toRank : CoordinateMove = {
    From = square fromFile fromRank
    To = square toFile toRank
    Promotion = None
}

let private e2e4 = move 4 1 4 3
let private e7e5 = move 4 6 4 4

let private snapshot gameId moves : GameSnapshot = {
    GameId = gameId
    Fen = ""
    Turn = White
    WhitePlayerId = "alice"
    BlackPlayerId = "computer"
    Moves = moves
    Status = GameStatus.InProgress
}

let private playingGame = Model.fromSnapshot (snapshot "game_1" [ e2e4; e7e5 ])

let private playingModel = {
    Model.init "alice" with
        Screen = Playing playingGame
        Connection = Connected
        LatencyMs = Some 12
}

/// Every screen the client shows. A class that only a missing screen renders reads as unused.
let private screens = [
    "landing", Main.view (Main.init "alice") ignore
    "playing", Main.view playingModel ignore

    "error",
    Main.view
        {
            Model.init "alice" with
                Error = Some "The server is unreachable"
                Connection = Reconnecting
        }
        ignore
]

let private attributes name (node: Node) =
    use builder = new RenderTreeBuilder ()
    node.Invoke (obj (), builder, 0) |> ignore
    let frames = builder.GetFrames ()

    [
        for frame in frames.Array[.. frames.Count - 1] do
            if frame.FrameType = RenderTreeFrameType.Attribute && frame.AttributeName = name then
                match frame.AttributeValue with
                | :? string as value -> value
                | _ -> ()
    ]

let private registry =
    FSharpType.GetUnionCases typeof<Css>
    |> Array.map (fun case -> Css.name (nonNull (FSharpValue.MakeUnion (case, [||])) :?> Css))
    |> Set.ofArray

let private rendered =
    screens
    |> List.collect (snd >> attributes "class")
    |> List.collect (fun value -> List.ofArray (value.Split (' ', StringSplitOptions.RemoveEmptyEntries)))
    |> Set.ofList

let private styled =
    stylesheets
    |> List.collect (snd >> List.collect Stylesheet.classes)
    |> Set.ofList

let private listed (names: string seq) = String.Join (", ", names)

let classTests =
    testList "Classes" [
        test "the markup renders only classes that Css defines" {
            let unknown = rendered - registry

            Expect.isEmpty
                unknown
                $"The markup renders {listed unknown}, which Css does not define. Add a case to Css in src/client/Css.fs and render it with Css.classes"
        }

        test "the stylesheets style every class that Css defines" {
            let unstyled = registry - styled

            Expect.isEmpty
                unstyled
                $"Css defines {listed unstyled}, which no stylesheet in src/client/wwwroot styles. Add a rule, or delete the case"
        }

        test "the stylesheets style only classes that the markup renders" {
            let unused = styled - rendered

            Expect.isEmpty
                unused
                $"The stylesheets style {listed unused}, which no screen in Client.Tests renders. Delete the rule, or add the screen that renders it to screens"
        }

        test "the parser finds classes in compound selectors and @media, not in values or comments" {
            let css =
                """
                /* .commented { color: red } */
                @import url("tokens.css");
                .a .b:hover, .c > span { background: url(icon.png); }
                @media (max-width: 40rem) { .d { margin: 0; } }
                """

            let found = Stylesheet.rules css |> List.collect Stylesheet.classes
            Expect.equal found [ "a"; "b"; "c"; "d" ] "classes"
        }
    ]

let private rawValues = [
    for file, rules in stylesheets do
        if file <> "tokens.css" then
            for rule in rules do
                for property, value in rule.Declarations do
                    for raw in Stylesheet.rawValues property value ->
                        $"{file}: {rule.Selector} {{ {property}: {value} }} uses {raw}"
    for screen, node in screens do
        for style in attributes "style" node do
            for property, value in Stylesheet.declarations style do
                for raw in Stylesheet.rawValues property value -> $"the {screen} markup: style=\"{style}\" uses {raw}"
]

let tokenTests =
    testList "Tokens" [
        test "colours and lengths outside tokens.css come from custom properties" {
            Expect.isEmpty
                rawValues
                $"""Raw values outside tokens.css:
{String.Join (Environment.NewLine, rawValues)}
Add a custom property to src/client/wwwroot/tokens.css, then use var(...)"""
        }

        testList "the raw-value check" [
            for property, value, expected in
                [
                    "color", "#fff", [ "#fff" ]
                    "background", "rgba(0, 0, 0, 0.4)", [ "rgba(0, 0, 0, 0.4)" ]
                    "color", "Gold", [ "Gold" ]
                    "padding", "0 12px", [ "12px" ]
                    "margin", "-1.5rem auto", [ "-1.5rem" ]
                    "letter-spacing", "0.1em", [ "0.1em" ]
                    "min-height", "100vh", [ "100vh" ]
                    "width", "50%", [ "50%" ]
                    "margin", "1px", [ "1px" ]
                    "border-bottom", "1px solid var(--color-line)", []
                    "width", "100%", []
                    "padding", "0 0px", []
                    "color", "var(--color-gold)", []
                    "grid-template-columns", "repeat(8, var(--size-square))", []
                ] ->
                test $"{property}: {value}" { Expect.equal (Stylesheet.rawValues property value) expected "raw values" }
        ]
    ]

let private services: Main.Services = {
    SavePlayerId = fun _ -> ()
    PlayComputer = fun _ -> ()
    LeaveGame = fun _ -> ()
    Start = fun _ -> ()
}

let private next (model: Model) (msg: Msg) =
    let updated, (_: Elmish.Cmd<Msg>) = Main.update services msg model
    updated

let private screenOf (model: Model) =
    match model.Screen with
    | Playing game -> game
    | Landing -> failtest "expected the playing screen"

let gameTests =
    testList "Game" [
        test "a MovePlayed snapshot updates the board and ledger" {
            let started = {
                Model.init "alice" with
                    Screen = Playing (Model.fromSnapshot (snapshot "game_1" []))
            }

            let updated = next started (SnapshotReceived (snapshot "game_1" [ e2e4; e7e5 ]))
            let game = screenOf updated

            Expect.equal game.Ledger [ "e4"; "e5" ] "ledger"
            Expect.equal game.State.ActiveColor White "side to move"
            Expect.equal (Map.tryFind (4, 3) game.State.Board) (Some { Color = White; Type = Pawn }) "white pawn on e4"

            Expect.equal (Map.tryFind (4, 4) game.State.Board) (Some { Color = Black; Type = Pawn }) "black pawn on e5"
        }

        test "a snapshot for another game is ignored" {
            let started = {
                Model.init "alice" with
                    Screen = Playing (Model.fromSnapshot (snapshot "game_1" [ e2e4 ]))
            }

            let updated = next started (SnapshotReceived (snapshot "game_other" [ e2e4; e7e5 ]))
            Expect.equal updated started "model is unchanged"
        }

        test "the ledger rebuilds SAN and status by replay" {
            let moves = [ move 5 1 5 2; move 4 6 4 4; move 6 1 6 3; move 3 7 7 3 ]

            let state, ledger = Model.replay moves

            Expect.equal ledger [ "f3"; "e5"; "g4"; "Qh4#" ] "ledger"
            Expect.equal state.Status (Checkmate Black) "status"
        }

        test "the status banner names every game status" {
            Expect.equal (Model.statusText InProgress) "In progress" "in progress"
            Expect.equal (Model.statusText (Check White)) "White is in check" "check"
            Expect.equal (Model.statusText (Checkmate Black)) "Checkmate, Black wins" "checkmate"
            Expect.equal (Model.statusText Stalemate) "Stalemate" "stalemate"
            Expect.equal (Model.statusText (Draw "Fifty-move rule")) "Draw: Fifty-move rule" "draw"
        }

        test "connection states have display text" {
            Expect.equal (Model.connectionText Connecting) "connecting" "connecting"
            Expect.equal (Model.connectionText Connected) "connected" "connected"
            Expect.equal (Model.connectionText Reconnecting) "reconnecting" "reconnecting"
            Expect.equal (Model.connectionText Disconnected) "disconnected" "disconnected"
        }

        test "GameStarted opens the game and LeaveGame returns to the landing" {
            let started = next (Main.init "alice") (GameStarted (Ok playingGame))
            Expect.equal (screenOf started).Id "game_1" "game id"

            let left = next started LeaveGame
            Expect.equal left.Screen Landing "screen"
        }

        test "connection and latency messages update the model" {
            let connected = next (Main.init "alice") (ConnectionChanged Connected)
            Expect.equal connected.Connection Connected "connection"

            let measured = next connected (LatencyMeasured 27)
            Expect.equal measured.LatencyMs (Some 27) "latency"
        }
    ]

[<Tests>]
let allTests = testList "Client Tests" [ classTests; tokenTests; gameTests ]

[<EntryPoint>]
let main args = runTestsWithCLIArgs [] args allTests
