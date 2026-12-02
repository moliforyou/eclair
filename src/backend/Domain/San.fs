namespace ChessPlatform.Domain

type SanError =
    | Malformed
    | NoMatchingMove
    | Ambiguous of Candidates: Move list

module San =

    type private Token =
        | CastleToken of CastlingSide
        | PawnToken of FromFile: int option * To: Position * PromoteTo: PieceType option
        | PieceToken of Piece: PieceType * FromFile: int option * FromRank: int option * To: Position

    [<return: Struct>]
    let private (|File|_|) (c: char) =
        if c >= 'a' && c <= 'h' then
            ValueSome (int c - int 'a')
        else
            ValueNone

    [<return: Struct>]
    let private (|Rank|_|) (c: char) =
        if c >= '1' && c <= '8' then
            ValueSome (int c - int '1')
        else
            ValueNone

    [<return: Struct>]
    let private (|PieceLetter|_|) (c: char) =
        match c with
        | 'K' -> ValueSome King
        | 'Q' -> ValueSome Queen
        | 'R' -> ValueSome Rook
        | 'B' -> ValueSome Bishop
        | 'N' -> ValueSome Knight
        | _ -> ValueNone

    [<return: Struct>]
    let private (|PromotionLetter|_|) (c: char) =
        match c with
        | PieceLetter King -> ValueNone
        | PieceLetter piece -> ValueSome piece
        | _ -> ValueNone

    let private letter (piece: PieceType) =
        match piece with
        | King -> "K"
        | Queen -> "Q"
        | Rook -> "R"
        | Bishop -> "B"
        | Knight -> "N"
        | Pawn -> ""

    let private readPawn (chars: char list) =
        match chars with
        | [ File f; Rank r ] -> Some (PawnToken (None, (f, r), None))
        | [ File f; Rank r; '='; PromotionLetter p ]
        | [ File f; Rank r; PromotionLetter p ] -> Some (PawnToken (None, (f, r), Some p))
        | [ File from; 'x'; File f; Rank r ] -> Some (PawnToken (Some from, (f, r), None))
        | [ File from; 'x'; File f; Rank r; '='; PromotionLetter p ]
        | [ File from; 'x'; File f; Rank r; PromotionLetter p ] -> Some (PawnToken (Some from, (f, r), Some p))
        | _ -> None

    let private readPiece (piece: PieceType) (chars: char list) =
        match chars with
        | [ File f; Rank r ]
        | [ 'x'; File f; Rank r ] -> Some (PieceToken (piece, None, None, (f, r)))
        | [ File from; File f; Rank r ]
        | [ File from; 'x'; File f; Rank r ] -> Some (PieceToken (piece, Some from, None, (f, r)))
        | [ Rank from; File f; Rank r ]
        | [ Rank from; 'x'; File f; Rank r ] -> Some (PieceToken (piece, None, Some from, (f, r)))
        | [ File fromFile; Rank fromRank; File f; Rank r ]
        | [ File fromFile; Rank fromRank; 'x'; File f; Rank r ] ->
            Some (PieceToken (piece, Some fromFile, Some fromRank, (f, r)))
        | _ -> None

    let private read (text: string) : Token option =
        let body =
            match List.rev (List.ofSeq (text.Trim ())) with
            | ('+' | '#') :: rest -> List.rev rest
            | reversed -> List.rev reversed

        match body with
        | [ 'O'; '-'; 'O' ]
        | [ '0'; '-'; '0' ] -> Some (CastleToken KingSide)
        | [ 'O'; '-'; 'O'; '-'; 'O' ]
        | [ '0'; '-'; '0'; '-'; '0' ] -> Some (CastleToken QueenSide)
        | PieceLetter piece :: rest -> readPiece piece rest
        | chars -> readPawn chars

    let private isCapture (move: Move) =
        match move with
        | Capture _
        | EnPassant _
        | PromotionCapture _ -> true
        | Normal _
        | Castle _
        | Promotion _ -> false

    let private promotionOf (move: Move) =
        match move with
        | Promotion (_, _, piece)
        | PromotionCapture (_, _, _, piece) -> Some piece
        | Normal _
        | Capture _
        | Castle _
        | EnPassant _ -> None

    let private moverIs (board: Board) (piece: PieceType) (from: Position) =
        Game.pieceAt board from |> Option.exists (fun p -> p.Type = piece)

    let private fits (board: Board) (token: Token) (move: Move) =
        let from, target = Game.moveFromTo move

        match token, move with
        | CastleToken side, Castle (_, castled) -> side = castled
        | CastleToken _, _
        | _, Castle _ -> false
        | PawnToken (fromFile, square, promotion), _ ->
            moverIs board Pawn from
            && target = square
            && promotionOf move = promotion
            && fromFile = (if isCapture move then Some (fst from) else None)
        | PieceToken (piece, fromFile, fromRank, square), _ ->
            moverIs board piece from
            && target = square
            && fromFile |> Option.forall ((=) (fst from))
            && fromRank |> Option.forall ((=) (snd from))

    /// Reads the SAN a person types, as chess.js did: e4, Nf3, Nbd2, R1a3, exd5, O-O, e8=Q, with or without + or #.
    /// It also takes a piece capture without x, a promotion without =, and 0-0 or 0-0-0 for castling.
    let parse (state: GameState) (text: string) : Result<Move, SanError> =
        match read text with
        | None -> Error Malformed
        | Some token ->
            match Game.allLegalMoves state |> List.filter (fits state.Board token) with
            | [ move ] -> Ok move
            | [] -> Error NoMatchingMove
            | candidates -> Error (Ambiguous candidates)

    let private square (position: Position) = FenParser.positionToAlgebraic position

    let private fileOf (position: Position) = (square position).Substring (0, 1)

    let private rankOf (position: Position) = (square position).Substring (1)

    let private disambiguation
        (board: Board)
        (legal: Move list)
        (piece: PieceType)
        (from: Position)
        (target: Position)
        =
        let rivals =
            legal
            |> List.choose (fun rival ->
                let rivalFrom, rivalTarget = Game.moveFromTo rival

                if rivalTarget = target && rivalFrom <> from && moverIs board piece rivalFrom then
                    Some rivalFrom
                else
                    None
            )

        if List.isEmpty rivals then
            ""
        elif rivals |> List.forall (fun rival -> fst rival <> fst from) then
            fileOf from
        elif rivals |> List.forall (fun rival -> snd rival <> snd from) then
            rankOf from
        else
            square from

    let private describe (board: Board) (legal: Move list) (piece: PieceType) (move: Move) =
        let from, target = Game.moveFromTo move

        match move, piece with
        | Castle (_, KingSide), _ -> "O-O"
        | Castle (_, QueenSide), _ -> "O-O-O"
        | _, Pawn ->
            let capture = if isCapture move then fileOf from + "x" else ""

            let promotion =
                promotionOf move
                |> Option.map (fun p -> "=" + letter p)
                |> Option.defaultValue ""

            capture + square target + promotion
        | _, _ ->
            let capture = if isCapture move then "x" else ""

            letter piece
            + disambiguation board legal piece from target
            + capture
            + square target

    let private checkMark (state: GameState) (move: Move) =
        let opponent = Game.oppositeColor state.ActiveColor

        if not (Game.isKingInCheck (Game.applyMoveToBoard state.Board move) opponent) then
            ""
        else
            match Game.applyMove state move with
            | Ok { Status = Checkmate _ } -> "#"
            | _ -> "+"

    /// Writes a legal move as SAN, disambiguated only as far as needed, with + or # when it checks or mates.
    /// A move that is not legal in the position has no SAN, so it comes back as coordinates, such as e2e4.
    let format (state: GameState) (move: Move) : string =
        let legal = Game.allLegalMoves state
        let from, target = Game.moveFromTo move

        match Game.pieceAt state.Board from with
        | Some piece when List.contains move legal -> describe state.Board legal piece.Type move + checkMark state move
        | _ ->
            let promotion =
                promotionOf move
                |> Option.map (letter >> _.ToLowerInvariant())
                |> Option.defaultValue ""

            square from + square target + promotion
