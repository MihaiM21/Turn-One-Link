# Turn One Link

Records your laps in Assetto Corsa Competizione, EA SPORTS F1 25 and iRacing, and sends them to
[Turn One](https://turnonehub.com), where you see in which corner the time went.

- **Install:** get it from [turnonehub.com/download](https://turnonehub.com/download). It needs 64-bit Windows 10 or 11
  and nothing else.
- **Sign in:** Link shows a code and opens the site, where you approve it. It never sees your password.
- **Drive:** open your sim with Link running. For F1 25, switch UDP telemetry on, port 20777.
- **No connection?** Laps are kept on your PC and sent later.

Assetto Corsa works too, as an experiment: its laps don't count for the leaderboards.

Unofficial. Not connected to any of the games or their makers.

## Working on it

.NET 10 SDK, on Windows:

```powershell
dotnet build "Turn One Link.sln"
dotnet test "Turn One Link.sln"
dotnet run --project "Turn One Link.csproj"
```

A Debug build talks to the dev server and keeps its own data folder, so it never touches an installed Link.
More in [docs/README.md](docs/README.md); how to publish a version in [docs/RELEASING.md](docs/RELEASING.md).
