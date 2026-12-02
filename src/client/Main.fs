module ChessPlatform.Client.Main

open System
open Elmish
open Bolero
open Bolero.Html
open Microsoft.JSInterop
open ChessPlatform.Domain

type Model = { PlayerId: string; Game: GameState }

type Msg = PlayerIdEdited of string

let init playerId = {
    PlayerId = playerId
    Game = Game.newGame ()
}

let update (savePlayerId: string -> unit) msg model =
    match msg with
    | PlayerIdEdited id -> { model with PlayerId = id }, Cmd.ofEffect (fun _ -> savePlayerId id)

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

let view model dispatch =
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
        }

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
                }

                section {
                    Css.classes [ Css.Panel ]
                    boardView model.Game.Board
                }
            }
        }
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

        Program.mkProgram (fun _ -> init playerId, Cmd.none) (update save) view
