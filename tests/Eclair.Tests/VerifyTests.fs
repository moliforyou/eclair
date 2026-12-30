module VerifyTests

open Expecto
open Png
open Verify

let private image width height colour = {
    Width = width
    Height = height
    Pixels = Array.concat [ for _ in 1 .. width * height -> colour ]
}

let private rgba r g b a : byte[] = [| r; g; b; a |]

let private pixel (image: Image) x y =
    let offset = (y * image.Width + x) * 4
    image.Pixels[offset .. offset + 3]

[<Tests>]
let tests =
    testList "verify" [
        test "identical images have no differences" {
            let picture = image 2 2 (rgba 10uy 20uy 30uy 255uy)
            Expect.equal (Verify.compare picture picture) Identical "identical"
        }

        test "a one-pixel change is counted and marked in the diff image" {
            let baseline = image 2 2 (rgba 100uy 100uy 100uy 255uy)

            let actual = {
                baseline with
                    Pixels = Array.copy baseline.Pixels
            }

            let offset = (1 * 2 + 1) * 4

            for index in 0..2 do
                actual.Pixels[offset + index] <- 200uy

            match Verify.compare baseline actual with
            | Changed (pixels, diff) ->
                Expect.equal pixels 1 "changed pixels"

                Expect.equal (diff.Width, diff.Height) (baseline.Width, baseline.Height) "diff image dimensions"

                Expect.equal (pixel diff 1 1) marker "the changed pixel is marked"
                Expect.equal (pixel diff 0 0) [| 25uy; 25uy; 25uy; 255uy |] "unchanged pixels are dimmed"
            | other -> failtestf "expected Changed, got %A" other
        }

        test "different sizes report both dimensions" {
            let baseline = image 2 2 (rgba 0uy 0uy 0uy 255uy)
            let actual = image 3 2 (rgba 0uy 0uy 0uy 255uy)
            Expect.equal (Verify.compare baseline actual) (SizeMismatch (2, 2, 3, 2)) "size mismatch"
        }

        test "PNG encode then decode keeps every pixel" {
            let original = image 3 2 (rgba 1uy 2uy 3uy 4uy)

            let original = {
                original with
                    Pixels = Array.copy original.Pixels
            }

            let offset = (1 * 3 + 2) * 4
            original.Pixels[offset] <- 250uy
            original.Pixels[offset + 1] <- 125uy
            original.Pixels[offset + 2] <- 60uy
            original.Pixels[offset + 3] <- 255uy

            match Png.encode original |> Png.decode with
            | Ok decoded -> Expect.equal decoded original "round trip"
            | Error problem -> failtestf "decode failed: %s" problem
        }

        test "a file that is not a PNG is rejected" {
            match Png.decode [| 1uy; 2uy; 3uy |] with
            | Error problem -> Expect.stringContains problem "PNG" "names the problem"
            | Ok _ -> failtest "expected an error"
        }
    ]
