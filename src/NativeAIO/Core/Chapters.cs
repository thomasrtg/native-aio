// Chapitres d'un fichier MKV, lus par l'application dans l'en-tête du fichier (le lecteur de
// la TV ne les donne pas, le serveur non plus), puis reconnus comme intro, récap, générique ou
// aperçu, avec les règles de la version web (lib/playback/chapters.ts) : noms des chapitres,
// sinon durée des chapitres seulement numérotés (génériques d'anime).
using System;
using System.Collections.Generic;
using static NativeAIO.Core.Matroska;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace NativeAIO.Core
{
    class Chapter
    {
        public string Title;
        public int StartMs;
    }

    // Moment à passer, comme un segment du serveur.
    class Skippable
    {
        public string Type;
        public int Start, End;
    }

    static class Chapters
    {
        // ---- Lecture ----

        // Chapitres du fichier (vide si ce n'est pas un MKV ou s'il n'en a pas). Pour les chapitres, deux lectures
        // de 64 Ko au plus : le début du fichier, puis l'endroit indiqué par l'index (SeekHead)
        // si les chapitres n'y sont pas. Lu avant d'ouvrir le lecteur, pour ne jamais avoir deux
        // connexions au même lien. L'adresse contient des clés : jamais dans un message.
        public static async Task<List<Chapter>> Read(string url, CancellationToken cancel, PgsIndex pictures = null)
        {
            byte[] head = await Range(url, 0, cancel);
            List<Chapter> chapters = await ReadChapters(url, head, cancel);
            // Même en-tête et même délai maximal. L’index facultatif ne doit jamais
            // faire perdre les chapitres ni ouvrir une connexion pendant la lecture.
            if (pictures != null && !cancel.IsCancellationRequested)
            {
                try { await pictures.Read(url, head, cancel); }
                catch (OperationCanceledException) { }
                catch (System.Net.Http.HttpRequestException) { }
                catch (System.IO.IOException) { }
                catch (System.IO.InvalidDataException) { }
            }
            return chapters;
        }

        static async Task<List<Chapter>> ReadChapters(string url, byte[] head, CancellationToken cancel)
        {
            if (head.Length < 4 || U(head, 0, 4) != EbmlId) return new List<Chapter>();
            int p = 0;
            Element ebml = Next(head, ref p);
            if (ebml == null) return new List<Chapter>();
            p = ebml.Data + (int)ebml.Size;
            Element seg = Next(head, ref p);
            if (seg == null || seg.Id != SegmentId) return new List<Chapter>();
            long segStart = seg.Data;
            long chaptersAt = -1;
            p = seg.Data;
            while (p < head.Length)
            {
                Element e = Next(head, ref p);
                if (e == null || e.Id == ClusterId) break;
                long end = e.Data + e.Size;
                if (e.Id == ChaptersId && end <= head.Length) return Parse(head, e.Data, (int)end);
                if (e.Id == ChaptersId) { chaptersAt = e.Start; break; }
                if (e.Id == SeekHeadId && end <= head.Length) chaptersAt = SeekTo(head, e.Data, (int)end, segStart, ChaptersId);
                if (e.Unknown) break;
                p = (int)Math.Min(end, int.MaxValue);
            }
            if (chaptersAt < 0) return new List<Chapter>();
            byte[] more = await Range(url, chaptersAt, cancel);
            int q = 0;
            Element c = Next(more, ref q);
            if (c == null || c.Id != ChaptersId) return new List<Chapter>();
            return Parse(more, c.Data, (int)Math.Min(more.Length, c.Data + c.Size));
        }

        // Première édition : chapitres dans l'ordre, sans les chapitres cachés ni les sous-chapitres.
        static List<Chapter> Parse(byte[] d, int p, int end)
        {
            var list = new List<Chapter>();
            while (p < end)
            {
                Element ed = Next(d, ref p);
                if (ed == null) break;
                int edEnd = (int)Math.Min(end, ed.Data + ed.Size);
                if (ed.Id == EditionId)
                {
                    int q = ed.Data;
                    while (q < edEnd)
                    {
                        Element atom = Next(d, ref q);
                        if (atom == null) break;
                        int aEnd = (int)Math.Min(edEnd, atom.Data + atom.Size);
                        if (atom.Id == AtomId) { Chapter c = Atom(d, atom.Data, aEnd); if (c != null) list.Add(c); }
                        q = aEnd;
                    }
                    break;
                }
                p = edEnd;
            }
            list.Sort((a, b) => a.StartMs.CompareTo(b.StartMs));
            return list;
        }

        static Chapter Atom(byte[] d, int p, int end)
        {
            long startNs = -1;
            bool hidden = false;
            string title = null;
            while (p < end)
            {
                Element e = Next(d, ref p);
                if (e == null) break;
                int eEnd = (int)Math.Min(end, e.Data + e.Size);
                if (e.Id == StartId) startNs = (long)U(d, e.Data, (int)Math.Min(8, e.Size));
                else if (e.Id == HiddenId) hidden = U(d, e.Data, (int)Math.Min(8, e.Size)) != 0;
                else if (e.Id == DisplayId && title == null)
                {
                    int q = e.Data;
                    while (q < eEnd)
                    {
                        Element s = Next(d, ref q);
                        if (s == null) break;
                        if (s.Id == StringId) { title = Encoding.UTF8.GetString(d, s.Data, (int)Math.Max(0, Math.Min(s.Size, eEnd - s.Data))); break; }
                        q = (int)Math.Min(eEnd, s.Data + s.Size);
                    }
                }
                p = eEnd;
            }
            if (startNs < 0 || hidden) return null;
            return new Chapter { Title = (title ?? "").Trim(), StartMs = (int)Math.Min(int.MaxValue, startNs / 1000000) };
        }

        // ---- Reconnaissance (lib/playback/chapters.ts du web) ----

        // Un titre entier, ou les mots avant sa première ponctuation, en minuscules et sans
        // chiffres : « OP 2 » et « OP - Song » comptent, « The Opening of the Gates » non.
        static readonly (string, Regex)[] Kinds =
        {
            ("Intro", new Regex("^(op|opening|opening (credits?|song|theme)|open credits?|title sequence|main titles?)$")),
            ("Outro", new Regex("^(ed|ending|ending (credits|song|theme)|end credits|credits|closing credits|outro)$")),
            ("Recap", new Regex("^(recap|previously|previously on)$")),
            ("Preview", new Regex("^(preview|next episode preview|next episode|next time)$")),
        };
        // Nomme parfois la scène d'avant le générique : compte seulement si rien ne nomme le générique.
        static readonly Regex LooseIntro = new Regex("^(intro|introduction)$");
        static readonly Regex Untitled = new Regex("^(chapter)?$");
        static readonly Regex NotLetters = new Regex("[^a-z]+");
        static readonly Regex Lead = new Regex("[^a-zA-Z0-9 '’]");
        // Chapitres posés en repères (« Preview Start » / « Preview End », « openCreditStart » /
        // « openCreditEnd ») : le repère de début porte le moment, celui de fin rien.
        static readonly Regex CamelGap = new Regex("([a-z])([A-Z])");
        static readonly Regex MarkerStart = new Regex(" (start|starts|begin|begins)$");
        static readonly Regex MarkerEnd = new Regex(" (end|ends|stop)$");
        const int SongMin = 85000, SongMax = 110000, NamedMax = 180000;

        static string Plain(string title) => NotLetters.Replace(CamelGap.Replace(title, "$1 $2").ToLowerInvariant(), " ").Trim();

        static string Bare(string title) => MarkerStart.Replace(Plain(title), "");

        static bool Names(string title, Regex pattern)
        {
            string lead = Lead.Split(title)[0];
            return pattern.IsMatch(Bare(title)) || pattern.IsMatch(Bare(lead));
        }

        static string KindOf(string title)
        {
            if (MarkerEnd.IsMatch(Plain(title))) return null;
            foreach (var (kind, pattern) in Kinds) if (Names(title, pattern)) return kind;
            return null;
        }

        // Chapitres nommés : un chapitre dure jusqu'au suivant ; au-delà de 3 min il contient aussi
        // l'épisode (sauf un générique de fin, long sur les films).
        public static List<Skippable> Named(List<Chapter> chapters, int durationMs)
        {
            var list = new List<Skippable>();
            bool hasOpening = false;
            foreach (Chapter c in chapters) if (KindOf(c.Title) == "Intro") hasOpening = true;
            for (int i = 0; i < chapters.Count; i++)
            {
                Chapter c = chapters[i];
                string type = KindOf(c.Title) ?? (!hasOpening && Names(c.Title, LooseIntro) ? "Intro" : null);
                int end = i + 1 < chapters.Count ? chapters[i + 1].StartMs : durationMs;
                if (type == null || end <= c.StartMs) continue;
                if (type != "Outro" && end - c.StartMs > NamedMax) continue;
                // Un « aperçu » dans le premier tiers est le rappel des épisodes précédents.
                if (type == "Preview" && end <= durationMs / 3) type = "Recap";
                list.Add(new Skippable { Type = type, Start = c.StartMs, End = end });
            }
            return list;
        }

        // Chapitres seulement numérotés : un chapitre de 1 min 25 à 1 min 50 est le générique
        // d'ouverture dans le premier tiers, celui de fin dans le dernier.
        public static List<Skippable> Guessed(List<Chapter> chapters, int durationMs)
        {
            var list = new List<Skippable>();
            if (durationMs <= 0) return list;
            foreach (Chapter c in chapters) if (!Untitled.IsMatch(Plain(c.Title))) return list;
            for (int i = 0; i < chapters.Count; i++)
            {
                Chapter c = chapters[i];
                int end = i + 1 < chapters.Count ? chapters[i + 1].StartMs : durationMs;
                int len = end - c.StartMs;
                if (len < SongMin || len > SongMax) continue;
                if (end <= durationMs / 3) list.Add(new Skippable { Type = "Intro", Start = c.StartMs, End = end });
                else if (c.StartMs >= durationMs * 2L / 3) list.Add(new Skippable { Type = "Outro", Start = c.StartMs, End = end });
            }
            return list;
        }
    }
}
