module Tests

open System
open System.IO
open Expecto
open Microsoft.AspNetCore.Components.Rendering
open Microsoft.AspNetCore.Components.RenderTree
open Microsoft.FSharp.Reflection
open Bolero
open ChessPlatform.Client

let private wwwroot =
    Path.GetFullPath (Path.Combine (__SOURCE_DIRECTORY__, "../../src/client/wwwroot"))

let private stylesheets = [
    for path in Directory.GetFiles (wwwroot, "*.css") |> Array.sort ->
        nonNull (Path.GetFileName path), Stylesheet.rules (File.ReadAllText path)
]

/// Every screen the client shows. A class that only a missing screen renders reads as unused.
let private screens = [ "landing", Main.view (Main.init "alice") ignore ]

let private attributes name (node: Node) =
    use builder = new RenderTreeBuilder ()
    node.Invoke (obj (), builder, 0) |> ignore
    let frames = builder.GetFrames ()

    [
        for frame in frames.Array[.. frames.Count - 1] do
            if frame.FrameType = RenderTreeFrameType.Attribute && frame.AttributeName = name then
                match frame.AttributeValue with
                | :? string as value -> value
                | _ -> ()
    ]

let private registry =
    FSharpType.GetUnionCases typeof<Css>
    |> Array.map (fun case -> Css.name (nonNull (FSharpValue.MakeUnion (case, [||])) :?> Css))
    |> Set.ofArray

let private rendered =
    screens
    |> List.collect (snd >> attributes "class")
    |> List.collect (fun value -> List.ofArray (value.Split (' ', StringSplitOptions.RemoveEmptyEntries)))
    |> Set.ofList

let private styled =
    stylesheets
    |> List.collect (snd >> List.collect Stylesheet.classes)
    |> Set.ofList

let private listed (names: string seq) = String.Join (", ", names)

let classTests =
    testList "Classes" [
        test "the markup renders only classes that Css defines" {
            let unknown = rendered - registry

            Expect.isEmpty
                unknown
                $"The markup renders {listed unknown}, which Css does not define. Add a case to Css in src/client/Css.fs and render it with Css.classes"
        }

        test "the stylesheets style every class that Css defines" {
            let unstyled = registry - styled

            Expect.isEmpty
                unstyled
                $"Css defines {listed unstyled}, which no stylesheet in src/client/wwwroot styles. Add a rule, or delete the case"
        }

        test "the stylesheets style only classes that the markup renders" {
            let unused = styled - rendered

            Expect.isEmpty
                unused
                $"The stylesheets style {listed unused}, which no screen in Client.Tests renders. Delete the rule, or add the screen that renders it to screens"
        }

        test "the parser finds classes in compound selectors and @media, not in values or comments" {
            let css =
                """
                /* .commented { color: red } */
                @import url("tokens.css");
                .a .b:hover, .c > span { background: url(icon.png); }
                @media (max-width: 40rem) { .d { margin: 0; } }
                """

            let found = Stylesheet.rules css |> List.collect Stylesheet.classes
            Expect.equal found [ "a"; "b"; "c"; "d" ] "classes"
        }
    ]

let private rawValues = [
    for file, rules in stylesheets do
        if file <> "tokens.css" then
            for rule in rules do
                for property, value in rule.Declarations do
                    for raw in Stylesheet.rawValues property value ->
                        $"{file}: {rule.Selector} {{ {property}: {value} }} uses {raw}"
    for screen, node in screens do
        for style in attributes "style" node do
            for property, value in Stylesheet.declarations style do
                for raw in Stylesheet.rawValues property value -> $"the {screen} markup: style=\"{style}\" uses {raw}"
]

let tokenTests =
    testList "Tokens" [
        test "colours and lengths outside tokens.css come from custom properties" {
            Expect.isEmpty
                rawValues
                $"""Raw values outside tokens.css:
{String.Join (Environment.NewLine, rawValues)}
Add a custom property to src/client/wwwroot/tokens.css, then use var(...)"""
        }

        testList "the raw-value check" [
            for property, value, expected in
                [
                    "color", "#fff", [ "#fff" ]
                    "background", "rgba(0, 0, 0, 0.4)", [ "rgba(0, 0, 0, 0.4)" ]
                    "color", "Gold", [ "Gold" ]
                    "padding", "0 12px", [ "12px" ]
                    "margin", "-1.5rem auto", [ "-1.5rem" ]
                    "letter-spacing", "0.1em", [ "0.1em" ]
                    "min-height", "100vh", [ "100vh" ]
                    "width", "50%", [ "50%" ]
                    "margin", "1px", [ "1px" ]
                    "border-bottom", "1px solid var(--color-line)", []
                    "width", "100%", []
                    "padding", "0 0px", []
                    "color", "var(--color-gold)", []
                    "grid-template-columns", "repeat(8, var(--size-square))", []
                ] ->
                test $"{property}: {value}" { Expect.equal (Stylesheet.rawValues property value) expected "raw values" }
        ]
    ]

[<Tests>]
let allTests = testList "Client Tests" [ classTests; tokenTests ]

[<EntryPoint>]
let main args = runTestsWithCLIArgs [] args allTests
