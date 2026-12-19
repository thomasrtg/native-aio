using NativeAIO.Core;
using System.Runtime.Serialization.Json;
using System.Text;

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
const string badges = """
{"badges":[
  {"label":"4K","match":"^2160p$","fields":["resolution"],"group":"pixels","image":"https://example.test/4k.png"},
  {"label":"UHD","match":"2160p","group":"pixels"},
  {"label":"4k","match":"2160p"},
  {"label":"Alias","match":"2160p","image":"https://example.test/4k.png"},
  {"label":"Cinema","match":"(?=.*TrueHD)(?=.*Atmos)","fields":["audioTags"],"background":"#391857"},
  {"label":"Fake","match":"Atmos","fields":["unsupported"]},
  {"label":"Broken","match":"["},
  {"label":"Vision","match":"^DV$","fields":["visualTags"],"image":"file:///bad.png"}],
 "links":["https://example.test/unavailable","https://example.test/fusion","https://example.test/nuvio"]}
""";
Task<object> BadgePack(Uri link) => Task.FromResult(link.AbsolutePath switch {
    "/fusion" => JsonTree.Parse("""{"filters":[{"name":"Off","pattern":"2160p","isEnabled":false},{"name":"HEVC","pattern":"HEVC","tagStyle":"filled","tagColor":"#aabbccdd"}]}"""),
    "/nuvio" => JsonTree.Parse("""{"settings":{"streamBadgeRules":{"imports":[{"isActive":false,"filters":[]},{"filters":[{"name":"Best","pattern":"SeaDex Best"}]}]}}}"""),
    _ => null
});
var matched = await VersionBadge.Read(badges, sources, BadgePack);
Check(matched.Count == 3 && matched[sources[0]].Select(b => b.Label).SequenceEqual(new[] {"4K","Cinema","HEVC","Best"}) &&
    matched[sources[2]].Select(b => b.Label).SequenceEqual(new[] {"4K","Vision","HEVC"}) &&
    matched[sources[4]].Count == 2, "Badge order, groups, duplicate labels/images, scopes, imports and notices");
Check(matched[sources[0]][1].Background == 0x391857ff && matched[sources[0]][2].Background == 0xbbccddaa &&
    matched[sources[2]][1].Image == null && VersionBadge.Rgba("rgb(100% 0 0 / 50%)") == 0xff000080,
    "Web and Fusion colors, text fallback for unsupported images");
Check(VersionBadge.Setting(null, badges) == badges && VersionBadge.Setting("{}", badges) == "{}" &&
    VersionBadge.Setting("~", badges) == null && (await VersionBadge.Read("invalid", sources, BadgePack)).Count == 0,
    "Shared badges, profile override, explicit reset and malformed settings");
