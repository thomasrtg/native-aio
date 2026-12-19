using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace NativeAIO.Core
{
    // Champs, expressions et packs des versions.
    static class VersionRules
    {
        static readonly string[] Fields = {
            "name", "description", "filename", "folderName", "resolution", "quality", "encode",
            "visualTags", "audioTags", "audioChannels", "languages", "editions", "releaseGroup",
            "indexer", "addon", "service", "seMatched", "rseMatched", "regexMatched",
            "rankedRegexMatched", "seadex"
        };

        // Même ordre que Fields pour les expressions qui chevauchent plusieurs champs.
        public static string[][] Text(Source source)
        {
            var a = source.Aio;
            object[] values = {
                string.IsNullOrEmpty(a?.Name) ? source.Name : a.Name, a?.Description,
                a?.Filename, a?.FolderName, a?.Resolution, a?.Quality, a?.Encode,
                a?.VisualTags, a?.AudioTags, a?.AudioChannels, a?.Languages, a?.Editions,
                a?.ReleaseGroup, a?.Indexer, a?.Addon, a?.Service, a?.SeMatched, a?.RseMatched,
                a?.RegexMatched, a?.RankedRegexMatched,
                string.IsNullOrEmpty(a?.Seadex) ? null : a.Seadex == "best" ? "SeaDex Best" : "SeaDex"
            };
            return values.Select(v => v == null ? Array.Empty<string>() :
                (v as string[] ?? new[] { (string)v }).Where(s => s != null)
                .SelectMany(s => s.Split('\n')).Select(s => s.Trim()).Where(s => s.Length > 0).ToArray()).ToArray();
        }

        public static int[] Scope(Map entry)
        {
            var fields = Get(entry, "fields") as List<object>;
            return fields != null && fields.Count > 0
                ? fields.OfType<string>().Select(f => Array.IndexOf(Fields, f)).Where(i => i >= 0).ToArray()
                : Enumerable.Range(0, Fields.Length).ToArray();
        }

        public static Func<string[], bool> Pattern(string body, string flags = "")
        {
            for (Match m; (m = Regex.Match(body, @"^\(\?([a-zA-Z]+)\)")).Success; )
            {
                flags += m.Groups[1].Value.ToLowerInvariant();
                body = body.Substring(m.Length);
            }
            var options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
            if (flags.Contains("m")) options |= RegexOptions.Multiline;
            if (flags.Contains("s")) options |= RegexOptions.Singleline;
            var regex = new Regex(body, options, TimeSpan.FromMilliseconds(50));
            bool anchored = body.Contains("^") || body.Contains("$");
            return lines => regex.IsMatch(string.Join(" ", lines)) || (anchored && lines.Any(line => regex.IsMatch(line)));
        }

        public static object Get(Map map, string key) =>
            map != null && map.TryGetValue(key, out object v) ? v : null;

        public static Uri Link(string value) =>
            Uri.TryCreate(value, UriKind.Absolute, out Uri url) && url.UserInfo.Length == 0 &&
                (url.Scheme == "http" || url.Scheme == "https") ? url : null;

        public static async Task<object[]> Packs(Map settings, Func<Uri, Task<object>> fetch)
        {
            if (!(Get(settings, "links") is List<object> links)) return Array.Empty<object>();
            var requests = links.OfType<string>().Select(Link).Where(u => u != null).Select(fetch);
            return await Task.WhenAll(requests).ConfigureAwait(false);
        }

        // Les packs liés sont publics. Client distinct, sans jeton Jellyfin ni cookies.
        static readonly HttpClient client = new HttpClient(new HttpClientHandler { UseCookies = false })
        {
            Timeout = TimeSpan.FromSeconds(5), MaxResponseContentBufferSize = 1024 * 1024
        };

        // Comme le web, réutilise un pack pendant six heures, sans le persister sur la TV.
        static readonly Dictionary<Uri, (DateTime expires, object data)> cache =
            new Dictionary<Uri, (DateTime, object)>();

        public static async Task<object> Fetch(Uri url)
        {
            lock (cache)
                if (cache.TryGetValue(url, out var saved) && saved.expires > DateTime.UtcNow) return saved.data;
            try
            {
                using (var response = await client.GetAsync(url).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode) return null;
                    object data = JsonTree.Parse(await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false));
                    lock (cache)
                    {
                        if (cache.Count >= 16) cache.Clear();
                        cache[url] = (DateTime.UtcNow.AddHours(6), data);
                    }
                    return data;
                }
            }
            catch (Exception) { return null; } // Un pack indisponible ne doit pas masquer les autres.
        }
    }
}
