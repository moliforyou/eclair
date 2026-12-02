namespace ChessPlatform.Contracts

open System.Text.Json
open System.Text.Json.Serialization
open ChessPlatform.Domain

type Square = { File: int; Rank: int }

type CoordinateMove = {
    From: Square
    To: Square
    Promotion: PieceType option
}

[<RequireQualifiedAccess>]
type GameStatus =
    | InProgress
    | Check of inCheck: Color
    | Checkmate of winner: Color
    | Stalemate
    | Draw of reason: string

type GameSnapshot = {
    GameId: string
    Fen: string
    Turn: Color
    WhitePlayerId: string
    BlackPlayerId: string
    Moves: CoordinateMove list
    Status: GameStatus
}

type MoveAccepted = { Fen: string }

type CreateGameRequest = {
    WhitePlayerId: string
    BlackPlayerId: string
}

type MatchmakingRequest = { Elo: int }

type MatchFound = {
    GameId: string
    YourColor: Color
    WhitePlayerId: string
    BlackPlayerId: string
}

type ErrorBody = { Error: string }

module HubMethods =
    [<Literal>]
    let JoinGame = "JoinGame"

    [<Literal>]
    let JoinLobby = "JoinLobby"

    [<Literal>]
    let Ping = "Ping"

    [<Literal>]
    let MovePlayed = "MovePlayed"

    [<Literal>]
    let MatchFound = "MatchFound"

module Json =
    let options =
        let options =
            JsonFSharpOptions
                .Default()
                .WithUnionInternalTag()
                .WithUnionNamedFields()
                .WithUnionUnwrapFieldlessTags()
                .WithUnionTagName("case")
                .ToJsonSerializerOptions ()

        options.PropertyNamingPolicy <- JsonNamingPolicy.CamelCase
        options.MakeReadOnly (populateMissingResolver = true)
        options

module Square =
    let ofPosition ((file, rank): Position) : Square = { File = file; Rank = rank }

    let toPosition (square: Square) : Position option =
        let onBoard index = index >= 0 && index <= 7

        if onBoard square.File && onBoard square.Rank then
            Some (square.File, square.Rank)
        else
            None

module CoordinateMove =
    let ofMove (move: Move) : CoordinateMove =
        let from, target = Game.moveFromTo move

        let promotion =
            match move with
            | Promotion (_, _, piece)
            | PromotionCapture (_, _, _, piece) -> Some piece
            | Normal _
            | Capture _
            | Castle _
            | EnPassant _ -> None

        {
            From = Square.ofPosition from
            To = Square.ofPosition target
            Promotion = promotion
        }

    let toRequest (move: CoordinateMove) : Result<MoveRequest, string> =
        match Square.toPosition move.From, Square.toPosition move.To with
        | Some from, Some target ->
            Ok {
                From = from
                To = target
                Promotion = move.Promotion
            }
        | _ -> Error "Coordinates must be between 0 and 7"

module GameStatus =
    let ofStatus (status: ChessPlatform.Domain.GameStatus) : GameStatus =
        match status with
        | InProgress -> GameStatus.InProgress
        | Check side -> GameStatus.Check side
        | Checkmate winner -> GameStatus.Checkmate winner
        | Stalemate -> GameStatus.Stalemate
        | Draw reason -> GameStatus.Draw reason

module GameSnapshot =
    let ofGame gameId whitePlayerId blackPlayerId (state: GameState) : GameSnapshot = {
        GameId = gameId
        Fen = FenParser.toFen state
        Turn = state.ActiveColor
        WhitePlayerId = whitePlayerId
        BlackPlayerId = blackPlayerId
        Moves = state.History |> List.rev |> List.map CoordinateMove.ofMove
        Status = GameStatus.ofStatus state.Status
    }
