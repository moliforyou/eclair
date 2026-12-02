namespace ChessPlatform.WebApi

open Microsoft.AspNetCore.SignalR
open System.Threading.Tasks
open ChessPlatform.Contracts

type GameHub() =
    inherit Hub()

    [<HubMethodName(HubMethods.JoinGame)>]
    member this.JoinGame(gameId: string) =
        this.Groups.AddToGroupAsync (this.Context.ConnectionId, gameId)

    [<HubMethodName(HubMethods.JoinLobby)>]
    member this.JoinLobby(userId: string) =
        this.Groups.AddToGroupAsync (this.Context.ConnectionId, "user_" + userId)

    [<HubMethodName(HubMethods.Ping)>]
    member this.Ping() = Task.CompletedTask
