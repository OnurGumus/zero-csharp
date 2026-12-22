module Program

open System
open System.Net.Http
open System.Security.Claims
open Microsoft.AspNetCore.Authentication
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http

[<EntryPoint>]
let main (_: string[]) =
    use app = WebApplication.Create()
    let sessions = CookieSessions("https://app.example",
        Func<string, ClaimsPrincipal>(fun _ -> null))
    // docs:validate
    let validate = Func<string, ClaimsPrincipal>(fun token ->
        if token <> "fixture" then null
        else
            let claims = [| Claim(ClaimTypes.Name, "Ada")
                            Claim(ClaimTypes.Role, "Admin")
                            Claim("tenant", "one") |]
            ClaimsPrincipal(ClaimsIdentity(claims, "Bearer")))
    // docs:end
    // docs:protect
    app.UseAuthentication(sessions, validate) |> ignore
    app.UseAuthorization() |> ignore
    app.MapGet("/me", fun (ctx: HttpContext) -> ctx.User.Identity.Name)
        .RequireAuthorization() |> ignore
    app.MapGet("/reports", fun () -> "reports").RequireRole("Admin")
        .RequireAuthorization(fun (user: ClaimsPrincipal) ->
            user.HasClaim("tenant", "one")) |> ignore
    // docs:end
    let running = app.RunAsync(0)
    use client = new HttpClient()
    let url = "http://127.0.0.1:" + string app.Port
    use denied = client.GetAsync(url + "/reports").Result
    if int denied.StatusCode <> 401 then failwith "missing credentials"
    client.DefaultRequestHeaders.Add("Authorization", "Bearer fixture")
    if client.GetStringAsync(url + "/me").Result <> "Ada" then failwith "user"
    if client.GetStringAsync(url + "/reports").Result <> "reports" then failwith "role"
    app.Stop()
    running.Wait()
    Console.WriteLine("F# authentication passed")
    0
