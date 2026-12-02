module SanReplayTests

open System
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

[<Tests>]
let tests =
    testList "San replay" [ testList "published games" (List.map replaysPublishedGame publishedGames) ]
