// dotnet run --project tools/subtitle-sync/Check.csproj -c Release
// Exercise the real range reader and alignment code without the TV SDK or a network.
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using NativeAIO.Core;
using Span = NativeAIO.Core.Span;

static class Check
{
    static byte[] Bytes(params byte[][] data) => data.SelectMany(b => b).ToArray();
    static byte[] UInt(ulong n) => Convert.FromHexString(n.ToString("X16")).SkipWhile(b => b == 0).DefaultIfEmpty().ToArray();
    static byte[] E(uint id, params byte[][] fields)
    {
        byte[] body = Bytes(fields);
        int n = body.Length;
        ulong mask = n < 127 ? 128UL : n < 16383 ? 16384UL : 2097152UL;
        return Bytes(UInt(id), UInt(mask + (ulong)n), body);
    }
    static byte[] N(uint id, ulong n) => E(id, UInt(n));
    static byte[] S(uint id, string text) => E(id, Encoding.UTF8.GetBytes(text));

    // Deliberately unlike the stream index. SeekPosition also exceeds four GiB.
    const ulong Number = 279, Offset = 42000000000;
    static byte[] Track(string title, string codec = "S_HDMV/PGS", ulong id = Number) =>
        E(0xAE, N(0xD7, id), N(0x83, 17), S(0x86, codec), S(0x536E, title), S(0x22B59C, "eng"));
    static byte[] Head(string title = "Full", bool mixed = false, bool extra = false) =>
        Bytes(E(0x1A45DFA3), Convert.FromHexString("18538067FF"),
            E(0x114D9B74, E(0x4DBB, N(0x53AB, 0x1C53BB6B), N(0x53AC, Offset))),
            E(0x1549A966, N(0x2AD7B1, 500000)),
            E(0x1654AE6B, Track(title), mixed ? Track("Text", "S_TEXT/UTF8", 5) : [],
                extra ? Bytes(Track("B", id: 8), Track("C", id: 9), Track("D", id: 10)) : []),
            E(0x1043A770, E(0x45B9, E(0xB6, N(0x91, 1234000000), E(0x80, S(0x85, "Intro"))))),
            E(0x1F43B675));
    static byte[] Point(int at, int duration, ulong id = Number) =>
        E(0xBB, N(0xB3, (ulong)at * 2), E(0xB7, N(0xF7, 1), N(0xF1, 20)),
            E(0xB7, N(0xF7, id), N(0xF1, 20), N(0xB2, (ulong)duration * 2)));
    static void Expect(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS  " + name);
    }
    static async Task<List<Span>> Read(byte[] head, byte[] index, bool refused = false)
    {
        Fake.Head = head;
        Fake.Index = index;
        Fake.Refuse = refused;
        Fake.Reads = 0;
        var pgs = new PgsIndex();
        var chapters = await Chapters.Read("https://example.invalid/test.mkv", CancellationToken.None, pgs);
        if (chapters.Count != 1 || chapters[0].StartMs != 1234 || chapters[0].Title != "Intro")
            throw new Exception("Lost chapter");
        return pgs.Reference("swe");
    }
    static async Task Main()
    {
        var random = new Random(6);
        int t = 4000;
        var lines = new List<Span>();
        var entries = new List<byte[]>();
        for (int i = 0; i < 1500; i++)
        {
            int length = random.Next(800, 2300);
            lines.Add(new Span(t, t + length));
            entries.Add(Point(t, length));
            entries.Add(Point(t + length, 42));
            t += length + random.Next(400, 2900);
        }
        byte[] cues = E(0x1C53BB6B, entries.ToArray());
        var actual = await Read(Head(), cues);
        Expect(cues.Length > 65536 && Fake.Reads == 2 && actual != null && actual.SequenceEqual(lines),
            "64-bit seek, scale, multiple tracks per cue, partial reads, chapters and timed clears");
        var raw = lines.SelectMany(l => new[] { ((int)l.Start, -1), ((int)l.End, -1) }).ToList();
        raw.Add(raw[0]);
        raw.Reverse();
        Expect(PgsIndex.Lines(raw).SequenceEqual(lines), "Untimed show and clear pairs, duplicate and unordered points");
        var a = new Align.Curve(Subtitles.DelayLimit);
        var b = new Align.Curve(Subtitles.DelayLimit);
        foreach (int offset in new[] { 2000, 0, -2000 })
        {
            var target = lines.Select(l => new Span(l.Start + offset, l.End + offset)).ToList();
            var sync = new SubtitleSync(target, a, b, false);
            var result = sync.Add(actual, offset < 0 ? t / 2 : 0);
            Expect(result?.Delay == -offset, $"Sidecar {offset:+0;-0;0} ms");
        }
        // The first track and its duplicate are both shifted. The two
        // independently timed tracks agree to within 200 ms.
        var conflicting = new List<byte[]>();
        foreach (var (id, shift) in new[] { (Number, 2000), (8UL, 2000), (9UL, 0), (10UL, 200) })
        {
            foreach (Span l in lines.Take(100))
            {
                conflicting.Add(Point((int)l.Start + shift, (int)(l.End - l.Start), id));
                conflicting.Add(Point((int)l.End + shift, 42, id));
            }
        }
        var backed = await Read(Head(extra: true), E(0x1C53BB6B, conflicting.ToArray()));
        Expect(backed != null && backed[0].Start < 4500, "Duplicate tracks cannot outvote two independent sources");
        var wrong = new SubtitleSync([new Span(50, 90)], a, b, false);
        Expect(wrong.Add(actual, 0)?.Unmatched == true, "Unrelated timing is rejected");
        Expect(await Read(Head("BTM FRC"), cues) == null && Fake.Reads == 1, "Skip forced-only tracks without another request");
        Expect(await Read(Head(mixed: true), cues) == null && Fake.Reads == 1, "Keep text sync when embedded text exists");
        Expect(await Read(Head(), E(0x1C53BB6B, entries.Take(70).ToArray())) == null, "Too few lines");
        Expect(await Read(Head(), cues[..^1]) == null, "Truncated index leaves chapters intact");
        Expect(await Read(Head(), cues, true) == null, "Ignored Range leaves chapters intact");
        Expect(await Read(Head(), E(0x1C53BB6B, E(0xBB, new byte[] { 0xB3, 0xff }))) == null, "Malformed EBML");
    }

    internal sealed class Fake : HttpMessageHandler
    {
        public static byte[] Head, Index;
        public static bool Refuse;
        public static int Reads;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
        {
            Reads++;
            long from = req.Headers.Range.Ranges.Single().From.Value;
            if (from != 0 && from != (long)Offset + 10) throw new Exception("Incorrect Segment-relative offset");
            var data = from == 0 ? Head : Index;
            var res = new HttpResponseMessage(from != 0 && Refuse ? HttpStatusCode.OK : HttpStatusCode.PartialContent);
            res.Content = new StreamContent(new SmallReads(data));
            res.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, from + data.Length - 1);
            return Task.FromResult(res);
        }
    }

    sealed class SmallReads(byte[] data) : MemoryStream(data)
    {
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            base.ReadAsync(buffer, offset, Math.Min(Position == 0 ? 2 : 1999, count), cancellationToken);
    }
}

// Platform dependencies outside the parser and timing code.
namespace NativeAIO.Core
{
    static class Link { public static HttpClient NewClient(int timeout) => new(new Check.Fake()); }
    static class Lang
    {
        public static System.Globalization.CultureInfo Culture => throw new NotSupportedException();
        public static string T(string key, string value) => throw new NotSupportedException();
    }
}
namespace Tizen.Applications
{
    class Application
    {
        public static Application Current => throw new NotSupportedException();
        public Application DirectoryInfo => this;
        public string Data => throw new NotSupportedException();
    }
}
