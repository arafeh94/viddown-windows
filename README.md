# VidDown for Windows

Paste the link of a video from YouTube, TikTok or Instagram, choose the size, and it is saved on your PC, as a video or only its sound.
Signed in with [My Apps](https://github.com/arafeh94/myapps), the same list is on your other devices, and each video can be downloaded there for 7 days.

C# 5, WPF and .NET Framework 4.8, built with the compiler that comes with Windows: `powershell -ExecutionPolicy Bypass -File build.ps1` makes `dist\VidDown`, the finished app.
yt-dlp, FFmpeg and QuickJS do the work. `engine.json` says which versions, from where, and their checksums; `COMPONENTS.txt` their licences.
To raise one, change its version, address and SHA-256 there (compare the sum with the one the project publishes) and its line in `COMPONENTS.txt`.

- Tests: `python test/run.py`, with real downloads `python test/run.py --real <link> ...`. Windows open on a desktop of their own.
- Tests of the shared list: `python test/run.py --share <folder of the My Apps project>`, with its real server on this PC and a pretend phone.
- `src/MyAppsCloud.cs` is the [My Apps SDK](https://github.com/arafeh94/myapps-sdk), one file, unchanged. `src/Sharing.cs` is what VidDown does with it.
- Data: `%LOCALAPPDATA%\VidDown` (list, settings, a newer yt-dlp). Videos: `Videos\VidDown`, or the folder chosen in Settings.
- `src/Links.cs`, `Media.cs` and `Problem.cs` follow the same rules as VidDown for Android and have the same test cases.

Only for videos you may save. No way around paid or copy-protected content. GPL 3, see `LICENSE`.
