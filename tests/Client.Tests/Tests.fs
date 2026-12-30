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

let private startState, _ = Model.replay []

let private selectionAt (game: GameSession) position : Selection = {
    From = position
    Moves =
        Game.allLegalMoves game.State
        |> List.filter (fun move -> fst (Game.moveFromTo move) = position)
}

let private selectedModel = {
    Model.init "alice" with
        Screen = Playing (Model.fromSnapshot (snapshot "game_1" []))
        Selected = Some (selectionAt (Model.fromSnapshot (snapshot "game_1" [])) (6, 0))
}

let private promotionMoves = [
    move 0 1 0 3
    move 7 6 7 5
    move 0 3 0 4
    move 7 5 7 4
    move 0 4 0 5
    move 6 6 6 5
    move 0 5 1 6
    move 6 5 6 4
]

let private promotionGame =
    Model.fromSnapshot (snapshot "game_promo" promotionMoves)

let private promotionModel = {
    Model.init "alice" with
        Screen = Playing promotionGame
        Selected = Some (selectionAt promotionGame (1, 6))
        PendingPromotion = Some { From = (1, 6); To = (0, 7) }
}

let private checkGame =
    Model.fromSnapshot (snapshot "game_check" [ move 4 1 4 3; move 5 6 5 4; move 3 0 7 4 ])

let private checkModel = {
    Model.init "alice" with
        Screen = Playing checkGame
}

let private foolGame =
    Model.fromSnapshot (snapshot "game_fool" [ move 5 1 5 2; move 4 6 4 4; move 6 1 6 3; move 3 7 7 3 ])

let private gameOverModel = {
    Model.init "alice" with
        Screen = Playing foolGame
}

let private queuedModel = {
    Model.init "alice" with
        Queued = true
}

/// Every screen the client shows. A class that only a missing screen renders reads as unused.
let private screens = [
    "landing", Main.view (Main.init "alice") ignore
    "playing", Main.view playingModel ignore
    "selected", Main.view selectedModel ignore
    "promotion", Main.view promotionModel ignore
    "check", Main.view checkModel ignore
    "queued", Main.view queuedModel ignore
    "game-over", Main.view gameOverModel ignore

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

type private RecordedMove = {
    GameId: string
    PlayerId: string
    Move: CoordinateMove
}

let private services: Main.Services = {
    SavePlayerId = fun _ -> ()
    PlayComputer = fun _ -> ()
    LeaveGame = fun _ -> ()
    SubmitMove = fun _ _ _ -> ()
    FindOpponent = fun _ -> ()
    CancelMatchmaking = fun _ -> ()
    ResetGame = fun _ _ -> ()
    Start = fun _ -> ()
}

let private recordingServices () : Main.Services * ResizeArray<RecordedMove> =
    let recorded = ResizeArray<RecordedMove> ()

    {
        SavePlayerId = fun _ -> ()
        PlayComputer = fun _ -> ()
        LeaveGame = fun _ -> ()
        SubmitMove =
            fun gameId playerId move ->
                recorded.Add {
                    GameId = gameId
                    PlayerId = playerId
                    Move = move
                }
        FindOpponent = fun _ -> ()
        CancelMatchmaking = fun _ -> ()
        ResetGame = fun _ _ -> ()
        Start = fun _ -> ()
    },
    recorded

type private RecordedActions = {
    mutable SavedPlayers: string list
    mutable QueuedPlayers: string list
    mutable CancelledPlayers: string list
    mutable ComputerGames: string list
    mutable ResetGames: (string * string) list
}

let private actionServices () : Main.Services * RecordedActions =
    let actions: RecordedActions = {
        SavedPlayers = []
        QueuedPlayers = []
        CancelledPlayers = []
        ComputerGames = []
        ResetGames = []
    }

    {
        SavePlayerId = fun id -> actions.SavedPlayers <- actions.SavedPlayers @ [ id ]
        PlayComputer = fun id -> actions.ComputerGames <- actions.ComputerGames @ [ id ]
        LeaveGame = fun () -> ()
        SubmitMove = fun _ _ _ -> ()
        FindOpponent = fun id -> actions.QueuedPlayers <- actions.QueuedPlayers @ [ id ]
        CancelMatchmaking = fun id -> actions.CancelledPlayers <- actions.CancelledPlayers @ [ id ]
        ResetGame = fun gameId playerId -> actions.ResetGames <- actions.ResetGames @ [ gameId, playerId ]
        Start = fun _ -> ()
    },
    actions

let private nextWith (services: Main.Services) (model: Model) (msg: Msg) =
    let updated, (_: Elmish.Cmd<Msg>) = Main.update services msg model
    updated

let private next (model: Model) (msg: Msg) = nextWith services model msg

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

let private startModel = {
    Model.init "alice" with
        Screen = Playing (Model.fromSnapshot (snapshot "game_1" []))
}

let private moveTests =
    testList "Moves" [
        test "selecting a piece yields Domain's legal targets" {
            let services, recorded = recordingServices ()
            let selected = nextWith services startModel (SquareClicked (6, 0))

            match selected.Selected with
            | Some selection ->
                Expect.equal (Model.selectionTargets selection |> List.sort) [ (5, 2); (7, 2) ] "knight targets from g1"
            | None -> failtest "expected g1 to be selected"

            Expect.isEmpty recorded "selection sends no move request"
        }

        test "clicking a legal target emits exactly one move request" {
            let services, recorded = recordingServices ()
            let selected = nextWith services startModel (SquareClicked (6, 0))
            let moved = nextWith services selected (SquareClicked (5, 2))

            Expect.equal recorded.Count 1 "one request"
            let request = recorded[0]
            Expect.equal request.GameId "game_1" "game id"
            Expect.equal request.PlayerId "alice" "player id"
            Expect.equal request.Move.From { File = 6; Rank = 0 } "from square"
            Expect.equal request.Move.To { File = 5; Rank = 2 } "to square"
            Expect.equal request.Move.Promotion None "promotion"
            Expect.isNone moved.Selected "selection clears"
            Expect.isNone moved.PendingPromotion "no promotion"
        }

        test "clicking an illegal square sends no move request" {
            let services, recorded = recordingServices ()
            let selected = nextWith services startModel (SquareClicked (6, 0))
            let rejected = nextWith services selected (SquareClicked (6, 2))

            Expect.isEmpty recorded "no request"
            Expect.isNone rejected.Selected "selection clears"
        }

        test "nothing is selectable when it is not the player's turn" {
            let services, recorded = recordingServices ()

            let blackTurn = {
                Model.init "alice" with
                    Screen = Playing (Model.fromSnapshot (snapshot "game_1" [ e2e4 ]))
            }

            let clicked = nextWith services blackTurn (SquareClicked (6, 0))
            Expect.isNone clicked.Selected "not selected"
            Expect.isEmpty recorded "no request"

            let command = nextWith services { blackTurn with Command = "Nf3" } SubmitCommand
            Expect.isSome command.Error "SAN is rejected out of turn"
            Expect.isEmpty recorded "no request from SAN out of turn"
        }

        test "nothing is selectable when the game is over" {
            let services, recorded = recordingServices ()

            let fool =
                Model.fromSnapshot (snapshot "game_over" [ move 5 1 5 2; move 4 6 4 4; move 6 1 6 3; move 3 7 7 3 ])

            let model = {
                Model.init "alice" with
                    Screen = Playing fool
            }

            let clicked = nextWith services model (SquareClicked (6, 0))
            Expect.isNone clicked.Selected "not selected"
            Expect.isEmpty recorded "no request"
        }

        test "promotion opens the picker, cancel sends nothing, and a choice submits once" {
            let services, recorded = recordingServices ()

            let model = {
                Model.init "alice" with
                    Screen = Playing promotionGame
            }

            let selected = nextWith services model (SquareClicked (1, 6))
            let pending = nextWith services selected (SquareClicked (0, 7))
            Expect.isSome pending.PendingPromotion "picker opens"
            Expect.isEmpty recorded "no request before the choice"

            let cancelled = nextWith services pending PromotionCancelled
            Expect.isNone cancelled.PendingPromotion "picker closes"
            Expect.isNone cancelled.Selected "selection clears"
            Expect.isEmpty recorded "cancel sends no request"

            let reopened = nextWith services cancelled (SquareClicked (1, 6))
            let pendingAgain = nextWith services reopened (SquareClicked (0, 7))
            let chosen = nextWith services pendingAgain (PromotionChosen Knight)

            Expect.equal recorded.Count 1 "one request"
            let request = recorded[0]
            Expect.equal request.Move.From { File = 1; Rank = 6 } "from b7"
            Expect.equal request.Move.To { File = 0; Rank = 7 } "to a8"
            Expect.equal request.Move.Promotion (Some Knight) "promotes to knight"
            Expect.isNone chosen.PendingPromotion "picker closes after choice"
            Expect.isNone chosen.Selected "selection clears after choice"
        }

        test "valid SAN submits one move and invalid SAN shows an error with no request" {
            let validServices, validRecorded = recordingServices ()
            let typed = nextWith validServices startModel (CommandEdited "Nf3")
            let moved = nextWith validServices typed SubmitCommand

            Expect.equal validRecorded.Count 1 "one request"
            let request = validRecorded[0]
            Expect.equal request.Move.From { File = 6; Rank = 0 } "from g1"
            Expect.equal request.Move.To { File = 5; Rank = 2 } "to f3"
            Expect.equal moved.Command "" "command clears"
            Expect.isNone moved.Error "no error"

            let invalidServices, invalidRecorded = recordingServices ()
            let typedBad = nextWith invalidServices startModel (CommandEdited "Nf9")
            let rejected = nextWith invalidServices typedBad SubmitCommand

            Expect.isEmpty invalidRecorded "no request"
            Expect.isSome rejected.Error "error shown"
            Expect.equal rejected.Command "Nf9" "command stays for correction"
        }

        test "flip perspective toggles the board orientation" {
            let flipped = next startModel FlipPerspective
            Expect.isTrue flipped.Flipped "flipped"

            let restored = next flipped FlipPerspective
            Expect.isFalse restored.Flipped "restored"
        }
    ]

let private matchmakingTests =
    testList "Matchmaking" [
        test "Find Opponent queues the player and Cancel removes them" {
            let services, actions = actionServices ()
            let queued = nextWith services (Main.init "alice") FindOpponent

            Expect.isTrue queued.Queued "queued"
            Expect.equal actions.QueuedPlayers [ "alice" ] "enqueue call"
            Expect.isNone queued.Error "no error"

            let cancelled = nextWith services queued CancelMatchmaking
            Expect.isFalse cancelled.Queued "not queued"
            Expect.equal actions.CancelledPlayers [ "alice" ] "cancel call"
        }

        test "a match clears the queue and opens the game" {
            let services, _ = actionServices ()
            let queued = nextWith services (Main.init "alice") FindOpponent
            let started = nextWith services queued (GameStarted (Ok playingGame))

            Expect.isFalse started.Queued "queue cleared"
            Expect.equal (screenOf started).Id "game_1" "game id"
        }

        test "a queue failure leaves the queue and shows an error" {
            let services, _ = actionServices ()
            let queued = nextWith services (Main.init "alice") FindOpponent
            let failed = nextWith services queued (Failed "Matchmaking is offline")

            Expect.isFalse failed.Queued "queue cleared"
            Expect.equal failed.Error (Some "Matchmaking is offline") "error"
        }

        test "editing the player id while queued cancels the old id" {
            let services, actions = actionServices ()
            let queued = nextWith services (Main.init "alice") FindOpponent
            let edited = nextWith services queued (PlayerIdEdited "bob")

            Expect.isFalse edited.Queued "queue cleared"
            Expect.equal edited.PlayerId "bob" "new player id"
            Expect.equal actions.CancelledPlayers [ "alice" ] "old id cancelled"
            Expect.equal actions.SavedPlayers [ "bob" ] "new id saved"
        }
    ]

let private overlayTests =
    testList "Overlay" [
        test "the game-over overlay names every result" {
            Expect.equal (Model.resultTitle (Checkmate White)) "White Wins!" "white mate"
            Expect.equal (Model.resultTitle (Checkmate Black)) "Black Wins!" "black mate"
            Expect.equal (Model.resultTitle Stalemate) "Stalemate" "stalemate"
            Expect.equal (Model.resultTitle (Draw "Fifty-move rule")) "Draw" "draw"
            Expect.equal (Model.resultDetail (Checkmate Black)) "Checkmate - the game is over." "mate detail"
            Expect.equal (Model.resultDetail Stalemate) "No legal moves - stalemate." "stalemate detail"
            Expect.equal (Model.resultDetail (Draw "Fifty-move rule")) "Draw: Fifty-move rule" "draw detail"
        }

        test "Play Again starts a new computer game" {
            let services, actions = actionServices ()
            let updated = nextWith services gameOverModel PlayAgain

            Expect.equal actions.ComputerGames [ "alice" ] "play computer call"
            Expect.isNone updated.Error "no error"
        }

        test "Reset Game resets the computer game and clears input" {
            let services, actions = actionServices ()

            let model = {
                gameOverModel with
                    Command = "Nf3"
                    Selected = Some { From = (6, 0); Moves = [] }
                    PendingPromotion = Some { From = (1, 6); To = (0, 7) }
                    Error = Some "old error"
            }

            let updated = nextWith services model ResetGame

            Expect.equal actions.ResetGames [ "game_fool", "alice" ] "reset call"
            Expect.equal updated.Command "" "command cleared"
            Expect.isNone updated.Selected "selection cleared"
            Expect.isNone updated.PendingPromotion "promotion cleared"
            Expect.isNone updated.Error "error cleared"
        }
    ]

[<Tests>]
let allTests =
    testList "Client Tests" [ classTests; tokenTests; gameTests; moveTests; matchmakingTests; overlayTests ]

[<EntryPoint>]
let main args = runTestsWithCLIArgs [] args allTests
