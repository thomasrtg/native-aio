// Lecture EBML commune aux chapitres et au recalage sur les pistes PGS.
using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace NativeAIO.Core
{
    static class Matroska
    {
        const int Chunk = 64 * 1024; // moins de 85 Ko : pas de ramasse-miettes complet (LECONS.md)
        public const uint EbmlId = 0x1A45DFA3, SegmentId = 0x18538067, SeekHeadId = 0x114D9B74, SeekId = 0x4DBB,
            SeekIdId = 0x53AB, SeekPosId = 0x53AC, ChaptersId = 0x1043A770, EditionId = 0x45B9, AtomId = 0xB6,
            StartId = 0x91, HiddenId = 0x98, DisplayId = 0x80, StringId = 0x85, ClusterId = 0x1F43B675;

        static readonly HttpClient Http = Link.NewClient(20); // connexions non gardées indéfiniment

        // 64 Ko à partir de « from » ; si le serveur ignore la demande de plage, le début du flux
        // est lu puis la connexion fermée.
        public static Task<byte[]> Range(string url, long from, CancellationToken cancel) =>
            ReadRange(url, from, Chunk, cancel, async s =>
            {
                var buf = new byte[Chunk];
                int n = 0, got;
                while (n < Chunk && (got = await s.ReadAsync(buf, n, Chunk - n, cancel)) > 0) n += got;
                if (n == Chunk) return buf;
                var r = new byte[n];
                Array.Copy(buf, r, n);
                return r;
            });

        public static async Task<T> ReadRange<T>(string url, long from, int count, CancellationToken cancel, Func<Stream, Task<T>> read)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(from, checked(from + count - 1));
            using (HttpResponseMessage res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancel))
            {
                if (!res.IsSuccessStatusCode) throw new HttpRequestException("HTTP " + (int)res.StatusCode);
                if (from > 0 && res.StatusCode != System.Net.HttpStatusCode.PartialContent) throw new HttpRequestException("plage refusée");
                if (res.Content.Headers.ContentRange?.From is long offset && offset != from)
                    throw new HttpRequestException("plage incorrecte");
                using (Stream s = await res.Content.ReadAsStreamAsync()) return await read(s);
            }
        }

        public class Element
        {
            public uint Id;
            public long Size;
            public int Start, Data;
            public bool Unknown;
        }

        // Élément EBML à la position p (identifiant, taille, début des données) ; null si coupé.
        public static Element Next(byte[] d, ref int p)
        {
            int start = p;
            if (!VInt(d, ref p, true, out ulong id, out _)) return null;
            if (!VInt(d, ref p, false, out ulong size, out bool unknown)) return null;
            return new Element { Id = (uint)id, Size = unknown ? long.MaxValue / 2 : (long)size, Start = start, Data = p, Unknown = unknown };
        }

        static bool VInt(byte[] d, ref int p, bool keepMarker, out ulong v, out bool allOnes)
        {
            v = 0;
            allOnes = false;
            if (p < 0 || p >= d.Length) return false;
            byte b = d[p];
            int len = 1;
            byte mask = 0x80;
            while (len <= 8 && (b & mask) == 0) { mask >>= 1; len++; }
            if (len > 8 || p + len > d.Length) return false;
            v = keepMarker ? b : (ulong)(b & (mask - 1));
            bool ones = (b & (mask - 1)) == mask - 1;
            for (int i = 1; i < len; i++) { v = (v << 8) | d[p + i]; ones &= d[p + i] == 0xFF; }
            allOnes = !keepMarker && ones;
            p += len;
            return true;
        }

        public static ulong U(byte[] d, int p, int n)
        {
            ulong v = 0;
            for (int i = 0; i < n && p + i < d.Length; i++) v = (v << 8) | d[p + i];
            return v;
        }

        // Position d’un élément d'après l'index du début du fichier, -1 si absente.
        public static long SeekTo(byte[] d, int p, int end, long segStart, uint wanted)
        {
            while (p < end)
            {
                Element seek = Next(d, ref p);
                if (seek == null) return -1;
                int sEnd = (int)Math.Min(end, seek.Data + seek.Size);
                if (seek.Id == SeekId)
                {
                    ulong id = 0, pos = 0;
                    bool has = false;
                    int q = seek.Data;
                    while (q < sEnd)
                    {
                        Element e = Next(d, ref q);
                        if (e == null) break;
                        if (e.Id == SeekIdId) id = U(d, e.Data, (int)Math.Min(8, e.Size));
                        if (e.Id == SeekPosId) { pos = U(d, e.Data, (int)Math.Min(8, e.Size)); has = true; }
                        q = (int)Math.Min(sEnd, e.Data + e.Size);
                    }
                    if (id == wanted && has && pos <= (ulong)(long.MaxValue - segStart)) return segStart + (long)pos;
                }
                p = sEnd;
            }
            return -1;
        }
    }
}
