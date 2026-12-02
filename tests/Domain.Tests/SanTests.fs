module SanTests

open Expecto
open Expecto.Flip
open FsCheck
open Microsoft.FSharp.Reflection
open ChessPlatform.Domain
open Helpers

let private fromFen fen = FenParser.parse fen |> unwrap

let private black piece = { Color = Black; Type = piece }

let private writesAndReads name fen (move: Move) san =
    test name {
        let state = fromFen fen
        Expect.equal "format" san (San.format state move)
        Expect.equal "parse" (Ok move) (San.parse state san)
    }

let private reads name fen (text: string) (expected: Result<Move, SanError>) =
    test name { Expect.equal text expected (San.parse (fromFen fen) text) }

let private twoKnights = "4k3/8/8/8/8/5N2/8/1N2K3 w - - 0 1"
let private castling = "r3k2r/pppppppp/8/8/8/8/PPPPPPPP/R3K2R w KQkq - 0 1"

let private afterE4D5 =
    "rnbqkbnr/ppp1pppp/8/3p4/4P3/8/PPPP1PPP/RNBQKBNR w KQkq d6 0 2"

let private knightTakes = "4k3/8/8/3p4/8/2N5/8/4K3 w - - 0 1"
let private queening = "8/P7/8/8/8/8/8/4K2k w - - 0 1"

let formatAndParse =
    testList "format and parse" [
        writesAndReads "pawn push" FenParser.startingFen (Normal ((4, 1), (4, 3))) "e4"
        writesAndReads "piece move" FenParser.startingFen (Normal ((6, 0), (5, 2))) "Nf3"
        writesAndReads "disambiguation by file" twoKnights (Normal ((1, 0), (3, 1))) "Nbd2"
        writesAndReads "disambiguation by rank" "4k3/8/8/R7/8/8/8/R3K3 w - - 0 1" (Normal ((0, 0), (0, 2))) "R1a3"
        writesAndReads
            "disambiguation by file and rank"
            "2k5/8/8/8/4Q2Q/8/K7/7Q w - - 0 1"
            (Normal ((7, 3), (4, 0)))
            "Qh4e1"
        writesAndReads "piece capture" knightTakes (Capture ((2, 2), (3, 4), black Pawn)) "Nxd5"
        writesAndReads "pawn capture" afterE4D5 (Capture ((4, 3), (3, 4), black Pawn)) "exd5"
        writesAndReads "check" "4k3/8/8/8/8/8/8/4K2R w - - 0 1" (Normal ((7, 0), (7, 7))) "Rh8+"
        writesAndReads
            "checkmate"
            "r1bqkb1r/pppp1ppp/2n2n2/4p2Q/2B1P3/8/PPPP1PPP/RNB1K1NR w KQkq - 4 4"
            (Capture ((7, 4), (5, 6), black Pawn))
            "Qxf7#"
        writesAndReads "king-side castle" castling (Castle (White, KingSide)) "O-O"
        writesAndReads "queen-side castle" castling (Castle (White, QueenSide)) "O-O-O"
        writesAndReads "castle with check" "3k4/8/8/8/8/8/8/R3K3 w Q - 0 1" (Castle (White, QueenSide)) "O-O-O+"
        writesAndReads "promotion with check" queening (Promotion ((0, 6), (0, 7), Queen)) "a8=Q+"
        writesAndReads "underpromotion" queening (Promotion ((0, 6), (0, 7), Knight)) "a8=N"
        writesAndReads
            "promotion capture"
            "1r2k3/P7/8/8/8/8/8/4K3 w - - 0 1"
            (PromotionCapture ((0, 6), (1, 7), black Rook, Queen))
            "axb8=Q+"
        writesAndReads
            "en passant"
            "rnbqkbnr/ppp1p1pp/8/3pPp2/8/8/PPPP1PPP/RNBQKBNR w KQkq f6 0 3"
            (EnPassant ((4, 4), (5, 5), (5, 4)))
            "exf6"
    ]

let lenientParse =
    testList "parse accepts" [
        reads
            "a check sign the move does not earn"
            "4k3/8/8/8/8/8/8/4K2R w - - 0 1"
            "Rh7+"
            (Ok (Normal ((7, 0), (7, 6))))
        reads "a check without its sign" "4k3/8/8/8/8/8/8/4K2R w - - 0 1" "Rh8" (Ok (Normal ((7, 0), (7, 7))))
        reads "a piece capture without x" knightTakes "Nd5" (Ok (Capture ((2, 2), (3, 4), black Pawn)))
        reads "a disambiguation the move does not need" FenParser.startingFen "Ngf3" (Ok (Normal ((6, 0), (5, 2))))
        reads "a promotion without =" queening "a8Q" (Ok (Promotion ((0, 6), (0, 7), Queen)))
        reads "zeros for a king-side castle" castling "0-0" (Ok (Castle (White, KingSide)))
        reads "zeros for a queen-side castle" castling "0-0-0" (Ok (Castle (White, QueenSide)))
        reads "surrounding spaces" FenParser.startingFen " e4 " (Ok (Normal ((4, 1), (4, 3))))
    ]

let rejectedParse =
    testList "parse rejects" [
        for text in [ ""; "e9"; "Nf"; "hello"; "e2e4"; "exd"; "O-O-O-O"; "Kxx2"; "e4++"; "nf3" ] do
            reads $"malformed {text}" FenParser.startingFen text (Error Malformed)

        reads "a pawn that cannot get there" FenParser.startingFen "e5" (Error NoMatchingMove)
        reads "a knight of the other side" FenParser.startingFen "Nf6" (Error NoMatchingMove)
        reads "a blocked castle" FenParser.startingFen "O-O" (Error NoMatchingMove)
        reads "a pawn capture without its file" afterE4D5 "d5" (Error NoMatchingMove)
        reads "a king move written for a castle" castling "Kg1" (Error NoMatchingMove)
        reads "a promotion without its piece" queening "a8" (Error NoMatchingMove)

        test "a move two pieces can make" {
            match San.parse (fromFen twoKnights) "Nd2" with
            | Error (Ambiguous candidates) ->
                Expect.equal
                    "candidates"
                    (set [ Normal ((1, 0), (3, 1)); Normal ((5, 2), (3, 1)) ])
                    (Set.ofList candidates)
            | other -> failtest $"Expected Ambiguous but got {other}"
        }
    ]

let formatIllegal =
    test "format writes a move that is not legal in the position as coordinates" {
        Expect.equal "" "e2e5" (San.format (Game.newGame ()) (Normal ((4, 1), (4, 4))))
    }

let private moveCases = FSharpType.GetUnionCases typeof<Move> |> Array.map _.Name

let private caseName =
    let tagOf = FSharpValue.PreComputeUnionTagReader typeof<Move>
    fun (move: Move) -> moveCases[tagOf move]

let private offers (case: string) (moves: Move list) =
    moves |> List.exists (fun move -> caseName move = case)

let private steersTowards (target: string) (state: GameState) (move: Move) =
    let from, square = Game.moveFromTo move
    let fifthRank = if state.ActiveColor = White then 4 else 3

    match target, Game.pieceAt state.Board from with
    | "Castle", Some piece -> piece.Type <> King && piece.Type <> Rook
    | "EnPassant", Some { Type = Pawn } -> abs (snd square - snd from) = 2 || snd square = fifthRank
    | _, piece -> piece |> Option.exists (fun piece -> piece.Type = Pawn)

let rec private playTowards (target: string) (earliest: int) (ply: int) (state: GameState) : Gen<GameState> =
    match Game.allLegalMoves state with
    | [] -> Gen.constant state
    | moves when ply = 80 || (ply >= earliest && offers target moves) -> Gen.constant state
    | moves ->
        gen {
            let! move =
                match List.filter (steersTowards target state) moves with
                | [] -> Gen.elements moves
                | steered -> Gen.oneof [ Gen.elements moves; Gen.elements steered ]

            return! playTowards target earliest (ply + 1) (Game.applyMove state move |> unwrap)
        }

let rec private positionOffering (target: string) (attempts: int) : Gen<GameState> =
    gen {
        let! earliest = Gen.choose (0, 20)
        let! state = playTowards target earliest 0 (Game.newGame ())

        if attempts > 1 && not (offers target (Game.allLegalMoves state)) then
            return! positionOffering target (attempts - 1)
        else
            return state
    }

let private positionsCoveringEveryCase =
    moveCases
    |> Array.map (fun target -> positionOffering target 10)
    |> Gen.sequence

let private roundTrips (positions: GameState list) =
    let legal = positions |> List.map (fun state -> state, Game.allLegalMoves state)

    let broken =
        legal
        |> List.collect (fun (state, moves) ->
            moves
            |> List.choose (fun move ->
                let san = San.format state move

                match San.parse state san with
                | Ok parsed when parsed = move -> None
                | other -> Some $"{FenParser.toFen state}: {move} -> {san} -> %A{other}"
            )
        )

    moveCases
    |> Seq.fold
        (fun property case -> Prop.classify (legal |> List.exists (snd >> offers case)) case property)
        (List.isEmpty broken |@ $"{broken}")

let private checkWithStamps (config: Config) (property: Property) =
    let finished = ref None

    let runner =
        { new IRunner with
            member _.OnStartFixture _ = ()
            member _.OnArguments(_, _, _) = ()
            member _.OnShrink(_, _) = ()

            member _.OnFinished(name, result) =
                finished.Value <- Some (Runner.onFinishedToString name result, result)
        }

    Check.One ({ config with Runner = runner }, property)
    finished.Value

let roundTrip =
    test "parse reads back what format writes, for every legal move" {
        let property = Prop.forAll (Arb.fromGen positionsCoveringEveryCase) roundTrips

        let config seed = {
            Config.Quick with
                MaxTest = 1
                Name = "SAN round trip"
                Replay = Some seed
        }

        let seen =
            Array.init 4 (fun _ -> Random.mkStdGen (System.Random.Shared.NextInt64 ()))
            |> Array.Parallel.map (fun seed -> checkWithStamps (config seed) property)
            |> Array.map (fun batch ->
                match batch with
                | Some (summary, TestResult.True (data, _)) ->
                    printfn "%s" summary
                    data.Stamps |> Seq.collect snd |> Set.ofSeq
                | Some (summary, _) -> failtest summary
                | None -> failtest "FsCheck finished without a result"
            )
            |> Set.unionMany

        Expect.isEmpty "Move cases that never occurred" (Set.difference (Set.ofArray moveCases) seen)
    }

[<Tests>]
let tests =
    testList "San" [ formatAndParse; lenientParse; rejectedParse; formatIllegal; roundTrip ]
