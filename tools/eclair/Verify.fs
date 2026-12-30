module Verify

open Png

type State = { Name: string; Path: string }

type Journey = { Name: string; Path: string }

/// Screenshot states that `verify screenshot` and `verify diff` know. P14 commits their baselines.
let states = [
    { Name = "landing"; Path = "/" }
    { Name = "queued"; Path = "/" }
    {
        Name = "mid-game"
        Path = "/games/game_screenshot_mid"
    }
    {
        Name = "piece-selected"
        Path = "/games/game_screenshot_selected"
    }
    {
        Name = "promotion-picker"
        Path = "/games/game_screenshot_promotion"
    }
    {
        Name = "check"
        Path = "/games/game_screenshot_check"
    }
    {
        Name = "game-over"
        Path = "/games/game_screenshot_gameover"
    }
]

/// Journeys that `verify drive` can run.
let journeys = [
    { Name = "landing"; Path = "/" }
    { Name = "vs-computer"; Path = "/" }
    { Name = "castling"; Path = "/" }
    { Name = "en-passant"; Path = "/" }
    { Name = "promotion"; Path = "/" }
    { Name = "check"; Path = "/" }
    { Name = "matchmaking"; Path = "/" }
]

let stateNames = states |> List.map _.Name
let journeyNames = journeys |> List.map _.Name

type Difference =
    | Identical
    | Changed of pixels: int * image: Image
    | SizeMismatch of baselineWidth: int * baselineHeight: int * actualWidth: int * actualHeight: int

/// Changed pixels in a diff image are marked this red.
let marker = [| 255uy; 0uy; 0uy; 255uy |]

/// Compares two RGBA images pixel by pixel. The diff image dims unchanged pixels from the
/// baseline and marks every changed pixel red.
let compare (baseline: Image) (actual: Image) : Difference =
    if baseline.Width <> actual.Width || baseline.Height <> actual.Height then
        SizeMismatch (baseline.Width, baseline.Height, actual.Width, actual.Height)
    else
        let pixels = baseline.Width * baseline.Height
        let diff = Array.zeroCreate<byte> baseline.Pixels.Length
        let mutable changed = 0

        for index in 0 .. pixels - 1 do
            let offset = index * 4

            let same =
                baseline.Pixels[offset] = actual.Pixels[offset]
                && baseline.Pixels[offset + 1] = actual.Pixels[offset + 1]
                && baseline.Pixels[offset + 2] = actual.Pixels[offset + 2]
                && baseline.Pixels[offset + 3] = actual.Pixels[offset + 3]

            if same then
                diff[offset] <- baseline.Pixels[offset] / 4uy
                diff[offset + 1] <- baseline.Pixels[offset + 1] / 4uy
                diff[offset + 2] <- baseline.Pixels[offset + 2] / 4uy
                diff[offset + 3] <- 255uy
            else
                changed <- changed + 1
                Array.blit marker 0 diff offset 4

        if changed = 0 then
            Identical
        else
            Changed (
                changed,
                {
                    Width = baseline.Width
                    Height = baseline.Height
                    Pixels = diff
                }
            )

let percentage (baseline: Image) (pixels: int) =
    if baseline.Width * baseline.Height = 0 then
        0.0
    else
        100.0 * float pixels / float (baseline.Width * baseline.Height)
