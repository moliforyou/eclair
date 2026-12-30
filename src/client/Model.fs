namespace ChessPlatform.Client

open System
open System.Diagnostics
open Microsoft.JSInterop
open ChessPlatform.Domain
open ChessPlatform.Contracts

type GameSession = {
    Id: string
    WhitePlayerId: string
    BlackPlayerId: string
    State: GameState
    Ledger: string list
}

type Screen =
    | Landing
    | Playing of GameSession

type Connection =
    | Disconnected
    | Connecting
    | Connected
    | Reconnecting

type Selection = { From: Position; Moves: Move list }

type PendingPromotion = { From: Position; To: Position }

type Model = {
    PlayerId: string
    Screen: Screen
    Connection: Connection
    LatencyMs: int option
    Error: string option
    Selected: Selection option
    PendingPromotion: PendingPromotion option
    Command: string
    Flipped: bool
    Queued: bool
}

type Msg =
    | PlayerIdEdited of string
    | PlayComputer
    | LeaveGame
    | GameStarted of Result<GameSession, string>
    | SnapshotReceived of GameSnapshot
    | ConnectionChanged of Connection
    | LatencyMeasured of int
    | Failed of string
    | SquareClicked of Position
    | PromotionChosen of PieceType
    | PromotionCancelled
    | CommandEdited of string
    | SubmitCommand
    | FlipPerspective
    | FindOpponent
    | CancelMatchmaking
    | ResetGame
    | PlayAgain

module Model =

    let init playerId = {
        PlayerId = playerId
        Screen = Landing
        Connection = Disconnected
        LatencyMs = None
        Error = None
        Selected = None
        PendingPromotion = None
        Command = ""
        Flipped = false
        Queued = false
    }

    let sideName color =
        match color with
        | White -> "White"
        | Black -> "Black"

    let statusText status =
        match status with
        | InProgress -> "In progress"
        | Check color -> $"{sideName color} is in check"
        | Checkmate winner -> $"Checkmate, {sideName winner} wins"
        | Stalemate -> "Stalemate"
        | Draw reason -> $"Draw: {reason}"

    let connectionText connection =
        match connection with
        | Disconnected -> "disconnected"
        | Connecting -> "connecting"
        | Connected -> "connected"
        | Reconnecting -> "reconnecting"

    let isGameOver status =
        match status with
        | Checkmate _
        | Stalemate
        | Draw _ -> true
        | InProgress
        | Check _ -> false

    let playerColor (playerId: string) (game: GameSession) : Color option =
        if game.WhitePlayerId = playerId then Some White
        elif game.BlackPlayerId = playerId then Some Black
        else None

    let isComputerGame (game: GameSession) =
        game.WhitePlayerId = "computer" || game.BlackPlayerId = "computer"

    let colorLabel (playerId: string) (game: GameSession) =
        match playerColor playerId game with
        | Some color -> $"Playing as {sideName color}"
        | None -> "Spectating"

    let resultTitle status =
        match status with
        | Checkmate White -> "White Wins!"
        | Checkmate Black -> "Black Wins!"
        | Stalemate -> "Stalemate"
        | Draw _ -> "Draw"
        | InProgress
        | Check _ -> ""

    let resultDetail status =
        match status with
        | Checkmate _ -> "Checkmate - the game is over."
        | Stalemate -> "No legal moves - stalemate."
        | Draw reason -> $"Draw: {reason}"
        | InProgress
        | Check _ -> ""

    let isPlayerTurn (playerId: string) (game: GameSession) =
        not (isGameOver game.State.Status)
        && (
            match playerColor playerId game with
            | Some color -> color = game.State.ActiveColor
            | None -> false
        )

    let selectionTargets (selection: Selection) : Position list =
        selection.Moves
        |> List.map (fun move -> snd (Game.moveFromTo move))
        |> List.distinct

    let lastMove (game: GameSession) : (Position * Position) option =
        match game.State.History with
        | move :: _ -> Some (Game.moveFromTo move)
        | [] -> None

    let checkedKing (game: GameSession) : Position option =
        match game.State.Status with
        | Check color -> Game.findKing game.State.Board color
        | _ -> None

    let isPromotionMove (move: Move) =
        match move with
        | Promotion _
        | PromotionCapture _ -> true
        | _ -> false

    let sanErrorText (input: string) (error: SanError) =
        let text = input.Trim ()

        match error with
        | Malformed -> $"\"{text}\" is not a SAN move. Try Nf3, exd5, O-O or e8=Q."
        | NoMatchingMove -> $"\"{text}\" is not a legal move."
        | Ambiguous _ -> $"\"{text}\" matches more than one move. Use a longer SAN form."

    let private replayMove (state, ledger) (move: CoordinateMove) =
        match CoordinateMove.toRequest move with
        | Error _ -> state, ledger
        | Ok request ->
            match Game.resolveMove state request with
            | Error _ -> state, ledger
            | Ok legal ->
                let san = San.format state legal

                match Game.applyMove state legal with
                | Ok next -> next, san :: ledger
                | Error _ -> state, ledger

    /// Rebuilds the board and the SAN ledger by replaying the moves from the start position.
    let replay (moves: CoordinateMove list) =
        let state, reversed = List.fold replayMove (Game.newGame (), []) moves
        state, List.rev reversed

    let private probeGame (seed: int) =
        let random = Random seed

        let rec play state reversed =
            if List.length reversed = 200 then
                List.rev reversed
            else
                match Game.allLegalMoves state with
                | [] -> []
                | legal ->
                    let choices =
                        if state.HalfMoveClock >= 30 then
                            let pawnMoves =
                                legal
                                |> List.filter (fun move ->
                                    let from, _ = Game.moveFromTo move

                                    match Game.pieceAt state.Board from with
                                    | Some piece -> piece.Type = Pawn
                                    | None -> false
                                )

                            if List.isEmpty pawnMoves then legal else pawnMoves
                        else
                            legal

                    let move = choices[random.Next choices.Length]

                    match Game.applyMove state move with
                    | Ok next -> play next (CoordinateMove.ofMove move :: reversed)
                    | Error _ -> []

        play (Game.newGame ()) []

    let private probeMoves () =
        let rec seek seed attempts =
            if attempts = 0 then
                None
            else
                match probeGame seed with
                | moves when List.length moves = 200 -> Some moves
                | _ -> seek (seed + 1) (attempts - 1)

        seek 1 1000

    /// Probe for ./eclair verify drive vs-computer: milliseconds to rebuild a 200-ply ledger in this browser.
    /// Like the Domain SAN benchmark, one untimed rebuild warms the interpreter, then the median of three counts.
    [<JSInvokable>]
    let measureLedgerRebuild () : int =
        match probeMoves () with
        | None -> -1
        | Some moves ->
            let _, warm = replay moves
            ignore warm
            let times = ResizeArray<float> ()

            for _ in 1..3 do
                let clock = Stopwatch.StartNew ()
                let _, ledger = replay moves
                clock.Stop ()
                ignore ledger
                times.Add clock.Elapsed.TotalMilliseconds

            int (Math.Round (Seq.sort times |> Seq.item 1))

    let fromSnapshot (snapshot: GameSnapshot) : GameSession =
        let state, ledger = replay snapshot.Moves

        {
            Id = snapshot.GameId
            WhitePlayerId = snapshot.WhitePlayerId
            BlackPlayerId = snapshot.BlackPlayerId
            State = state
            Ledger = ledger
        }
