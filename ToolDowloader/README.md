# Bilibili Downloader

Local Windows desktop application for analyzing and downloading Bilibili videos that the user is permitted to access.

The application does not bypass DRM, CAPTCHA, paywalls, authentication, regional restrictions, or other access controls.

## Channel downloads

Use **Tải theo kênh** to scan a public Bilibili space URL such as
`https://space.bilibili.com/<UID>/video`, or enter the numeric UID directly. The scanner:

- automatically routes a channel URL pasted into the main **URL video hoặc kênh** field;
- walks every public archive page and expands every multipart video;
- stores a local catalog keyed by channel, BVID, and page number;
- supports full, incremental, and repair scans without duplicating catalog items;
- provides separate **Tải toàn bộ kênh** and **Tải video đã chọn** actions;
- lets the user filter and select individual videos or parts to download;
- skips completed files by default and persists download plans across restarts.

Channel requests are deliberately rate limited. Bilibili may temporarily reject automated metadata requests;
when that happens a process-wide, persisted circuit breaker pauses requests for 5, 15, and up to 30 minutes,
shows the remaining cooldown during a channel scan, and resumes from the saved checkpoint after the wait.
The application keeps Bilibili's anonymous public fingerprint session stable in memory instead of rotating it
after every 412/-352 response.
It does not read, request, or persist login cookies. Only public content returned without authentication is supported.

Downloaded channel media is placed under `<selected folder>/<channel name> [UID]`. The local SQLite catalog,
scan checkpoints, and durable plan state live in `%LocalAppData%\BilibiliDownloader\Data\bilibili-downloader.db`.

## Development

Requirements: Windows and the .NET 9 SDK. FFmpeg is discovered automatically and, when absent,
the application downloads a pinned portable build into `%LocalAppData%\BilibiliDownloader\Tools`.

```powershell
dotnet restore BilibiliDownloader.sln
dotnet build BilibiliDownloader.sln -c Release
dotnet test BilibiliDownloader.sln -c Release
```

## Publish Windows x64

```powershell
.\build\publish-win-x64.ps1
```

The self-contained output is written to `artifacts\publish\win-x64`. At runtime the application checks,
in order, the custom Settings path, bundled tools, its managed LocalAppData installation, and the Windows
`PATH`. If no valid executable is found, it downloads the pinned package over HTTPS, verifies SHA-256,
extracts it safely, validates `ffmpeg -version`, and stores the resolved path. A manual path remains
available in Settings.

To bundle FFmpeg instead, place a properly licensed `ffmpeg.exe` and `ffprobe.exe` in
`src\BilibiliDownloader.WinForms\Tools\ffmpeg` before publishing.

Compile `installer\BilibiliDownloader.iss` with Inno Setup after publishing to create the optional per-user installer.
