module SanReplayTests

open System
open System.Diagnostics
open Expecto
open Expecto.Flip
open ChessPlatform.Domain
open Helpers

type private PublishedGame = {
    Name: string
    Source: string
    Moves: string
    FinalFen: string
}

let private sanTokens (movetext: string) =
    movetext.Split ([| ' '; '\n'; '\r' |], StringSplitOptions.RemoveEmptyEntries)
    |> Array.filter (fun token ->
        not (token.EndsWith '.')
        && not (List.contains token [ "1-0"; "0-1"; "1/2-1/2"; "*" ])
    )
    |> List.ofArray

let private replayFormatting (moves: Move list) =
    moves
    |> List.mapFold (fun state move -> San.format state move, Game.applyMove state move |> unwrap) (Game.newGame ())

let private movesOf (sans: string list) =
    sans
    |> List.mapFold
        (fun state san ->
            let move = San.parse state san |> unwrap
            move, Game.applyMove state move |> unwrap
        )
        (Game.newGame ())
    |> fst

let private publishedGames = [
    {
        Name = "Morphy v Duke Karl and Count Isouard, Paris 1858 (the Opera Game)"
        Source =
            "Moves: https://lichess.org/study/aVdQHxwx/jHDna5ZE, the same as https://en.wikipedia.org/wiki/Opera_Game. "
            + "Final position: the Wikipedia diagram 'Final position after 17.Rd8#', which gives the board and so Black to move."
        Moves =
            """1. e4 e5 2. Nf3 d6 3. d4 Bg4 4. dxe5 Bxf3 5. Qxf3 dxe5 6. Bc4 Nf6 7. Qb3 Qe7 8. Nc3 c6 9. Bg5 b5
            10. Nxb5 cxb5 11. Bxb5+ Nbd7 12. O-O-O Rd8 13. Rxd7 Rxd7 14. Rd1 Qe6 15. Bxd7+ Nxd7 16. Qb8+ Nxb8
            17. Rd8# 1-0"""
        FinalFen = "1n1Rkb1r/p4ppp/4q3/4p1B1/4P3/8/PPP2PPP/2K5 b"
    }
    {
        Name = "Kasparov v Topalov, Wijk aan Zee 1999"
        Source =
            "Moves: https://lichess.org/9gFZXLl5, linked from https://en.wikipedia.org/wiki/Kasparov%27s_Immortal. "
            + "Final position: the FEN of that Wikipedia article's diagram 'The final position'."
        Moves =
            """1. e4 d6 2. d4 Nf6 3. Nc3 g6 4. Be3 Bg7 5. Qd2 c6 6. f3 b5 7. Nge2 Nbd7 8. Bh6 Bxh6 9. Qxh6 Bb7
            10. a3 e5 11. O-O-O Qe7 12. Kb1 a6 13. Nc1 O-O-O 14. Nb3 exd4 15. Rxd4 c5 16. Rd1 Nb6 17. g3 Kb8
            18. Na5 Ba8 19. Bh3 d5 20. Qf4+ Ka7 21. Rhe1 d4 22. Nd5 Nbxd5 23. exd5 Qd6 24. Rxd4 cxd4 25. Re7+ Kb6
            26. Qxd4+ Kxa5 27. b4+ Ka4 28. Qc3 Qxd5 29. Ra7 Bb7 30. Rxb7 Qc4 31. Qxf6 Kxa3 32. Qxa6+ Kxb4
            33. c3+ Kxc3 34. Qa1+ Kd2 35. Qb2+ Kd1 36. Bf1 Rd2 37. Rd7 Rxd7 38. Bxc4 bxc4 39. Qxh8 Rd3 40. Qa8 c3
            41. Qa4+ Ke1 42. f4 f5 43. Kc1 Rd2 44. Qa7 1-0"""
        FinalFen = "8/Q6p/6p1/5p2/5P2/2p3P1/3r3P/2K1k3 b - - 3 44"
    }
    {
        Name = "Svidler v Malakhov, Khanty-Mansiysk 2009, ending in the underpromotion dxe1=N+"
        Source =
            "Moves: the Lichess masters database, https://explorer.lichess.ovh/masters/pgn/CtimhTgg, the same as "
            + "https://en.wikipedia.org/wiki/Promotion_(chess). Final position: lastFen of "
            + "https://lichess.org/game/export/CtimhTgg?lastFen=true, whose import resets the move number, so it is left out."
        Moves =
            """1. d4 d5 2. c4 c6 3. Nc3 Nf6 4. Nf3 a6 5. e3 b5 6. c5 g6 7. Bd3 Bg4 8. h3 Bxf3 9. Qxf3 Bg7 10. g4 e5
            11. Qg3 Nfd7 12. Ne2 Qe7 13. O-O h5 14. f3 Nf8 15. a4 b4 16. Bd2 a5 17. e4 dxe4 18. Bxe4 Ne6
            19. Rae1 h4 20. Qf2 O-O 21. f4 exd4 22. f5 Nxc5 23. Bb1 d3 24. Nc1 Qd6 25. Ba2 Bd4 26. Be3 Ne4
            27. Qxh4 g5 28. Qh5 d2 29. f6 Qxf6 30. Bxd4 Qxd4+ 31. Kg2 dxe1=N+ 0-1"""
        FinalFen = "rn3rk1/5p2/2p5/p5pQ/Pp1qn1P1/7P/BP4K1/2N1nR2 w - - 0"
    }
]

let private replaysPublishedGame (game: PublishedGame) =
    test game.Name {
        let sans = sanTokens game.Moves
        let published = game.FinalFen.Split ' '

        let reached =
            (FenParser.toFen (playMoves sans)).Split ' ' |> Array.truncate published.Length

        Expect.equal $"final position, against {game.Source}" published reached
        Expect.equal "format writes the published SAN" sans (fst (replayFormatting (movesOf sans)))
    }

let private carlsenNepomniachtchi200Plies =
    // Carlsen v Nepomniachtchi, World Championship 2021, game 6, moves 1 to 100 of 136.
    // Source: the Lichess masters database, https://explorer.lichess.ovh/masters/pgn/GigY8gpa
    """1. d4 Nf6 2. Nf3 d5 3. g3 e6 4. Bg2 Be7 5. O-O O-O 6. b3 c5 7. dxc5 Bxc5 8. c4 dxc4 9. Qc2 Qe7
    10. Nbd2 Nc6 11. Nxc4 b5 12. Nce5 Nb4 13. Qb2 Bb7 14. a3 Nc6 15. Nd3 Bb6 16. Bg5 Rfd8 17. Bxf6 gxf6
    18. Rac1 Nd4 19. Nxd4 Bxd4 20. Qa2 Bxg2 21. Kxg2 Qb7+ 22. Kg1 Qe4 23. Qc2 a5 24. Rfd1 Kg7 25. Rd2 Rac8
    26. Qxc8 Rxc8 27. Rxc8 Qd5 28. b4 a4 29. e3 Be5 30. h4 h5 31. Kh2 Bb2 32. Rc5 Qd6 33. Rd1 Bxa3
    34. Rxb5 Qd7 35. Rc5 e5 36. Rc2 Qd5 37. Rdd2 Qb3 38. Ra2 e4 39. Nc5 Qxb4 40. Nxe4 Qb3 41. Rac2 Bf8
    42. Nc5 Qb5 43. Nd3 a3 44. Nf4 Qa5 45. Ra2 Bb4 46. Rd3 Kh6 47. Rd1 Qa4 48. Rda1 Bd6 49. Kg1 Qb3
    50. Ne2 Qd3 51. Nd4 Kh7 52. Kh2 Qe4 53. Rxa3 Qxh4+ 54. Kg1 Qe4 55. Ra4 Be5 56. Ne2 Qc2 57. R1a2 Qb3
    58. Kg2 Qd5+ 59. f3 Qd1 60. f4 Bc7 61. Kf2 Bb6 62. Ra1 Qb3 63. Re4 Kg7 64. Re8 f5 65. Raa8 Qb4
    66. Rac8 Ba5 67. Rc1 Bb6 68. Re5 Qb3 69. Re8 Qd5 70. Rcc8 Qh1 71. Rc1 Qd5 72. Rb1 Ba7 73. Re7 Bc5
    74. Re5 Qd3 75. Rb7 Qc2 76. Rb5 Ba7 77. Ra5 Bb6 78. Rab5 Ba7 79. Rxf5 Qd3 80. Rxf7+ Kxf7 81. Rb7+ Kg6
    82. Rxa7 Qd5 83. Ra6+ Kh7 84. Ra1 Kg6 85. Nd4 Qb7 86. Ra2 Qh1 87. Ra6+ Kf7 88. Nf3 Qb1 89. Rd6 Kg7
    90. Rd5 Qa2+ 91. Rd2 Qb1 92. Re2 Qb6 93. Rc2 Qb1 94. Nd4 Qh1 95. Rc7+ Kf6 96. Rc6+ Kf7 97. Nf3 Qb1
    98. Ng5+ Kg7 99. Ne6+ Kf7 100. Nd4 Qh1"""

let private milliseconds (work: unit -> 'a) =
    let watch = Stopwatch.StartNew ()
    work () |> ignore
    watch.Elapsed.TotalMilliseconds

let private median (values: float list) =
    let sorted = List.sort values
    sorted[sorted.Length / 2]

let private sanOverhead =
    test "replaying and formatting 200 plies costs at most 3x replaying them with Game.applyMove alone" {
        let sans = sanTokens carlsenNepomniachtchi200Plies
        let moves = movesOf sans

        let replay () =
            moves
            |> List.fold (fun state move -> Game.applyMove state move |> unwrap) (Game.newGame ())

        let formatted, final = replayFormatting moves
        Expect.equal "plies" 200 moves.Length
        Expect.equal "format writes the published SAN" sans formatted
        Expect.equal "both replays reach one position" (replay ()).Board final.Board

        let rounds =
            List.init
                3
                (fun round ->
                    if round % 2 = 0 then
                        let baseline = milliseconds replay
                        baseline, milliseconds (fun () -> replayFormatting moves)
                    else
                        let withSan = milliseconds (fun () -> replayFormatting moves)
                        milliseconds replay, withSan
                )

        let ratio =
            rounds |> List.map (fun (baseline, withSan) -> withSan / baseline) |> median

        printfn
            "SAN overhead: applyMove alone %.1f ms, applyMove and format %.1f ms, median ratio %.2fx over %d rounds"
            (median (List.map fst rounds))
            (median (List.map snd rounds))
            ratio
            rounds.Length

        Expect.isTrue $"median ratio %.2f{ratio} is above 3" (ratio <= 3.0)
    }

[<Tests>]
let tests =
    testList "San replay" [
        testList "published games" (List.map replaysPublishedGame publishedGames)
        testSequenced sanOverhead
    ]
