module Helpers

open ChessPlatform.Domain

let play (state: GameState) (fromFile, fromRank) (toFile, toRank) =
    Game.playMove state {
        From = (fromFile, fromRank)
        To = (toFile, toRank)
        Promotion = None
    }

let playPromo (state: GameState) (fromFile, fromRank) (toFile, toRank) promo =
    Game.playMove state {
        From = (fromFile, fromRank)
        To = (toFile, toRank)
        Promotion = Some promo
    }

let unwrap result =
    match result with
    | Ok v -> v
    | Error e -> failwith $"Expected Ok but got Error: {e}"

let expectError result =
    match result with
    | Ok _ -> failwith "Expected Error but got Ok"
    | Error e -> e
