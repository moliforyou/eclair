module Game

open System
open System.Text.Json
open System.Text.Json.Nodes

type Square = { File: int; Rank: int }

type Promotion =
    | Queen
    | Rook
    | Bishop
    | Knight

type MoveArg = {
    From: Square
    To: Square
    Promotion: Promotion option
}

type Side =
    | White
    | Black

type Snapshot = {
    Fen: string
    ToMove: Side
    WhitePlayer: string
    BlackPlayer: string
    Moves: MoveArg list
    Status: string
}

let computer = "computer"

let private promotions = [
    Queen, 'q', "Queen"
    Rook, 'r', "Rook"
    Bishop, 'b', "Bishop"
    Knight, 'n', "Knight"
]

let private letter piece =
    promotions
    |> List.pick (fun (p, letter, _) -> if p = piece then Some letter else None)

let private square (text: string) =
    match text.ToCharArray () with
    | [| file; rank |] when file >= 'a' && file <= 'h' && rank >= '1' && rank <= '8' ->
        Some {
            File = int file - int 'a'
            Rank = int rank - int '1'
        }
    | _ -> None

let parseMove (text: string) =
    let promotion =
        match text.Length with
        | 4 -> Some None
        | 5 ->
            promotions
            |> List.tryPick (fun (piece, letter, _) -> if letter = text[4] then Some (Some piece) else None)
        | _ -> None

    promotion
    |> Option.bind (fun promotion ->
        Option.map2
            (fun from target -> {
                From = from
                To = target
                Promotion = promotion
            })
            (square text[0..1])
            (square text[2..3])
    )

let private allSome options =
    if List.forall Option.isSome options then
        Some (List.choose id options)
    else
        None

let parseMoves (text: string) =
    text.Split (' ', StringSplitOptions.RemoveEmptyEntries)
    |> List.ofArray
    |> List.map parseMove
    |> allSome

let private formatSquare square =
    $"{char (int 'a' + square.File)}{square.Rank + 1}"

let formatMove move =
    formatSquare move.From
    + formatSquare move.To
    + (move.Promotion |> Option.map (letter >> string) |> Option.defaultValue "")

let private wireName piece =
    promotions
    |> List.pick (fun (p, _, name) -> if p = piece then Some name else None)

let createBody white black =
    JsonSerializer.Serialize {|
        whitePlayerId = white
        blackPlayerId = black
    |}

let moveBody move =
    let square square = {|
        file = square.File
        rank = square.Rank
    |}

    JsonSerializer.Serialize {|
        from = square move.From
        ``to`` = square move.To
        promotion = move.Promotion |> Option.map wireName
    |}

let parseJson (text: string) =
    try
        JsonNode.Parse (text, Nullable (JsonNodeOptions (PropertyNameCaseInsensitive = true)))
        |> Option.ofObj
    with :? JsonException ->
        None

let private field (name: string) (node: JsonNode) =
    match node with
    | :? JsonObject as record -> Option.ofObj record[name]
    | _ -> None

let private text name node =
    match field name node with
    | Some (:? JsonValue as value) ->
        match value.TryGetValue<string> () with
        | true, read -> Option.ofObj read
        | _ -> None
    | _ -> None

let private number name node =
    match field name node with
    | Some (:? JsonValue as value) ->
        match value.GetValueKind (), Int32.TryParse (value.ToJsonString ()) with
        | JsonValueKind.Number, (true, read) -> Some read
        | _ -> None
    | _ -> None

let errorText node = text "Error" node

let readFen node = text "Fen" node

let private readSquare node =
    match number "File" node, number "Rank" node with
    | Some file, Some rank when file >= 0 && file <= 7 && rank >= 0 && rank <= 7 -> Some { File = file; Rank = rank }
    | _ -> None

let private readMove node =
    let promotion =
        match field "Promotion" node with
        | None -> Some None
        | Some _ ->
            text "Promotion" node
            |> Option.bind (fun name ->
                promotions
                |> List.tryPick (fun (piece, _, wireName) -> if wireName = name then Some (Some piece) else None)
            )

    match field "From" node |> Option.bind readSquare, field "To" node |> Option.bind readSquare, promotion with
    | Some from, Some target, Some promotion ->
        Some {
            From = from
            To = target
            Promotion = promotion
        }
    | _ -> None

let private readMoves node =
    match field "Moves" node with
    | Some (:? JsonArray as moves) -> moves |> Seq.map (Option.ofObj >> Option.bind readMove) |> List.ofSeq |> allSome
    | _ -> None

let private readSide node =
    match text "Turn" node with
    | Some "White" -> Some White
    | Some "Black" -> Some Black
    | _ -> None

let private readStatus node =
    let detail (pair: Collections.Generic.KeyValuePair<string, JsonNode | null>) =
        let shown =
            match pair.Value with
            | :? JsonValue as value when value.GetValueKind () = JsonValueKind.String -> value.GetValue<string> ()
            | null -> "null"
            | value -> value.ToJsonString ()

        $"{pair.Key} {shown}"

    match field "Status" node with
    | Some (:? JsonValue) -> text "Status" node
    | Some (:? JsonObject as status) ->
        text "Case" status
        |> Option.map (fun case ->
            match
                status
                |> Seq.choose (fun pair ->
                    if pair.Key.Equals ("case", StringComparison.OrdinalIgnoreCase) then
                        None
                    else
                        Some (detail pair)
                )
                |> List.ofSeq
            with
            | [] -> case
            | details -> $"""{case} ({String.concat ", " details})"""
        )
    | _ -> None

let readSnapshot node =
    match
        text "Fen" node,
        readSide node,
        text "WhitePlayerId" node,
        text "BlackPlayerId" node,
        readMoves node,
        readStatus node
    with
    | Some fen, Some side, Some white, Some black, Some moves, Some status ->
        Some {
            Fen = fen
            ToMove = side
            WhitePlayer = white
            BlackPlayer = black
            Moves = moves
            Status = status
        }
    | _ -> None

let private player snapshot side =
    match side with
    | White -> $"White ({snapshot.WhitePlayer})"
    | Black -> $"Black ({snapshot.BlackPlayer})"

let private board (fen: string) =
    let squares (row: string) =
        row
        |> Seq.collect (fun piece ->
            if Char.IsDigit piece then
                Seq.replicate (int piece - int '0') '.'
            else
                Seq.singleton piece
        )
        |> Seq.map string
        |> String.concat " "

    [
        yield!
            (fen.Split ' ').[0].Split '/'
            |> Seq.mapi (fun index row -> $"{8 - index}  {squares row}")
        "   a b c d e f g h"
    ]

let moveList moves =
    moves
    |> List.map formatMove
    |> List.chunkBySize 2
    |> List.mapi (fun index pair -> $"""{index + 1}. {String.concat " " pair}""")
    |> String.concat " "

let describe gameId snapshot = [
    $"game {gameId}: white {snapshot.WhitePlayer}, black {snapshot.BlackPlayer}"
    $"{snapshot.Status}. {player snapshot snapshot.ToMove} to move."
    $"FEN {snapshot.Fen}"
    ""
    yield! board snapshot.Fen
    ""
    if snapshot.Moves.IsEmpty then
        "moves: none yet"
    else
        $"moves: {moveList snapshot.Moves}"
]

let describeEvent snapshot =
    let state =
        $"{player snapshot snapshot.ToMove} to move. {snapshot.Status}. FEN {snapshot.Fen}"

    match List.tryLast snapshot.Moves with
    | None -> $"no moves yet. {state}"
    | Some last ->
        let ply = snapshot.Moves.Length

        let mover =
            if ply % 2 = 1 then
                snapshot.WhitePlayer
            else
                snapshot.BlackPlayer

        $"move {ply} {formatMove last} by {mover}. {state}"
