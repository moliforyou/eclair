namespace ChessPlatform.Client

open Bolero.Html

/// Every class that wwwroot/app.css styles. Markup names classes only through this type.
/// Client.Tests fails when the rendered markup, this type and app.css disagree.
[<RequireQualifiedAccess>]
type Css =
    | Page
    | Header
    | HeaderStatus
    | Brand
    | BrandMark
    | BrandName
    | BrandTagline
    | Connection
    | Latency
    | Landing
    | Title
    | Subtitle
    | Error
    | Panels
    | Panel
    | PanelHeading
    | Hint
    | Actions
    | Button
    | Input
    | Board
    | Square
    | LightSquare
    | DarkSquare
    | Piece
    | WhitePiece
    | BlackPiece
    | StatusBanner
    | Ledger
    | Meta

module Css =
    let name css =
        match css with
        | Css.Page -> "page"
        | Css.Header -> "header"
        | Css.HeaderStatus -> "header-status"
        | Css.Brand -> "brand"
        | Css.BrandMark -> "brand-mark"
        | Css.BrandName -> "brand-name"
        | Css.BrandTagline -> "brand-tagline"
        | Css.Connection -> "connection"
        | Css.Latency -> "latency"
        | Css.Landing -> "landing"
        | Css.Title -> "title"
        | Css.Subtitle -> "subtitle"
        | Css.Error -> "error"
        | Css.Panels -> "panels"
        | Css.Panel -> "panel"
        | Css.PanelHeading -> "panel-heading"
        | Css.Hint -> "hint"
        | Css.Actions -> "actions"
        | Css.Button -> "button"
        | Css.Input -> "input"
        | Css.Board -> "board"
        | Css.Square -> "square"
        | Css.LightSquare -> "light-square"
        | Css.DarkSquare -> "dark-square"
        | Css.Piece -> "piece"
        | Css.WhitePiece -> "white-piece"
        | Css.BlackPiece -> "black-piece"
        | Css.StatusBanner -> "status-banner"
        | Css.Ledger -> "ledger"
        | Css.Meta -> "meta"

    let classes (list: Css list) =
        attr.``class`` (list |> List.map name |> String.concat " ")
