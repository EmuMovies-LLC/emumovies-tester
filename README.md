# EmuMovies API tester

A Windows console client for inspecting the EmuMovies API and exercising a full sync. Run `dotnet run --project emumovies-tester.csproj` with .NET 8 installed, or launch the published executable. The default endpoint is `https://localhost:7227`. Local HTTP is intended only for loopback tests with fake credentials. Production is an explicit choice: `https://emapi.emumovies.com/`.

![EmuMovies tester showing exact, fuzzy, normalized and missing matches during a Sega Genesis sync](screenshot.png)

*Captured from the Windows CLI using a local test server and sample data.*

## Sign in

Enter an access token obtained directly from EmuMovies at the hidden prompt, or supply `EMUMOVIES_TOKEN` through the process environment. Do not pass credentials on the command line. If your existing registered client supports direct password sign-in, set `EMUMOVIES_CLIENT_ID` and, only when required, inject `EMUMOVIES_CLIENT_SECRET` privately. Interactive sign-in then offers a single direct request to EmuMovies.com. Never distribute a client secret with a desktop app. The media API receives only an access token to start a short-lived session; subsequent requests use `Authorization: Session ...`.

The tester no longer reads or writes `.env` or `config.json`. Securely remove any old plaintext login or token files you no longer need and rotate previously exposed credentials. Sessions and credentials stay in memory. A new session is requested when the local one expires if the provider token is still available. Sign in again on 401. Stop on 429/503 rather than hammering the provider.

## Terminal dashboard

The dashboard shows the API origin, membership, match confidence, planned download size and sync totals. Type to filter the system picker. The preview shows the first 12 entries with counts for the entire plan. Sync processes **all** ready entries, including those outside the preview. Use `--all` to inspect the complete plan before confirming.

- `--verbose` includes sanitized HTTP paths, status codes and timings.
- `--plain` keeps the original line-oriented output and HTTP diagnostics. This is automatic when piping or redirecting stdout.
- `--dashboard` keeps the formatted layout when redirecting output. Live progress appears only in interactive terminals.

These display flags alone still open the guided prompts. Add `--mode` to run a specific operation without prompts.

## Interactive flow

1. Choose the API origin, authenticate, and review member ID, membership and session expiry.
2. Choose `catalog` for systems and types, `match` for a single ROM name, `browse` for games and available files, `preview` to inspect a directory without writing, or `sync` to download.
3. Choose a system, media types, your ROM directory and output directory. Only direct child filenames are submitted, never game data. The tester requests one authenticated list per type in batches of up to 10,000.
4. Inspect the proposed matches, confidence, sizes, missing files, restrictions and name collisions. Nothing is saved until you confirm. The API keeps MAME exact-only.
5. Verified-length transfers are renamed from `.part` to `<output>/<type>/<system>/<ROM stem>.<media extension>`. Rerun to skip same-sized files and resume partial files when the server returns a valid range. Size checks are not checksums; remove stale partials when changing libraries or sources. Ctrl+C stops a run. Review the counts and sanitized request timings.

## Noninteractive mode

Provide `EMUMOVIES_TOKEN` privately. Example PowerShell commands with the API already running:

```powershell
$app = '.\bin\Release\net8.0\win-x64\publish\emumovies-tester.exe'
$api = 'https://localhost:7227'
& $app --api $api --mode catalog
& $app --api $api --mode match --system 'Nintendo 64' --file 'Example (USA).z64'
& $app --api $api --mode browse --system 'Nintendo 64' --types 'Logos - Game'
& $app --api $api --mode preview --system 'Nintendo 64' --types 'Logos - Game;Boxes - 2D' --roms .\games --output .\media
& $app --api $api --mode sync --system 'Nintendo 64' --types 'Logos - Game;Boxes - 2D' --roms .\games --output .\media
```

`--system` accepts an exact name or GUID. With arguments the default mode is preview. Explicit `--mode sync` writes without confirmation. Exit codes: 0 completed (check unavailable counts), 1 failed, 2 cancelled or timed out.

## Build and test on Windows

```powershell
dotnet test emumovies-tester.Tests -c Release
dotnet publish emumovies-tester.csproj -c Release -r win-x64 --self-contained true
# With the matching HyperAI-API checkout and .NET 10 SDK:
& E:\dev\HyperAI-API\scripts\Test-EmuMoviesLocal.ps1 -TesterRoot $PWD.Path
```

The last command runs this executable against an isolated API on a temporary loopback port with simulated account data, sample media and no live Invision requests. It checks browsing, matching, preview, sync, repeat sync and range resume.
