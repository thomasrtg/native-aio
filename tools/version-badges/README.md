# Version badge checks

Configure [version badges](https://aiostreams.org/reference/version-badges/) in the AIOStreams web app. The TV reads `versionBadges` for the signed-in profile. When the profile leaves it unset, the TV reads the Everyone value if the server advertises that profile. An explicit `~` selects the app default of no badges. Rules and artwork stay user-configurable.

Run the following commands at the repository root with .NET 8 and the Tizen workload.

```sh
dotnet build src/NativeAIO/NativeAIO.csproj -c Release -p:Probe=false
dotnet run -c Release --project tools/version-badges/Check.csproj
```

The checks use the release's playback models, the production matcher and local examples of linked packs. No network or TV is required to run the matcher.

## On TV

1. Use a short formatter that omits resolution. Add a badge with the pattern `^2160p$` scoped to `resolution`. Check that a matching version shows it even when the displayed text omits that value.
2. Put two matching rules in the same group. Only the first should appear. Give a rule an unreachable image URL and check that its label remains visible.
3. Open a long list, scroll, refresh and close it while artwork loads. Focus, notices and server order should be preserved. In the playback drawer, check the current version marker and change versions.
4. Compare a profile that inherits Everyone with one that sets its own rules and one that resets to the app default. Returning to the original profile should restore its badges.
