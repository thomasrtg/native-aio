# Version picker checks and desktop previews

The app reads the active account's saved `versionFilters` from the web app. Configure filters there, sign in with the same account on the TV and open **Choose a version**. With no filters the list keeps its original layout.

From the repository root with .NET 8 and the [Tizen workload](https://github.com/Samsung/Tizen.NET/wiki/Installing-Tizen-.NET-Workload) installed, run

```sh
dotnet build src/NativeAIO/NativeAIO.csproj -c Release
cd tools/quick-filters
dotnet run -c Release -- --preview
node render.mjs
```

The check uses the release's playback DTOs, links the production matcher and JSON reader, and supplies mock packs without network requests. Omit `--preview` to run just the checks. Rendering requires Node.js and Chrome or Chromium. Set `CHROME` to the browser executable if needed.

The PNGs in `bin/` show the previous picker, All selected, and 4K selected. These are **desktop layout previews** using synthetic versions, the repository's existing title screenshot and native icons. The HTML approximates the 1920 × 1080 layout, fonts and banner. Counts and filtered rows come from the C# matcher. The previews do not exercise Tizen NUI.

## TV checks still needed

- Try a title with several versions and an add-on notice. From the first version press Up. Left and Right should select immediately, skip empty filters and reveal pills past the edge. All should restore the notice and original order.
- Press Down or OK to return to the results, then OK to play. Check the resume toggle, refresh, automatic fallback and Back. Try a refresh that removes all matches for the selected filter.
- Reopen Versions during playback. Check the current version marker and switching streams in the narrower drawer.
- Check focus rings, long translated labels, scrolling and responsiveness on Tizen 6.5 with a linked pack. Confirm closing a list during a pack request leaves the next list unaffected.
