using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace NativeAIO.Core
{
    // Équivalent de packages/web/src/lib/versions.ts. Un filtre garde les sources d'origine,
    // dans l'ordre du serveur. Aucun calcul ni appel réseau sur les touches de la télécommande.
    sealed class VersionFilter
    {
        public readonly string Name;
        public readonly Source[] Matches;

        VersionFilter(string name, Source[] matches) { Name = name; Matches = matches; }

        // 0 = Tout. Les pastilles vides restent visibles mais ne prennent pas le focus.
        public static int Next(List<VersionFilter> filters, int selected, int step)
        {
            for (int i = selected + step; i >= 0 && i <= filters.Count; i += step)
                if (i == 0 || filters[i - 1].Matches.Length > 0) return i;
            return selected;
        }

        static readonly string[] Fields = {
            "name", "description", "filename", "folderName", "resolution", "quality", "encode",
            "visualTags", "audioTags", "audioChannels", "languages", "editions", "releaseGroup",
            "indexer", "addon", "service", "seMatched", "rseMatched", "regexMatched",
            "rankedRegexMatched", "seadex"
        };

        // Même ordre que Fields pour les expressions qui chevauchent plusieurs champs.
        static string[][] Text(Source source)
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

        static Func<string[], bool> Compile(string query)
        {
            var pattern = Regex.Match(query, @"^/(.+)/([a-z]*)$", RegexOptions.Singleline);
            if (!pattern.Success)
            {
                string[] words = Regex.Split(query, @"\s+");
                return lines => {
                    string text = string.Join(" ", lines);
                    return words.All(w => text.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
                };
            }
            string body = pattern.Groups[1].Value, flags = pattern.Groups[2].Value;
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

        static object Get(Map map, string key) =>
            map != null && map.TryGetValue(key, out object v) ? v : null;

        static IEnumerable<Map> Entries(object data)
        {
            var list = data as List<object> ?? Get(data as Map, "quickFilters") as List<object>;
            return (list ?? new List<object> { data }).OfType<Map>();
        }

        public static async Task<List<VersionFilter>> Read(string raw, Source[] sources, Func<Uri, Task<object>> fetch)
        {
            var result = new List<VersionFilter>();
            if (string.IsNullOrEmpty(raw)) return result;
            object saved;
            try { saved = JsonTree.Parse(raw); }
            catch (FormatException) { return result; }
            var own = saved as List<object> ?? Get(saved as Map, "filters") as List<object>;
            var entries = Entries(own).ToList();
            var links = Get(saved as Map, "links") as List<object>;
            if (links != null)
            {
                var requests = new List<Task<object>>();
                foreach (string link in links.OfType<string>())
                    if (Uri.TryCreate(link, UriKind.Absolute, out Uri url) &&
                        (url.Scheme == "http" || url.Scheme == "https") && url.UserInfo.Length == 0)
                        requests.Add(fetch(url));
                foreach (var pack in await Task.WhenAll(requests).ConfigureAwait(false))
                    entries.AddRange(Entries(pack));
            }

            var playable = sources.Where(s => s.Type != "Placeholder").ToArray();
            if (entries.Count == 0 || playable.Length == 0) return result;
            var texts = playable.Select(Text).ToArray();
            foreach (var entry in entries)
            {
                string name = (Get(entry, "name") as string)?.Trim();
                string query = (Get(entry, "query") as string)?.Trim();
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(query)) continue;
                var fields = Get(entry, "fields") as List<object>;
                int[] indexes = fields != null && fields.Count > 0
                    ? fields.OfType<string>().Select(f => Array.IndexOf(Fields, f)).Where(i => i >= 0).ToArray()
                    : Enumerable.Range(0, Fields.Length).ToArray();
                if (indexes.Length == 0) continue;
                Source[] matches;
                try
                {
                    var test = Compile(query);
                    matches = playable.Where((s, i) => test(indexes.SelectMany(k => texts[i][k]).ToArray())).ToArray();
                }
                catch (ArgumentException) { matches = Array.Empty<Source>(); }
                catch (RegexMatchTimeoutException) { matches = Array.Empty<Source>(); }
                result.Add(new VersionFilter(name, matches));
            }
            return result;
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
