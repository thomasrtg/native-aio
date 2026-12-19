// Horaires des sous-titres Blu-ray sans lire les images. D'après AIOStreams de
// Viren070, packages/web/src/lib/subtitles/matroska/{file,lines}.ts (AGPL-3.0).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using static NativeAIO.Core.Matroska;

namespace NativeAIO.Core
{
    sealed class PgsIndex
    {
        const uint Info = 0x1549A966, Scale = 0x2AD7B1, Tracks = 0x1654AE6B, Entry = 0xAE,
            Number = 0xD7, Codec = 0x86, Language = 0x22B59C, Name = 0x536E, Forced = 0x55AA,
            Cues = 0x1C53BB6B, Point = 0xBB, Time = 0xB3, Positions = 0xB7, TrackId = 0xF7, Duration = 0xB2;
        const int MaxBytes = 2 * 1024 * 1024, MaxPoints = 8000, MaxTracks = 48;

        sealed class Track
        {
            public string Lang;
            public bool Sdh;
            public List<(int At, int Duration)> Points = new List<(int, int)>();
            public List<Span> Lines;
        }

        bool ready;
        readonly Dictionary<ulong, Track> tracks = new Dictionary<ulong, Track>();
        double scaleMs = 1;

        // Un index complet en une seule fois : le recalage ne recevra pas d'autre
        // lot de répliques pour confirmer un premier essai sur une piste courte.
        public List<Span> Reference(string lang)
        {
            if (!ready) return null;
            Track best = null;
            int rank = int.MaxValue;
            foreach (Track t in tracks.Values)
            {
                if (t.Lines == null) continue;
                int r = (Subtitles.SameLanguage(lang, t.Lang) ? 0 : 2) + (t.Sdh ? 1 : 0);
                if (best == null || r < rank || (r == rank && t.Lines.Count > best.Lines.Count))
                {
                    best = t;
                    rank = r;
                }
            }
            return best?.Lines;
        }

        static IEnumerable<Element> Fields(byte[] data, Element parent)
        {
            int p = parent.Data, end = p + (int)parent.Size;
            while (p < end)
            {
                Element e = Next(data, ref p);
                if (e == null || e.Size > end - e.Data) throw new InvalidDataException();
                yield return e;
                p = e.Data + (int)e.Size;
            }
        }

        static ulong UInt(byte[] data, Element e) =>
            e.Size > 8 ? throw new InvalidDataException() : U(data, e.Data, (int)e.Size);

        // Le numéro de piste MKV n'est ni l'index Jellyfin ni celui du lecteur.
        bool ReadTracks(byte[] data, Element list)
        {
            foreach (Element entry in Fields(data, list))
            {
                if (entry.Id != Entry) continue;
                string codec = null, name = null, lang = null;
                bool forced = false;
                ulong number = 0;
                foreach (Element e in Fields(data, entry))
                {
                    if (e.Id == Number) number = UInt(data, e);
                    if (e.Id == Forced) forced = UInt(data, e) != 0;
                    if (e.Id == Codec) codec = Encoding.ASCII.GetString(data, e.Data, (int)e.Size);
                    if (e.Id == Language) lang = Encoding.ASCII.GetString(data, e.Data, (int)e.Size);
                    if (e.Id == Name) name = Encoding.UTF8.GetString(data, e.Data, (int)e.Size);
                }
                // Garder le recalage existant quand le fichier fournit du texte.
                if (codec == null || !codec.StartsWith("S_", StringComparison.Ordinal)) continue;
                if (codec != "S_HDMV/PGS") return false;
                var kind = Subtitles.KindOf(name, forced, false);
                if (number == 0 || (kind != Subtitles.Kind.Normal && kind != Subtitles.Kind.Sdh)
                    || Regex.IsMatch(name ?? "", @"\bFRC\b", RegexOptions.IgnoreCase)) continue;
                if (tracks.Count >= MaxTracks) return false;
                if (tracks.ContainsKey(number)) return false;
                tracks.Add(number, new Track { Lang = lang, Sdh = kind == Subtitles.Kind.Sdh });
            }
            return tracks.Count > 0;
        }

        static Element NextAt(byte[] data, int pos) => Next(data, ref pos);

        public async Task Read(string url, byte[] head, CancellationToken cancel)
        {
            int p = 0;
            Element ebml = Next(head, ref p);
            if (ebml?.Id != EbmlId || ebml.Data + ebml.Size > head.Length) return;
            p = ebml.Data + (int)ebml.Size;
            Element segment = Next(head, ref p);
            if (segment?.Id != SegmentId) return;
            long at = -1;
            bool haveInfo = false, haveTracks = false;
            while (p < head.Length)
            {
                Element e = Next(head, ref p);
                if (e == null || e.Id == ClusterId) break;
                if (e.Id == Cues) at = e.Start;
                if (e.Data + e.Size > head.Length) break;
                p = e.Data + (int)e.Size;
                if (e.Id == SeekHeadId && at < 0) at = SeekTo(head, e.Data, p, segment.Data, Cues);
                if (e.Id == Info)
                {
                    haveInfo = true;
                    foreach (Element field in Fields(head, e))
                        if (field.Id == Scale) scaleMs = UInt(head, field) / 1000000.0;
                }
                if (e.Id == Tracks) haveTracks = ReadTracks(head, e);
            }
            if (!haveInfo || !haveTracks || at < segment.Data || at > long.MaxValue - MaxBytes || scaleMs <= 0) return;
            // Une seule plage supplémentaire, dans le budget de lecture des chapitres.
            bool complete;
            if (at < head.Length && NextAt(head, (int)at) is Element cues && cues.Id == Cues && cues.Data + cues.Size <= head.Length)
            {
                using var buffer = new MemoryStream(head, (int)at, head.Length - (int)at, false);
                complete = await ReadCues(buffer, cancel);
            }
            else complete = await ReadRange(url, at, MaxBytes, cancel, s => ReadCues(s, cancel));
            if (!complete) return;
            var candidates = new List<Track>();
            foreach (Track t in tracks.Values)
            {
                cancel.ThrowIfCancellationRequested();
                var lines = Lines(t.Points);
                t.Points = null;
                if (lines.Count >= SubtitleSync.SureLines && lines[lines.Count - 1].End - lines[0].Start >= SubtitleSync.MinSpanMs)
                {
                    t.Lines = lines;
                    candidates.Add(t);
                }
            }
            if (candidates.Count >= 3) CheckAgreement(candidates, cancel);
            ready = !cancel.IsCancellationRequested;
        }

        // Comme backing (subtitles/auto-sync.ts) : deux traductions aux mêmes
        // horaires ne se confirment pas mutuellement. Si deux sources indépendantes
        // s'accordent, écarter celles qui ne s'accordent avec aucune autre.
        static bool Shared(List<Span> a, List<Span> b)
        {
            int from = 0, same = 0;
            foreach (Span line in a)
            {
                while (from < b.Count && b[from].Start < line.Start - 80) from++;
                for (int j = from; j < b.Count && b[j].Start <= line.Start + 80; j++)
                    if (Math.Abs(b[j].End - line.End) <= 80) { same++; break; }
            }
            return same >= a.Count * 0.85;
        }

        static void CheckAgreement(List<Track> candidates, CancellationToken cancel)
        {
            var groups = new List<List<Track>>();
            foreach (Track t in candidates)
            {
                var group = groups.Find(g => Shared(t.Lines, g[0].Lines) && Shared(g[0].Lines, t.Lines));
                if (group == null) groups.Add(new List<Track> { t });
                else group.Add(t);
            }
            if (groups.Count < 3) return;
            var a = new Align.Curve(10000);
            var b = new Align.Curve(10000);
            var agreed = new bool[groups.Count];
            bool any = false;
            for (int i = 0; i < groups.Count; i++)
            {
                for (int j = i + 1; j < groups.Count; j++)
                {
                    if (agreed[i] && agreed[j]) continue;
                    cancel.ThrowIfCancellationRequested();
                    Alignment match = Align.Run(groups[i][0].Lines, groups[j][0].Lines, a, b);
                    if (match?.Confident != true || match.Ratio != 1 || Math.Abs(match.Delay) > 400) continue;
                    any = agreed[i] = agreed[j] = true;
                }
            }
            if (any)
                for (int i = 0; i < groups.Count; i++)
                    if (!agreed[i]) foreach (Track t in groups[i]) t.Lines = null;
        }

        // Les index des remux dépassent souvent 64 Ko. Ne garder que le début du
        // prochain CuePoint d'un tampon au suivant, sans allouer un tableau de 2 Mo.
        async Task<bool> ReadCues(Stream input, CancellationToken cancel)
        {
            byte[] buf = new byte[65536];
            int n = 0, left = MaxBytes;
            bool header = true;
            while (left > 0)
            {
                cancel.ThrowIfCancellationRequested();
                int got = await input.ReadAsync(buf, n, Math.Min(buf.Length - n, left - n), cancel);
                if (got == 0) return false;
                n += got;
                int p = 0;
                while (p < n)
                {
                    int start = p;
                    Element e = Next(buf, ref p);
                    if (e == null || e.Data > n || (!header && e.Data + e.Size > n)) { p = start; break; }
                    if (header)
                    {
                        if (e.Id != Cues || e.Data + e.Size > MaxBytes) return false;
                        left = e.Data + (int)e.Size;
                        n = Math.Min(n, left);
                        header = false;
                    }
                    else
                    {
                        if (e.Id == Point) ReadPoint(buf, e);
                        p = e.Data + (int)e.Size;
                    }
                }
                if (p == 0 && n == buf.Length) return false;
                left -= p;
                n -= p;
                if (n > 0) Buffer.BlockCopy(buf, p, buf, 0, n);
            }
            return !header;
        }

        void ReadPoint(byte[] data, Element point)
        {
            double at = -1;
            foreach (Element e in Fields(data, point))
                if (e.Id == Time) at = UInt(data, e) * scaleMs;
            if (at < 0 || at > int.MaxValue) return;
            foreach (Element pos in Fields(data, point))
            {
                if (pos.Id != Positions) continue;
                ulong id = 0;
                double duration = -1;
                foreach (Element e in Fields(data, pos))
                {
                    if (e.Id == TrackId) id = UInt(data, e);
                    if (e.Id == Duration) duration = UInt(data, e) * scaleMs;
                }
                if (!tracks.TryGetValue(id, out Track t) || duration > int.MaxValue - at) continue;
                if (t.Points.Count >= MaxPoints) throw new InvalidDataException();
                t.Points.Add(((int)Math.Round(at), (int)Math.Round(duration)));
            }
        }

        // PGS : une entrée affiche une image, une autre l'efface. Certains fichiers
        // donnent aux effacements une durée d'une seule image. Sinon on choisit,
        // comme pgsLines, la suite d'affichages / effacements la moins improbable.
        internal static List<Span> Lines(List<(int At, int Duration)> points)
        {
            var lines = new List<Span>();
            points.Sort((x, y) => x.At != y.At ? x.At.CompareTo(y.At) : y.Duration.CompareTo(x.Duration));
            int n = 0, clears = 0;
            for (int i = 0; i < points.Count; i++)
            {
                var point = points[i];
                if (n > 0 && point.At == points[n - 1].At) continue;
                points[n++] = point;
                if (point.Duration >= 0 && point.Duration <= 100) clears++;
            }
            if (n < 2) return lines;
            if (clears * 10 >= n * 3)
            {
                for (int i = 0; i < n; i++)
                    if (points[i].Duration > 100)
                        lines.Add(new Span(points[i].At, points[i].At + points[i].Duration));
                return lines;
            }

            var afterShow = new bool[n];
            var beforeClear = new bool[n];
            int show = 0, clear = 3;
            for (int i = 0; i < n; i++)
            {
                if (i > 0)
                {
                    afterShow[i] = show + 1 < clear;
                    beforeClear[i] = show <= clear + 3;
                    (show, clear) = (Math.Min(show + 1, clear), Math.Min(show, clear + 3));
                }
                int gap = i + 1 == n ? 0 : points[i + 1].At - points[i].At;
                if (i + 1 < n && (gap < 250 || gap > 12000)) show += 4;
            }
            bool visible = show < clear;
            for (int i = n - 1; i >= 0; i--)
            {
                if (visible && i + 1 < n) lines.Add(new Span(points[i].At, points[i + 1].At));
                visible = visible ? afterShow[i] : beforeClear[i];
            }
            lines.Reverse();
            return lines;
        }
    }
}
