module ChessPlatform.Client.Main

open System
open Elmish
open Bolero
open Bolero.Html
open Microsoft.JSInterop
open ChessPlatform.Domain

[<NoEquality; NoComparison>]
type Services = {
    SavePlayerId: string -> unit
    PlayComputer: string -> unit
    LeaveGame: unit -> unit
    Start: (Msg -> unit) -> unit
}

let init playerId = Model.init playerId

let update (services: Services) msg model =
    match msg with
    | PlayerIdEdited id -> { model with PlayerId = id }, Cmd.ofEffect (fun _ -> services.SavePlayerId id)
    | PlayComputer -> { model with Error = None }, Cmd.ofEffect (fun _ -> services.PlayComputer model.PlayerId)
    | LeaveGame ->
        {
            model with
                Screen = Landing
                Error = None
        },
        Cmd.ofEffect (fun _ -> services.LeaveGame ())
    | GameStarted (Ok game) ->
        {
            model with
                Screen = Playing game
                Error = None
        },
        Cmd.none
    | GameStarted (Error problem) -> { model with Error = Some problem }, Cmd.none
    | Failed problem -> { model with Error = Some problem }, Cmd.none
    | SnapshotReceived snapshot ->
        match model.Screen with
        | Playing game when game.Id = snapshot.GameId ->
            {
                model with
                    Screen = Playing (Model.fromSnapshot snapshot)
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

let private boardView (board: Board) =
    div {
        Css.classes [ Css.Board ]
        "data-testid" => "board"
        "role" => "img"
        "aria-label" => "Chess board"

        for rank in 7..-1..0 do
            for file in 0..7 do
                div {
                    Css.classes [
                        Css.Square
                        if (file + rank) % 2 = 0 then
                            Css.DarkSquare
                        else
                            Css.LightSquare
                    ]

                    match Map.tryFind (file, rank) board with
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
    let board = (Game.newGame ()).Board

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

                div {
                    Css.classes [ Css.Actions ]

                    button {
                        Css.classes [ Css.Button ]
                        "data-testid" => "play-computer"
                        attr.``type`` "button"
                        on.click (fun _ -> dispatch PlayComputer)
                        "Play Computer"
                    }
                }
            }

            section {
                Css.classes [ Css.Panel ]
                boardView board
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

                boardView game.State.Board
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
        let live = Live origin

        let services: Services = {
            SavePlayerId = save
            PlayComputer = live.PlayComputer
            LeaveGame = live.LeaveGame
            Start = live.Start
        }

        Program.mkProgram
            (fun _ -> init playerId, Cmd.ofEffect (fun dispatch -> services.Start dispatch))
            (update services)
            view
