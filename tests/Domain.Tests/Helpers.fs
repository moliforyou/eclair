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

let playMovesFrom (start: GameState) (sans: string list) =
    sans
    |> List.fold
        (fun state san ->
            match San.parse state san with
            | Ok move -> Game.applyMove state move |> unwrap
            | Error e -> failwith $"Could not play {san}: {e}"
        )
        start

let playMoves (sans: string list) = playMovesFrom (Game.newGame ()) sans
