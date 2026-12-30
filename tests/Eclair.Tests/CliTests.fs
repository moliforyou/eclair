module CliTests

open Expecto
open Cli
open GameTests

let parsed args =
    match parse args with
    | Execute (command, json) -> Some (command, json)
    | Help _
    | Misuse _ -> None

let parses args expected =
    test (String.concat " " args) { Expect.equal (parsed args) expected "parsed command" }

[<Tests>]
let tests =
    testList "parse" [
        parses [ "env"; "up" ] (Some (EnvUp, false))
        parses [ "env"; "down" ] (Some (EnvDown (false, false), false))
        parses [ "env"; "down"; "--volumes" ] (Some (EnvDown (true, false), false))
        parses [ "env"; "down"; "--dry-run"; "--volumes" ] (Some (EnvDown (true, true), false))
        parses [ "env"; "down"; "--force" ] None
        parses [ "env"; "doctor" ] (Some (EnvDoctor, false))
        parses [ "env"; "doctor"; "--json" ] (Some (EnvDoctor, true))
        parses [ "env"; "doctor"; "--volumes" ] None
        parses [ "run" ] (Some (Run false, false))
        parses [ "run"; "--release" ] (Some (Run true, false))
        parses [ "run"; "--watch" ] None
        parses [ "db"; "reset" ] (Some (DbReset false, false))
        parses [ "db"; "reset"; "--dry-run" ] (Some (DbReset true, false))
        parses [ "db"; "seed" ] None
        parses [ "game"; "new" ] (Some (GameNew ("white", "black", []), false))
        parses [ "game"; "new"; "--white"; "a"; "--black"; "b" ] (Some (GameNew ("a", "b", []), false))
        parses [ "game"; "new"; "--moves"; "e2e4 e7e5" ] (Some (GameNew ("white", "black", [ e2e4; e7e5 ]), false))
        parses [ "game"; "new"; "--moves"; "e2e4 Nf3" ] None
        parses [ "game"; "new"; "--white"; "--black" ] None
        parses [ "game"; "new"; "--vs-computer" ] (Some (GameNew ("white", "computer", []), false))
        parses [ "game"; "new"; "--vs-computer"; "--white"; "a" ] (Some (GameNew ("a", "computer", []), false))
        parses [ "game"; "new"; "--vs-computer"; "--black"; "b" ] (Some (GameNew ("computer", "b", []), false))
        parses [ "game"; "new"; "--vs-computer"; "--white"; "a"; "--black"; "b" ] None
        parses [ "game"; "new"; "--vs-computer"; "--moves"; "e2e4" ] None
        parses [ "game"; "move"; "g1"; "e7e8q"; "--as"; "a" ] (Some (GameMove ("g1", e7e8q, "a"), false))
        parses [ "game"; "move"; "g1"; "--as"; "a"; "e2e4"; "--json" ] (Some (GameMove ("g1", e2e4, "a"), true))
        parses [ "game"; "move"; "g1"; "e2e4" ] None
        parses [ "game"; "move"; "g1"; "e9e4"; "--as"; "a" ] None
        parses [ "game"; "move"; "g1"; "e2e4"; "e7e5"; "--as"; "a" ] None
        parses [ "game"; "show"; "g1" ] (Some (GameShow "g1", false))
        parses [ "game"; "show" ] None
        parses [ "game"; "watch"; "g1"; "--json" ] (Some (GameWatch "g1", true))
        parses [ "test"; "--e2e" ] (Some (Test E2eSuites, false))
        parses [ "test"; "--unit"; "--e2e" ] None
        parses [ "verify"; "install" ] (Some (VerifyInstall, false))
        parses [ "verify"; "drive"; "landing" ] (Some (VerifyDrive "landing", false))
        parses [ "verify"; "drive"; "bogus" ] None
        parses [ "verify"; "screenshot"; "landing"; "--json" ] (Some (VerifyScreenshot "landing", true))
        parses [ "verify"; "diff"; "landing" ] (Some (VerifyDiff "landing", false))
        parses [ "verify"; "diff" ] None
    ]
