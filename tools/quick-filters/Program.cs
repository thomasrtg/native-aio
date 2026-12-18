using NativeAIO.Core;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.Json;

void Check(bool ok, string description)
{
    if (!ok) throw new Exception(description);
    Console.WriteLine("PASS  " + description);
}

// Exercise DataContractJsonSerializer just like the native PlaybackInfo response.
const string data = """
[
  {"Id":"a","aiostreams":{"name":"UHD BluRay · 2160p","description":"HEVC  ·  HDR10  ·  TrueHD Atmos 7.1\nEnglish, Swedish  ·  38.2 GB","resolution":"2160p","languages":["English","Swedish"],"visualTags":["HDR10"],"audioTags":["TrueHD","Atmos"],"audioChannels":["7.1"],"encode":"HEVC","filename":"MobLand.S02E10.2160p.mkv","seadex":"best"}},
  {"Id":"b","aiostreams":{"name":"WEB-DL · 1080p","description":"H.264  ·  SDR  ·  Dolby Digital Plus 5.1\nEnglish  ·  3.8 GB","resolution":"1080p","languages":["English"],"visualTags":["SDR"]}},
  {"Id":"c","aiostreams":{"name":"WEB-DL · 2160p","description":"HEVC  ·  Dolby Vision  ·  Dolby Atmos 5.1\nEnglish, French  ·  11.6 GB","resolution":"2160p","visualTags":["DV"],"audioTags":["Atmos"]}},
  {"Id":"d","aiostreams":{"name":"BluRay · 1080p","description":"H.264  ·  SDR  ·  DTS-HD MA 5.1\nEnglish, Swedish  ·  8.3 GB","resolution":"1080p","languages":["English","Swedish"]}},
  {"Id":"e","aiostreams":{"name":"WEB-DL · 2160p","description":"HEVC  ·  HDR10+  ·  Dolby Digital Plus 5.1\nEnglish, German  ·  9.2 GB","resolution":"2160p","visualTags":["HDR10+"]}},
  {"Id":"f","Name":"WEBRip · 720p","aiostreams":{"description":"H.264  ·  SDR  ·  AAC 2.0\nEnglish  ·  1.5 GB","resolution":"720p"}},
  {"Id":"g","Type":"Placeholder","Name":"2160p","aiostreams":{"resolution":"2160p","languages":["Swedish"]}}
]
""";
var serializer = new DataContractJsonSerializer(typeof(Source[]));
var sources = (Source[])serializer.ReadObject(new MemoryStream(Encoding.UTF8.GetBytes(data)));
const string settings = """
{"filters":[{"name":"4K","query":"/2160p|4k/","fields":["resolution"]},
            {"name":"1080p","query":"1080p","fields":["resolution"]},
            {"name":"HDR","query":"hdr","fields":["visualTags"]},
            {"name":"Atmos","query":"atmos","fields":["audioTags"]}],
 "links":["https://example.test/one","https://example.test/down","https://example.test/two"]}
""";
Task<object> Pack(Uri link) => Task.FromResult(link.AbsolutePath switch {
    "/one" => JsonTree.Parse("""{"quickFilters":[{"name":"AV1","query":"AV1","fields":["encode"]}]}"""),
    "/two" => JsonTree.Parse("""{"name":"Swedish","query":"/^swedish$/i","fields":["languages"]}"""),
    _ => null
});
var filters = await VersionFilter.Read(settings, sources, Pack);
Check(filters.Select(f => f.Name).SequenceEqual(new[] {"4K","1080p","HDR","Atmos","AV1","Swedish"}),
    "Account filters then linked packs, skipping an unavailable pack");
Check(filters.Select(f => f.Matches.Length).SequenceEqual(new[] {3,2,2,2,0,2}),
    "Independent counts exclude notices, including metadata-only matches");
Check(filters[0].Matches.SequenceEqual(new[] {sources[0],sources[2],sources[4]}), "Server order and source identity");
Check(VersionFilter.Next(filters, 4, 1) == 6 && VersionFilter.Next(filters, 6, -1) == 4 &&
    VersionFilter.Next(filters, 6, 1) == 6 && VersionFilter.Next(filters, 1, -1) == 0 &&
    VersionFilter.Next(filters, 0, -1) == 0, "Skip empty pills in either direction and stop at both ends");
var legacy = await VersionFilter.Read("""
[{"name":"words","query":"HEVC  Swedish"},
 {"name":"lines","query":"/(?i)^ENGLISH, french/","fields":["description"]},
 {"name":"fallback","query":"webrip","fields":["name"]},
 {"name":"scoped","query":"atmos","fields":["filename"]},
 {"name":"bad regex","query":"/[/"},
 {"name":"unknown","query":"hdr","fields":["missing"]},
 {"name":"joined","query":"/SeaDex Best$/"},
 {"name":"mixed","query":"^","fields":["unknown","name"]}]
""", sources, Pack);
Check(legacy.Select(f => string.Concat(f.Matches.Select(s => s.Id))).SequenceEqual(new[]{"a","c","f","","","a",""}),
    "Legacy arrays, words, anchors, fallback names, scopes, invalid patterns and SeaDex");
Check((await VersionFilter.Read("bad", sources, Pack)).Count == 0 &&
      (await VersionFilter.Read(null, sources, Pack)).Count == 0 &&
      (await VersionFilter.Read(settings, new[] { sources.Last() }, Pack)).Count == 0,
    "No quick row for bad or absent preferences or notices alone");

if (args.Contains("--preview"))
{
    var model = new {
        rows = sources.Where(s => s.Type != "Placeholder").Select(s => new { id=s.Id, name=s.Aio.Name ?? s.Name, description=s.Aio.Description }),
        filters = filters.Select(f => new { name=f.Name, ids=f.Matches.Select(s => s.Id) })
    };
    Directory.CreateDirectory("bin");
    File.WriteAllText("bin/model.js", "const model = " + JsonSerializer.Serialize(model) + ";");
}
