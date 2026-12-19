using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Map = System.Collections.Generic.Dictionary<string, object>;
using static NativeAIO.Core.VersionRules;

namespace NativeAIO.Core
{
    // Même format que packages/web/src/lib/badges.ts. Calcul hors du fil de la TV,
    // une fois par recherche, sur les sources d'origine, avant tout filtrage.
    sealed class VersionBadge
    {
        public string Label, Group, Image;
        public uint? Foreground, Background, Border; // RRGGBBAA
        int[] fields;
        Func<string[], bool> matches;

        static string Value(Map map, string key) => (Get(map, key) as string)?.Trim();

        // Le profil l'emporte sur le réglage de tout le monde. « ~ » impose la
        // valeur d'origine de l'application (aucun badge), même si un pack est partagé.
        public static string Setting(string own, string shared)
        {
            string raw = string.IsNullOrEmpty(own) ? shared : own;
            return raw == "~" ? null : raw;
        }

        internal static uint? Rgba(string value, bool fusion = false)
        {
            if (string.IsNullOrEmpty(value)) return null;
            if (value.Equals("transparent", StringComparison.OrdinalIgnoreCase)) return 0;
            if (value[0] == '#')
            {
                string hex = value.Substring(1);
                if (hex.Length == 3 || hex.Length == 4) hex = string.Concat(hex.Select(c => new string(c, 2)));
                if (hex.Length != 6 && hex.Length != 8) return null;
                if (hex.Length == 6) hex += "ff";
                else if (fusion && value.Length == 9) hex = hex.Substring(2) + hex.Substring(0, 2);
                if (uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint rgba)) return rgba;
                return null;
            }
            if (!Regex.IsMatch(value, @"^rgba?\([\d\s.,%/]+\)$", RegexOptions.IgnoreCase)) return null;
            var parts = value.Substring(value.IndexOf('(') + 1).TrimEnd(')').Split(
                new[] { ',', ' ', '/', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3 || parts.Length > 4) return null;
            uint result = 0;
            for (int i = 0; i < 4; i++)
            {
                string part = i < parts.Length ? parts[i] : "1";
                if (!double.TryParse(part.TrimEnd('%'), NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out double n)) return null;
                double max = part.EndsWith("%") ? 100 : i == 3 ? 1 : 255;
                result = (result << 8) | (uint)Math.Round(Math.Min(1, n / max) * 255);
            }
            return result;
        }

        static VersionBadge Rule(Map m, bool fusion)
        {
            if (fusion && Get(m, "isEnabled") is false) return null;
            string label = Value(m, fusion ? "name" : "label");
            string pattern = Value(m, fusion ? "pattern" : "match");
            if (string.IsNullOrEmpty(label) || string.IsNullOrEmpty(pattern)) return null;
            int[] fields = Scope(fusion ? null : m);
            if (fields.Length == 0) return null;
            Func<string[],bool> test;
            try { test = Pattern(pattern); }
            catch (ArgumentException) { return null; }
            bool filled = !fusion || Value(m, "tagStyle")?.StartsWith("filled", StringComparison.OrdinalIgnoreCase) == true;
            return new VersionBadge {
                Label = label, Group = fusion ? null : Value(m, "group"),
                Image = Link(Value(m, fusion ? "imageURL" : "image"))?.AbsoluteUri,
                Foreground = Rgba(Value(m, fusion ? "textColor" : "color"), fusion),
                Background = filled ? Rgba(Value(m, fusion ? "tagColor" : "background"), fusion) : null,
                Border = Rgba(Value(m, fusion ? "borderColor" : "border"), fusion),
                fields = fields, matches = test
            };
        }

        // Un pack lié peut contenir des règles AIOStreams, Fusion ou l'import actif de Nuvio.
        static IEnumerable<VersionBadge> Pack(object data)
        {
            if (data is List<object> array) return array.SelectMany(Pack);
            if (!(data is Map map)) return Array.Empty<VersionBadge>();
            if (Get(map, "badges") is List<object> own) return own.OfType<Map>().Select(m => Rule(m, false));
            object filters = Get(map, "filters");
            if (!(filters is List<object>))
            {
                var rules = Get(Get(map, "settings") as Map ?? map, "streamBadgeRules") as Map;
                if (Get(rules ?? map, "imports") is List<object> imports)
                {
                    var entries = imports.OfType<Map>();
                    var active = entries.FirstOrDefault(e => !(Get(e, "isActive") is false)) ?? entries.FirstOrDefault();
                    filters = Get(active, "filters");
                }
            }
            if (filters is List<object> list) return list.OfType<Map>().Select(m => Rule(m, true));
            return new[] { Rule(map, false) ?? Rule(map, true) };
        }

        public static async Task<Dictionary<Source,List<VersionBadge>>> Read(string raw, Source[] sources, Func<Uri, Task<object>> fetch)
        {
            var result = new Dictionary<Source,List<VersionBadge>>();
            if (string.IsNullOrEmpty(raw)) return result;
            Map saved;
            try { saved = JsonTree.Parse(raw) as Map; }
            catch (FormatException) { return result; }
            if (saved == null) return result;
            var rules = new List<VersionBadge>();
            if (Get(saved, "badges") is List<object> local)
                rules.AddRange(local.OfType<Map>().Select(m => Rule(m, false)));
            foreach (object data in await Packs(saved, fetch).ConfigureAwait(false))
                rules.AddRange(Pack(data));
            rules.RemoveAll(rule => rule == null);
            if (rules.Count == 0) return result;
            foreach (Source source in sources)
            {
                if (source.Type == "Placeholder") continue;
                var text = Text(source);
                var shown = new List<VersionBadge>();
                var seen = new HashSet<string>();
                var groups = new HashSet<string>();
                foreach (var rule in rules)
                {
                    bool grouped = !string.IsNullOrEmpty(rule.Group);
                    string label = rule.Label.ToLowerInvariant();
                    if (rule.matches == null || (grouped && groups.Contains(rule.Group)) ||
                        seen.Contains(label) || (rule.Image != null && seen.Contains(rule.Image))) continue;
                    try
                    {
                        if (!rule.matches(rule.fields.SelectMany(i => text[i]).ToArray())) continue;
                    }
                    catch (RegexMatchTimeoutException) { rule.matches = null; continue; }
                    seen.Add(label);
                    if (rule.Image != null) seen.Add(rule.Image);
                    if (grouped) groups.Add(rule.Group);
                    shown.Add(rule);
                }
                if (shown.Count > 0) result[source] = shown;
            }
            return result;
        }
    }
}
