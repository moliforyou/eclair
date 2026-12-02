module GameTests

open Expecto
open Game

let e2e4 = {
    From = { File = 4; Rank = 1 }
    To = { File = 4; Rank = 3 }
    Promotion = None
}

let e7e5 = {
    From = { File = 4; Rank = 6 }
    To = { File = 4; Rank = 4 }
    Promotion = None
}

let e7e8q = {
    From = { File = 4; Rank = 6 }
    To = { File = 4; Rank = 7 }
    Promotion = Some Queen
}

let b7a8n = {
    From = { File = 1; Rank = 6 }
    To = { File = 0; Rank = 7 }
    Promotion = Some Knight
}

let rejects text =
    test $"rejects \"{text}\"" { Expect.isNone (parseMove text) "parsed" }

// Bodies the Runner sent on 2026-12-01: GET /api/games/{id} twice, and a MovePlayed event from the hub.
let httpBody =
    """{"gameId":"592a97fcdd08","fen":"rnbqkbnr/pppp1ppp/8/4p3/4P3/8/PPPP1PPP/RNBQKBNR w KQkq e6 0 2","turn":"White","whitePlayerId":"a","blackPlayerId":"b","moves":[{"from":{"file":4,"rank":1},"to":{"file":4,"rank":3},"promotion":null},{"from":{"file":4,"rank":6},"to":{"file":4,"rank":4},"promotion":null}],"status":"InProgress"}"""

let hubPayload =
    """{"gameId":"6bd5f492a557","fen":"N2qkb1r/2pppppp/2n2n2/8/8/8/1PPPPPPP/RNBQKBNR w KQk - 1 6","turn":"White","whitePlayerId":"a","blackPlayerId":"b","moves":[{"from":{"file":0,"rank":1},"to":{"file":0,"rank":3},"promotion":null},{"from":{"file":1,"rank":6},"to":{"file":1,"rank":4},"promotion":null},{"from":{"file":0,"rank":3},"to":{"file":1,"rank":4},"promotion":null},{"from":{"file":0,"rank":6},"to":{"file":0,"rank":5},"promotion":null},{"from":{"file":1,"rank":4},"to":{"file":0,"rank":5},"promotion":null},{"from":{"file":2,"rank":7},"to":{"file":1,"rank":6},"promotion":null},{"from":{"file":0,"rank":5},"to":{"file":1,"rank":6},"promotion":null},{"from":{"file":1,"rank":7},"to":{"file":2,"rank":5},"promotion":null},{"from":{"file":1,"rank":6},"to":{"file":0,"rank":7},"promotion":"Knight"},{"from":{"file":6,"rank":7},"to":{"file":5,"rank":5},"promotion":null}],"status":"InProgress"}"""

let checkmateBody =
    """{"gameId":"cd0deef23952","fen":"rnb1kbnr/pppp1ppp/8/4p3/6Pq/5P2/PPPPP2P/RNBQKBNR w KQkq - 1 3","turn":"White","whitePlayerId":"a","blackPlayerId":"b","moves":[{"from":{"file":5,"rank":1},"to":{"file":5,"rank":2},"promotion":null},{"from":{"file":4,"rank":6},"to":{"file":4,"rank":4},"promotion":null},{"from":{"file":6,"rank":1},"to":{"file":6,"rank":3},"promotion":null},{"from":{"file":3,"rank":7},"to":{"file":7,"rank":3},"promotion":null}],"status":{"case":"Checkmate","winner":"Black"}}"""

let fields body =
    match parseJson body with
    | Some (:? System.Text.Json.Nodes.JsonObject as record) ->
        record
        |> Seq.map (fun pair ->
            pair.Key,
            pair.Value
            |> Option.ofObj
            |> Option.map _.ToJsonString()
            |> Option.defaultValue "null"
        )
        |> Map.ofSeq
    | _ -> failtest $"not a JSON object: {body}"

let snapshotOf body =
    parseJson body |> Option.bind readSnapshot |> Flip.Expect.wantSome "a snapshot"

[<Tests>]
let tests =
    testList "game" [
        testList "parseMove" [
            test "e2e4 is a pawn push from e2 to e4" { Expect.equal (parseMove "e2e4") (Some e2e4) "e2e4" }
            test "e7e8q promotes to a queen" { Expect.equal (parseMove "e7e8q") (Some e7e8q) "e7e8q" }
            test "b7a8n promotes to a knight" { Expect.equal (parseMove "b7a8n") (Some b7a8n) "b7a8n" }

            test "formatMove writes what parseMove reads" {
                for text in [ "e2e4"; "e7e8q"; "b7a8n"; "a1h8"; "h7h8r"; "c2c1b" ] do
                    Expect.equal (parseMove text |> Option.map formatMove) (Some text) text
            }

            rejects ""
            rejects "e2"
            rejects "e2e"
            rejects "e2e44"
            rejects "e9e4"
            rejects "i2i4"
            rejects "e2-e4"
            rejects "E2E4"
            rejects "e7e8k"
            rejects "e7e8qq"
            rejects "Nf3"
        ]

        testList "moveBody" [
            test "sends 0-based files and ranks and the promotion piece" {
                Expect.equal
                    (fields (moveBody e7e8q))
                    (Map [
                        "from", """{"file":4,"rank":6}"""
                        "to", """{"file":4,"rank":7}"""
                        "promotion", "\"Queen\""
                    ])
                    "body"
            }

            test "sends a null promotion for a plain move" {
                Expect.equal (fields (moveBody e2e4) |> Map.find "promotion") "null" "promotion"
            }
        ]

        testList "readSnapshot" [
            test "reads the HTTP body" {
                let snapshot = snapshotOf httpBody

                Expect.equal snapshot.WhitePlayer "a" "white"
                Expect.equal snapshot.BlackPlayer "b" "black"
                Expect.equal snapshot.ToMove White "to move"
                Expect.equal snapshot.Status "InProgress" "status"
                Expect.equal snapshot.Moves [ e2e4; e7e5 ] "moves"
            }

            test "reads the hub payload, promotion included" {
                let snapshot = snapshotOf hubPayload

                Expect.equal snapshot.ToMove White "to move"

                Expect.equal
                    (snapshot.Moves |> List.map formatMove)
                    [
                        "a2a4"
                        "b7b5"
                        "a4b5"
                        "a7a6"
                        "b5a6"
                        "c8b7"
                        "a6b7"
                        "b8c6"
                        "b7a8n"
                        "g8f6"
                    ]
                    "moves"

                Expect.equal snapshot.Moves[8] b7a8n "the promotion"
            }

            test "reads a status with fields as the case and its fields" {
                Expect.equal (snapshotOf checkmateBody).Status "Checkmate (winner Black)" "status"
            }

            test "refuses a body without moves" {
                Expect.isNone
                    (parseJson
                        """{"fen":"x","turn":"White","whitePlayerId":"a","blackPlayerId":"b","status":"InProgress"}"""
                     |> Option.bind readSnapshot)
                    "snapshot"
            }
        ]

        test "describe draws the board and numbers the moves" {
            let lines = describe "g1" (snapshotOf httpBody)

            Expect.contains lines "5  . . . . p . . ." "rank 5"
            Expect.contains lines "4  . . . . P . . ." "rank 4"
            Expect.contains lines "   a b c d e f g h" "files"
            Expect.contains lines "moves: 1. e2e4 e7e5" "moves"
        }

        test "describeEvent names the last move and who plays next" {
            Expect.equal
                (describeEvent (snapshotOf hubPayload))
                "move 10 g8f6 by b. White (a) to move. InProgress. FEN N2qkb1r/2pppppp/2n2n2/8/8/8/1PPPPPPP/RNBQKBNR w KQk - 1 6"
                "event line"
        }
    ]
