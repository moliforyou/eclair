module Stylesheet

open System
open System.Drawing
open System.Globalization
open System.Text.RegularExpressions

type Rule = {
    Selector: string
    Declarations: (string * string) list
}

let declarations (block: string) = [
    for declaration in block.Split ';' do
        match declaration.Split (':', 2) with
        | [| property; value |] -> property.Trim().ToLowerInvariant (), value.Trim ()
        | _ -> ()
]

/// The rules that have declarations, including those inside @media. CSS nesting is not supported.
let rules (css: string) =
    let uncommented = Regex.Replace (css, @"/\*.*?\*/", "", RegexOptions.Singleline)

    Regex.Matches (uncommented, "([^{}]*)([{}])")
    |> Seq.fold
        (fun (selectors, rules) (token: Match) ->
            let text = token.Groups[1].Value

            match token.Groups[2].Value, selectors with
            | "{", _ -> (Array.last (text.Split ';')).Trim () :: selectors, rules
            | _, selector :: outer when not (String.IsNullOrWhiteSpace text) ->
                outer,
                {
                    Selector = selector
                    Declarations = declarations text
                }
                :: rules
            | _, _ :: outer -> outer, rules
            | _, [] -> [], rules
        )
        ([], [])
    |> snd
    |> List.rev

let classes rule =
    if rule.Selector.StartsWith '@' then
        []
    else
        [
            for name in Regex.Matches (rule.Selector, @"\.(-?[_a-zA-Z][\w-]*)") -> name.Groups[1].Value
        ]

let private webColours =
    Enum.GetValues<KnownColor> ()
    |> Seq.map Color.FromKnownColor
    |> Seq.filter (fun colour -> not colour.IsSystemColor && colour.Name <> "Transparent")
    |> Seq.map _.Name.ToLowerInvariant()
    |> Set.ofSeq

let private colourLiterals = [
    Regex @"#[0-9a-fA-F]{3,8}(?![\w-])"
    Regex @"(?<![\w-])(?:rgba?|hsla?|hwb|lab|lch|oklab|oklch|color)\([^)]*\)"
]

let private word = Regex @"(?<![\w-])[a-zA-Z]+(?![\w(-])"

let private length =
    Regex @"(?<![\w.#])-?(\d*\.?\d+)(px|r?em|v(?:h|w|min|max)|[sld]v[hw]|ch|ex|pt|pc|cm|mm|in|%)(?![\w-])"

/// The design doc's allowlist: 0, 1px borders and 100%.
let private allowed (property: string) (literal: Match) =
    Double.Parse (literal.Groups[1].Value, CultureInfo.InvariantCulture) = 0.0
    || literal.Value = "100%"
    || (literal.Value = "1px" && property.StartsWith "border")

/// Colours and lengths written as literals instead of custom properties from tokens.css.
let rawValues (property: string) (value: string) = [
    for pattern in colourLiterals do
        for literal in pattern.Matches value do
            yield literal.Value
    for name in word.Matches value do
        if webColours.Contains (name.Value.ToLowerInvariant ()) then
            yield name.Value
    for literal in length.Matches value do
        if not (allowed property literal) then
            yield literal.Value
]
