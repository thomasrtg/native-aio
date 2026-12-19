# Checking subtitle sync on Blu-ray MKVs

Run the offline checks from the repository root with .NET 8.

```sh
dotnet run -c Release --project tools/subtitle-sync/Check.csproj
```

The test builds a synthetic Matroska header, chapters and cue index in memory. An HTTP test handler serves partial reads, including an index beyond 4 GiB. It checks both kinds of PGS clear events, timing offsets in both directions, a synchronized control, independent tracks, malformed data and files with embedded text.

## How it works

The Tizen player supplies no dialogue text for picture subtitles. For a finite MKV with subtitles enabled and only PGS tracks, the app checks the same header it already reads for chapters. It can fetch the cue index once, before opening the player, within the existing three-second limit. The supported index size is at most 2 MiB. No picture decoding or OCR is needed.

[Matroska cue positions](https://www.matroska.org/technical/elements.html#CueTrackPositions) use track numbers and segment ticks. The implementation follows Viren070’s [cue reader](https://github.com/Viren070/AIOStreams/blob/da4347984501f7f32ce40e8e7ebaef008dcb1c54/packages/web/src/lib/subtitles/matroska/file.ts#L270-L317), [PGS display and clear logic](https://github.com/Viren070/AIOStreams/blob/da4347984501f7f32ce40e8e7ebaef008dcb1c54/packages/web/src/lib/subtitles/matroska/lines.ts#L41-L86) and [reference selection](https://github.com/Viren070/AIOStreams/blob/da4347984501f7f32ce40e8e7ebaef008dcb1c54/packages/web/src/lib/subtitles/auto-sync.ts#L90-L134). Tracks with nearly identical timing count as one source. The existing Native AIO aligner makes one attempt near the playback position, so it needs at least 60 lines spanning a minute. Text tracks keep their existing matching path.

A missing or unusable index, an uncertain alignment or a manual adjustment leaves the existing delay alone. This matches dialogue timings across tracks. It cannot detect a common offset shared by every track and the source audio.

## TV check

Use a synthetic MKV with indexed PGS show and clear events and a visible marker at each cue start. Offer three external WebVTT tracks with the same cue pattern, one aligned and two shifted by ±2 seconds. With automatic sync enabled, compare each line with the marker, switch tracks and return to the first. Check that the selected track keeps a manual override after switching away and back. Verify that chapters still work and that a file without an index remains playable.
