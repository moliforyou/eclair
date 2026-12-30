module ChessPlatform.Client.Main

open System
open Elmish
open Bolero
open Bolero.Html
open Microsoft.JSInterop
open ChessPlatform.Domain
open ChessPlatform.Contracts

[<NoEquality; NoComparison>]
type Services = {
    SavePlayerId: string -> unit
    PlayComputer: string -> unit
    LeaveGame: unit -> unit
    SubmitMove: string -> string -> CoordinateMove -> unit
    FindOpponent: string -> unit
    CancelMatchmaking: string -> unit
    ResetGame: string -> string -> unit
    Start: (Msg -> unit) -> unit
}

let init playerId = Model.init playerId

let private clearSelection (model: Model) = {
    model with
        Selected = None
        PendingPromotion = None
}

let private submitMove (services: Services) (model: Model) (game: GameSession) (move: Move) =
    services.SubmitMove game.Id model.PlayerId (CoordinateMove.ofMove move)

    {
        model with
            Selected = None
            PendingPromotion = None
            Command = ""
            Error = None
    },
    Cmd.none

let update (services: Services) msg model =
    match msg with
    | PlayerIdEdited id ->
        if model.Queued then
            let previous = model.PlayerId

            services.SavePlayerId id
            services.CancelMatchmaking previous

            {
                model with
                    PlayerId = id
                    Queued = false
            },
            Cmd.none
        else
            { model with PlayerId = id }, Cmd.ofEffect (fun _ -> services.SavePlayerId id)
    | PlayComputer -> { model with Error = None }, Cmd.ofEffect (fun _ -> services.PlayComputer model.PlayerId)
    | PlayAgain ->
        services.PlayComputer model.PlayerId
        { model with Error = None }, Cmd.none
    | FindOpponent ->
        services.FindOpponent model.PlayerId

        {
            model with
                Queued = true
                Error = None
        },
        Cmd.none
    | CancelMatchmaking ->
        services.CancelMatchmaking model.PlayerId

        {
            model with
                Queued = false
                Error = None
        },
        Cmd.none
    | ResetGame ->
        match model.Screen with
        | Playing game ->
            services.ResetGame game.Id model.PlayerId

            {
                model with
                    Selected = None
                    PendingPromotion = None
                    Command = ""
                    Error = None
            },
            Cmd.none
        | Landing -> model, Cmd.none
    | LeaveGame ->
        {
            model with
                Screen = Landing
                Error = None
                Selected = None
                PendingPromotion = None
                Command = ""
        },
        Cmd.ofEffect (fun _ -> services.LeaveGame ())
    | GameStarted (Ok game) ->
        {
            model with
                Screen = Playing game
                Queued = false
                Error = None
                Selected = None
                PendingPromotion = None
                Command = ""
        },
        Cmd.none
    | GameStarted (Error problem) ->
        {
            model with
                Queued = false
                Error = Some problem
        },
        Cmd.none
    | Failed problem ->
        {
            model with
                Queued = false
                Error = Some problem
        },
        Cmd.none
    | SnapshotReceived snapshot ->
        match model.Screen with
        | Playing game when game.Id = snapshot.GameId ->
            {
                model with
                    Screen = Playing (Model.fromSnapshot snapshot)
                    Selected = None
                    PendingPromotion = None
                    Error = None
            },
            Cmd.none
        | _ -> model, Cmd.none
    | ConnectionChanged connection -> { model with Connection = connection }, Cmd.none
    | LatencyMeasured milliseconds ->
        {
            model with
                LatencyMs = Some milliseconds
        },
        Cmd.none
    | SquareClicked position ->
        match model.Screen with
        | Playing game when Model.isPlayerTurn model.PlayerId game && model.PendingPromotion.IsNone ->
            let legal = Game.allLegalMoves game.State

            match model.Selected with
            | Some selection when Model.selectionTargets selection |> List.contains position ->
                let matching =
                    selection.Moves
                    |> List.filter (fun move -> snd (Game.moveFromTo move) = position)

                if matching |> List.exists Model.isPromotionMove then
                    {
                        model with
                            PendingPromotion = Some { From = selection.From; To = position }
                    },
                    Cmd.none
                else
                    match matching with
                    | move :: _ -> submitMove services model game move
                    | [] -> clearSelection model, Cmd.none
            | Some selection when selection.From = position -> clearSelection model, Cmd.none
            | _ ->
                match Game.pieceAt game.State.Board position with
                | Some piece when Some piece.Color = Model.playerColor model.PlayerId game ->
                    let moves = legal |> List.filter (fun move -> fst (Game.moveFromTo move) = position)

                    {
                        model with
                            Selected = Some { From = position; Moves = moves }
                            PendingPromotion = None
                            Error = None
                    },
                    Cmd.none
                | _ -> clearSelection model, Cmd.none
        | _ -> model, Cmd.none
    | PromotionChosen pieceType ->
        match model.Screen, model.PendingPromotion, model.Selected with
        | Playing game, Some pending, Some selection when Model.isPlayerTurn model.PlayerId game ->
            let matching =
                selection.Moves
                |> List.filter (fun move ->
                    let from, target = Game.moveFromTo move

                    from = pending.From
                    && target = pending.To
                    && (
                        match move with
                        | Promotion (_, _, promoted)
                        | PromotionCapture (_, _, _, promoted) -> promoted = pieceType
                        | _ -> false
                    )
                )

            match matching with
            | move :: _ -> submitMove services model game move
            | [] -> clearSelection model, Cmd.none
        | _ -> clearSelection model, Cmd.none
    | PromotionCancelled -> clearSelection model, Cmd.none
    | CommandEdited text ->
        {
            model with
                Command = text
                Error = None
        },
        Cmd.none
    | SubmitCommand ->
        match model.Screen with
        | Playing _ when model.PendingPromotion.IsSome ->
            {
                model with
                    Error = Some "Choose a promotion piece or cancel."
            },
            Cmd.none
        | Playing game when not (Model.isPlayerTurn model.PlayerId game) ->
            {
                model with
                    Error = Some "You cannot move now."
            },
            Cmd.none
        | Playing game ->
            let text = model.Command.Trim ()

            if String.IsNullOrEmpty text then
                {
                    model with
                        Error = Some "Enter a move in SAN, such as Nf3."
                },
                Cmd.none
            else
                match San.parse game.State text with
                | Ok move -> submitMove services model game move
                | Error error ->
                    {
                        model with
                            Error = Some (Model.sanErrorText text error)
                    },
                    Cmd.none
        | Landing -> model, Cmd.none
    | FlipPerspective ->
        {
            model with
                Flipped = not model.Flipped
        },
        Cmd.none

let private glyph pieceType =
    match pieceType with
    | King -> "♚"
    | Queen -> "♛"
    | Rook -> "♜"
    | Bishop -> "♝"
    | Knight -> "♞"
    | Pawn -> "♟"

let private pieceView piece =
    span {
        Css.classes [
            Css.Piece
            match piece.Color with
            | White -> Css.WhitePiece
            | Black -> Css.BlackPiece
        ]

        glyph piece.Type
    }

let private boardView (model: Model) (game: GameSession option) dispatch =
    let board =
        match game with
        | Some game -> game.State.Board
        | None -> (Game.newGame ()).Board

    let selectedFrom = model.Selected |> Option.map _.From

    let targets =
        model.Selected |> Option.map Model.selectionTargets |> Option.defaultValue []

    let lastMoveSquares =
        match game |> Option.bind Model.lastMove with
        | Some (from, target) -> [ from; target ]
        | None -> []

    let checkedSquare = game |> Option.bind Model.checkedKing

    let playable =
        match game with
        | Some game -> Model.isPlayerTurn model.PlayerId game && model.PendingPromotion.IsNone
        | None -> false

    let squares =
        if model.Flipped then
            [
                for rank in 0..7 do
                    for file in 7..-1..0 -> file, rank
            ]
        else
            [
                for rank in 7..-1..0 do
                    for file in 0..7 -> file, rank
            ]

    div {
        Css.classes [ Css.Board ]
        "data-testid" => "board"
        "role" => "img"
        "aria-label" => "Chess board"
        "aria-disabled" => if playable then "false" else "true"

        for (file, rank) in squares do
            let position = file, rank

            div {
                Css.classes [
                    Css.Square
                    if (file + rank) % 2 = 0 then
                        Css.DarkSquare
                    else
                        Css.LightSquare
                    if lastMoveSquares |> List.contains position then
                        Css.LastMove
                    if targets |> List.contains position then
                        Css.LegalTarget
                    if selectedFrom = Some position then
                        Css.SelectedSquare
                    if checkedSquare = Some position then
                        Css.InCheck
                ]

                "data-square" => FenParser.positionToAlgebraic position
                on.click (fun _ -> dispatch (SquareClicked position))

                match Map.tryFind position board with
                | Some piece -> pieceView piece
                | None -> empty ()
            }
    }

let private errorView (model: Model) =
    match model.Error with
    | Some problem ->
        p {
            Css.classes [ Css.Error ]
            "data-testid" => "error"
            problem
        }
    | None -> empty ()

let private landingView (model: Model) dispatch =
    main {
        Css.classes [ Css.Landing ]

        h1 {
            Css.classes [ Css.Title ]
            "ECLAIR"
        }

        p {
            Css.classes [ Css.Subtitle ]
            "Next-gen neural chess platform"
        }

        errorView model

        div {
            Css.classes [ Css.Panels ]

            section {
                Css.classes [ Css.Panel ]

                label {
                    Css.classes [ Css.PanelHeading ]
                    attr.``for`` "player-id"
                    "Configure player identity"
                }

                p {
                    Css.classes [ Css.Hint ]
                    "Your player ID is used to track active games and pair you in the matchmaking system."
                }

                input {
                    Css.classes [ Css.Input ]
                    attr.id "player-id"
                    "data-testid" => "player-id"
                    attr.placeholder "Enter player ID"
                    bind.input.string model.PlayerId (PlayerIdEdited >> dispatch)
                }

                if model.Queued then
                    div {
                        Css.classes [ Css.QueuePanel ]
                        "data-testid" => "queue-panel"

                        span {
                            Css.classes [ Css.StatusBanner ]
                            "data-testid" => "queue-status"
                            "Matching with an Opponent..."
                        }

                        p {
                            Css.classes [ Css.Hint ]
                            $"Your ID: {model.PlayerId}"
                        }

                        button {
                            Css.classes [ Css.Button ]
                            "data-testid" => "cancel-queue"
                            attr.``type`` "button"
                            on.click (fun _ -> dispatch CancelMatchmaking)
                            "Cancel Search"
                        }
                    }
                else
                    div {
                        Css.classes [ Css.Actions ]

                        button {
                            Css.classes [ Css.Button ]
                            "data-testid" => "play-computer"
                            attr.``type`` "button"
                            on.click (fun _ -> dispatch PlayComputer)
                            "Play Computer"
                        }

                        button {
                            Css.classes [ Css.Button ]
                            "data-testid" => "find-opponent"
                            attr.``type`` "button"
                            on.click (fun _ -> dispatch FindOpponent)
                            "Find Opponent"
                        }
                    }
            }

            section {
                Css.classes [ Css.Panel ]
                boardView model None dispatch
            }
        }
    }

let private promotionView (model: Model) dispatch =
    match model.PendingPromotion with
    | None -> empty ()
    | Some _ ->
        div {
            Css.classes [ Css.PromotionPicker ]
            "data-testid" => "promotion-picker"

            p {
                Css.classes [ Css.PanelHeading ]
                "Promote to"
            }

            div {
                Css.classes [ Css.Actions ]

                for (pieceType, label, testId) in
                    [
                        Queen, "Queen", "promote-queen"
                        Rook, "Rook", "promote-rook"
                        Bishop, "Bishop", "promote-bishop"
                        Knight, "Knight", "promote-knight"
                    ] do
                    button {
                        Css.classes [ Css.Button ]
                        "data-testid" => testId
                        attr.``type`` "button"
                        on.click (fun _ -> dispatch (PromotionChosen pieceType))
                        label
                    }

                button {
                    Css.classes [ Css.Button ]
                    "data-testid" => "promotion-cancel"
                    attr.``type`` "button"
                    on.click (fun _ -> dispatch PromotionCancelled)
                    "Cancel"
                }
            }
        }

let private playingView (model: Model) (game: GameSession) dispatch =
    main {
        Css.classes [ Css.Landing ]

        errorView model

        div {
            Css.classes [ Css.Panels ]

            section {
                Css.classes [ Css.Panel ]

                span {
                    Css.classes [ Css.Meta ]
                    "data-testid" => "game-id"
                    game.Id
                }

                span {
                    Css.classes [ Css.Meta ]
                    "data-testid" => "player-color"
                    Model.colorLabel model.PlayerId game
                }

                div {
                    Css.classes [ Css.BoardFrame ]

                    boardView model (Some game) dispatch

                    if Model.isGameOver game.State.Status then
                        div {
                            Css.classes [ Css.GameOverlay ]
                            "data-testid" => "game-over"

                            h2 {
                                Css.classes [ Css.GameOverTitle ]
                                "data-testid" => "game-over-title"
                                Model.resultTitle game.State.Status
                            }

                            p {
                                Css.classes [ Css.Hint ]
                                "data-testid" => "game-over-detail"
                                Model.resultDetail game.State.Status
                            }

                            div {
                                Css.classes [ Css.Actions ]

                                if Model.isComputerGame game then
                                    button {
                                        Css.classes [ Css.Button ]
                                        "data-testid" => "overlay-reset-game"
                                        attr.``type`` "button"
                                        on.click (fun _ -> dispatch ResetGame)
                                        "Reset Game"
                                    }

                                button {
                                    Css.classes [ Css.Button ]
                                    "data-testid" => "play-again"
                                    attr.``type`` "button"
                                    on.click (fun _ -> dispatch PlayAgain)
                                    "Play Again"
                                }
                            }
                        }
                }

                promotionView model dispatch

                div {
                    Css.classes [ Css.Actions ]

                    button {
                        Css.classes [ Css.Button ]
                        "data-testid" => "flip-board"
                        attr.``type`` "button"
                        on.click (fun _ -> dispatch FlipPerspective)
                        "Flip Perspective"
                    }
                }
            }

            section {
                Css.classes [ Css.Panel ]

                h2 {
                    Css.classes [ Css.PanelHeading ]
                    "Status"
                }

                p {
                    Css.classes [ Css.StatusBanner ]
                    "data-testid" => "status"
                    Model.statusText game.State.Status
                }

                h2 {
                    Css.classes [ Css.PanelHeading ]
                    "Your move"
                }

                div {
                    Css.classes [ Css.Actions ]

                    input {
                        Css.classes [ Css.Input ]
                        "data-testid" => "san-input"
                        attr.placeholder "Nf3"
                        bind.input.string model.Command (CommandEdited >> dispatch)
                    }

                    button {
                        Css.classes [ Css.Button ]
                        "data-testid" => "play-san"
                        attr.``type`` "button"
                        on.click (fun _ -> dispatch SubmitCommand)
                        "Play"
                    }
                }

                h2 {
                    Css.classes [ Css.PanelHeading ]
                    "Move ledger"
                }

                if List.isEmpty game.Ledger then
                    p {
                        Css.classes [ Css.Hint ]
                        "data-testid" => "ledger"
                        "No moves yet."
                    }
                else
                    ol {
                        Css.classes [ Css.Ledger ]
                        "data-testid" => "ledger"

                        for move in game.Ledger do
                            li { move }
                    }

                div {
                    Css.classes [ Css.Actions ]

                    if Model.isComputerGame game then
                        button {
                            Css.classes [ Css.Button ]
                            "data-testid" => "reset-game"
                            attr.``type`` "button"
                            on.click (fun _ -> dispatch ResetGame)
                            "Reset Game"
                        }

                    button {
                        Css.classes [ Css.Button ]
                        "data-testid" => "leave-game"
                        attr.``type`` "button"
                        on.click (fun _ -> dispatch LeaveGame)
                        "Leave Game"
                    }
                }
            }
        }
    }

let view (model: Model) dispatch =
    div {
        Css.classes [ Css.Page ]

        header {
            Css.classes [ Css.Header ]

            div {
                Css.classes [ Css.Brand ]
                span { Css.classes [ Css.BrandMark ] }

                div {
                    span {
                        Css.classes [ Css.BrandName ]
                        "ECLAIR"
                    }

                    span {
                        Css.classes [ Css.BrandTagline ]
                        "Chess platform terminal"
                    }
                }
            }

            div {
                Css.classes [ Css.HeaderStatus ]

                span {
                    Css.classes [ Css.Connection ]
                    "data-testid" => "connection"
                    Model.connectionText model.Connection
                }

                span {
                    Css.classes [ Css.Latency ]
                    "data-testid" => "latency"

                    match model.LatencyMs with
                    | Some milliseconds -> $"{milliseconds} ms"
                    | None -> "—"
                }
            }
        }

        match model.Screen with
        | Landing -> landingView model dispatch
        | Playing game -> playingView model game dispatch
    }

let private playerIdKey = "chess_player_id"

type App() =
    inherit ProgramComponent<Model, Msg>()

    override this.Program =
        let js = this.JSRuntime :?> IJSInProcessRuntime

        let save (id: string) =
            js.InvokeVoid ("localStorage.setItem", playerIdKey, id)

        let playerId =
            match js.Invoke<string | null> ("localStorage.getItem", playerIdKey) |> Option.ofObj with
            | Some stored when not (String.IsNullOrWhiteSpace stored) -> stored
            | _ ->
                let fresh = "player_" + Guid.NewGuid().ToString("N").Substring (0, 6)
                save fresh
                fresh

        let origin = js.Invoke<string> ("eval", "window.location.origin")

        let initialGame =
            let path = js.Invoke<string> ("eval", "window.location.pathname")

            let prefix = "/games/"

            if path.StartsWith (prefix, StringComparison.Ordinal) then
                let gameId = path.Substring(prefix.Length).Trim ('/')

                if String.IsNullOrWhiteSpace gameId then
                    None
                else
                    Some (Uri.UnescapeDataString gameId)
            else
                None

        let live = Live origin

        let services: Services = {
            SavePlayerId = save
            PlayComputer = live.PlayComputer
            LeaveGame = live.LeaveGame
            SubmitMove = live.SubmitMove
            FindOpponent = live.FindOpponent
            CancelMatchmaking = live.CancelMatchmaking
            ResetGame = live.ResetGame
            Start = live.Start
        }

        Program.mkProgram
            (fun _ ->
                init playerId,
                Cmd.ofEffect (fun dispatch ->
                    services.Start dispatch

                    match initialGame with
                    | Some gameId -> live.OpenGame gameId
                    | None -> ()
                )
            )
            (update services)
            view
