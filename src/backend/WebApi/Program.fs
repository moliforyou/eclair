namespace ChessPlatform.WebApi

open System.Threading.Tasks
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Hosting
open Microsoft.AspNetCore.Http
open Microsoft.Extensions.DependencyInjection
open Falco
open Falco.Routing
open ChessPlatform.Application
open ChessPlatform.Contracts
open ChessPlatform.Infrastructure

module Program =

    type Marker = class end

    [<EntryPoint>]
    let main args =
        let builder = WebApplication.CreateBuilder (args)

        // Only Development reads the build's static web assets manifest by default, and the Runner
        // starts in Production. Without this, Production serves /_framework but not index.html.
        builder.WebHost.UseStaticWebAssets () |> ignore

        builder.Services
            .AddSignalR()
            .AddJsonProtocol (fun protocol -> protocol.PayloadSerializerOptions <- Json.options)
        |> ignore

        let pgConn =
            builder.Configuration.["ConnectionStrings:Postgres"]
            |> Option.ofObj
            |> Option.defaultValue ""

        let redisConn =
            builder.Configuration.["ConnectionStrings:Redis"]
            |> Option.ofObj
            |> Option.defaultValue ""

        builder.Services.AddSingleton<IGameRepository> (fun _ -> PostgresRepo (pgConn) :> IGameRepository)
        |> ignore

        builder.Services.AddSingleton<IMessageBus> (fun _ -> RedisBus (redisConn) :> IMessageBus)
        |> ignore

        builder.Services.AddHostedService<SignalRMoveBroadcaster> () |> ignore
        builder.Services.AddHostedService<MatchmakingBroadcaster> () |> ignore

        let app = builder.Build ()

        app.UseRouting () |> ignore

        let repo = app.Services.GetRequiredService<IGameRepository> ()
        let bus = app.Services.GetRequiredService<IMessageBus> ()

        let falcoEndpoints = [
            post "/api/matchmaking" (Handlers.matchmakingHandler bus)
            delete "/api/matchmaking" (Handlers.cancelMatchmakingHandler bus)
            post "/api/games/{id}/move" (Handlers.playMoveHandler repo bus)
            post "/api/games/{id}/create" (Handlers.createGameHandler repo bus)
            get "/api/games/{id}" (Handlers.getGameHandler repo)
        ]


        app.UseFalco (falcoEndpoints) |> ignore

        app.UseEndpoints (fun endpoints -> endpoints.MapHub<GameHub> ("/hubs/game") |> ignore)
        |> ignore

        app.MapStaticAssets () |> ignore

        let notFound =
            RequestDelegate (fun context ->
                context.Response.StatusCode <- StatusCodes.Status404NotFound
                Task.CompletedTask
            )

        for prefix in [ "/api"; "/hubs" ] do
            app.MapFallback ($"{prefix}/{{**path}}", notFound) |> ignore

        app.MapFallbackToFile "index.html" |> ignore

        app.Run ()
        0
