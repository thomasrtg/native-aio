// TV en direct : chaînes d'un addon de la configuration AIOStreams, vues par le serveur comme
// une TV en direct Jellyfin. Requêtes de la version web (features/live-tv/live-tv.ts) :
// /LiveTv/Info (active ou non), /LiveTv/Channels par pages de 100, groupes = genres
// de la vue « Live TV » (/Genres?ParentId=…). Une chaîne se lit par PlaybackInfo, comme un film.
// Étape 2 : favoris (gardés sur le serveur, IsFavorite, comme le web), chaînes récentes (30,
// gardées sur la TV pour chaque utilisateur, comme le web qui les garde dans le navigateur),
// rangée de l'accueil, recherche, réglage « TV en direct » (sur l'accueil, navigation, masquée).
// Étape 3a : programmes d'une chaîne sur les 6 heures qui viennent (useSchedules du web :
// /LiveTv/Programs de la fin du programme en cours à 6 h plus tard), gardés 10 minutes.
using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.Threading.Tasks;
using Tizen.Applications;

namespace NativeAIO.Core
{
    static class LiveTv
    {
        public const int Page = 100;      // CHANNEL_PAGE de la version web
        public const int RecentMax = 30;  // RECENT_MAX du web
        public const int RowMax = 20;     // chaînes de la rangée de l'accueil
        // Groupes propres à l'application, avant ceux du serveur (FAVOURITES, RECENT du web).
        public const string Favorites = "favourites", Recent = "recent";

        // Connu après Check : vrai si la TV en direct est active et a au moins une chaîne.
        public static bool Available { get; private set; }
        // Entrée de la barre latérale et chaînes de la recherche : sauf si le réglage la masque.
        public static bool Shown => Available && Prefs.LiveTv != "off";
        // Rangée de l'accueil : seulement avec « Sur l'accueil et dans la navigation ».
        public static bool OnHome => Available && Prefs.LiveTv == "home";

        static string checkedFor; // utilisateur pour qui Available a été demandé
        static Task<bool> checking;

        // Demande au serveur si la TV en direct est là (une fois par utilisateur ; une demande en
        // cours est partagée). Rend vrai si la réponse a changé quelque chose.
        public static Task<bool> Check()
        {
            string user = Session.UserId;
            if (user == null) return Task.FromResult(false);
            if (user == checkedFor) return checking != null && !checking.IsCompleted ? checking : Task.FromResult(false);
            checkedFor = user;
            checking = Ask(user);
            return checking;
        }

        // Réponse connue (attendue si elle est en cours).
        public static async Task<bool> Known()
        {
            await Check();
            return Available;
        }

        static async Task<bool> Ask(string user)
        {
            bool on = false;
            try
            {
                LiveInfo info = await Session.Client.Get<LiveInfo>("/LiveTv/Info");
                if (info?.IsEnabled == true)
                {
                    ChannelsResult r = await Session.Client.Get<ChannelsResult>(Library.Q("/LiveTv/Channels",
                        ("userId", user), ("StartIndex", 0), ("Limit", 1), ("EnableTotalRecordCount", true)));
                    on = (r?.TotalRecordCount ?? 0) > 0 || (r?.Items?.Length ?? 0) > 0;
                }
                Probe.Log("live", "TV en direct " + (info?.IsEnabled == true ? "active" : "inactive") + (on ? ", chaînes présentes" : ", aucune chaîne"));
            }
            catch (Exception e)
            {
                if (checkedFor == user) checkedFor = null; // redemandé au prochain écran
                Probe.Log("live", "TV en direct inconnue : " + e.Message);
            }
            if (user != Session.UserId) return false;
            bool changed = on != Available;
            Available = on;
            return changed;
        }

        // Groupes de chaînes : genres de la vue « Live TV ». Liste vide si le serveur n'en a pas.
        public static async Task<List<Item>> Groups()
        {
            var list = new List<Item>();
            ItemsResult views = await Session.Client.Get<ItemsResult>(Library.Q("/UserViews", ("userId", Session.UserId)));
            Item view = Array.Find(views?.Items ?? new Item[0], v => v.CollectionType == "livetv");
            if (view == null) return list;
            ItemsResult r = await Library.Genres(view.Id);
            foreach (Item g in r?.Items ?? new Item[0]) if (g?.Id != null) list.Add(g);
            return list;
        }

        // Une page de chaînes d'un groupe (null : toutes ; Favorites : les favorites), dans l'ordre
        // du serveur. Pages de 100 comme le web (CHANNEL_PAGE) : ~1 Mo par 500 chaînes.
        // Récentes : voir RecentChannels.
        public static Task<ChannelsResult> Channels(string groupId, int start, int limit = Page)
        {
            bool fav = groupId == Favorites;
            return Session.Client.GetSlow<ChannelsResult>(Library.Q("/LiveTv/Channels",
                ("userId", Session.UserId), ("StartIndex", start), ("Limit", limit), ("IsFavorite", fav ? (object)true : null),
                ("GenreIds", fav ? null : groupId), ("AddCurrentProgram", true), ("EnableTotalRecordCount", true)));
        }

        // Nombre de chaînes favorites (pastille « Favoris » montrée s'il y en a), comme le web.
        public static async Task<int> FavoriteCount()
        {
            ChannelsResult r = await Session.Client.Get<ChannelsResult>(Library.Q("/LiveTv/Channels",
                ("userId", Session.UserId), ("StartIndex", 0), ("Limit", 1), ("IsFavorite", true), ("EnableTotalRecordCount", true)));
            return Math.Max(r?.TotalRecordCount ?? 0, r?.Items?.Length ?? 0);
        }

        // Ajoute ou retire une favorite ; rend l'état gardé par le serveur.
        public static async Task<bool> SetFavorite(string id, bool favorite)
        {
            UserItemData d = await Library.SetFavorite(id, favorite);
            return d?.IsFavorite ?? favorite;
        }

        // ---- Chaînes récentes ----
        // Gardées sur la TV, préférence live.recent.{utilisateur} : identifiants, la plus récente
        // d'abord, une par ligne. Lues une fois, écrites par Store.

        static List<string> recent;
        static string recentUser;

        static string RecentKey => "live.recent." + Session.UserId;

        public static List<string> RecentIds()
        {
            if (recent != null && recentUser == Session.UserId) return recent;
            recentUser = Session.UserId;
            recent = new List<string>();
            try
            {
                if (Preference.Contains(RecentKey))
                    foreach (string id in (Preference.Get<string>(RecentKey) ?? "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
                        if (!recent.Contains(id)) recent.Add(id);
            }
            catch (Exception e) { Probe.Log("live", "récentes illisibles : " + e.Message); }
            return recent;
        }

        // Chaîne lue (noteChannelPlayed du web) : mise en tête des récentes.
        public static void NotePlayed(string id)
        {
            if (string.IsNullOrEmpty(id) || Session.UserId == null) return;
            List<string> l = RecentIds();
            if (l.Count > 0 && l[0] == id) return;
            l.Remove(id);
            l.Insert(0, id);
            if (l.Count > RecentMax) l.RemoveRange(RecentMax, l.Count - RecentMax);
            Store.Set(RecentKey, string.Join("\n", l));
        }

        // Les chaînes récentes, dans l'ordre des récentes ; celles que le serveur n'a plus sont
        // laissées de côté (comme le web).
        public static async Task<List<Channel>> RecentChannels()
        {
            var ids = new List<string>(RecentIds());
            var list = new List<Channel>();
            if (ids.Count == 0) return list;
            ChannelsResult r = await Session.Client.Get<ChannelsResult>(Library.Q("/Items",
                ("userId", Session.UserId), ("Ids", string.Join(",", ids))));
            var byId = new Dictionary<string, Channel>();
            foreach (Channel c in r?.Items ?? new Channel[0]) if (c?.Id != null && (c.Type == null || c.Type == "TvChannel")) byId[c.Id] = c;
            foreach (string id in ids) if (byId.TryGetValue(id, out Channel c)) list.Add(c);
            return list;
        }

        // Rangée « TV en direct » de l'accueil (LiveRow du web) : les favorites, puis les récentes,
        // sans doublon, 20 au plus. Vide si la rangée n'est pas voulue. Favorites et récentes sont
        // demandées en même temps que la vérification de la TV en direct (attendre celle-ci d'abord
        // retardait l'accueil de 0,66 s au démarrage, journal du 2026-12-10).
        public static async Task<List<Item>> HomeRow()
        {
            var list = new List<Item>();
            if (Prefs.LiveTv != "home" || Session.UserId == null) return list;
            Task<bool> known = Known();
            Task<ChannelsResult> fav = Channels(Favorites, 0, RowMax);
            Task<List<Channel>> rec = RecentChannels();
            bool on;
            try { on = await known && OnHome; } catch (Exception) { on = false; }
            if (!on)
            {
                try { await Task.WhenAll(fav, rec); } catch (Exception) { } // réponses inutiles
                return list;
            }
            var seen = new HashSet<string>();
            void Add(Channel c) { if (c?.Id != null && list.Count < RowMax && seen.Add(c.Id)) list.Add(AsItem(c)); }
            try { foreach (Channel c in (await fav)?.Items ?? new Channel[0]) Add(c); }
            catch (Exception e) { Probe.Log("live", "favorites de l'accueil : " + e.Message); }
            try { foreach (Channel c in await rec) Add(c); }
            catch (Exception e) { Probe.Log("live", "récentes de l'accueil : " + e.Message); }
            return list;
        }

        // Chaînes dont le nom contient le texte (useSearch(query, 'TvChannel') du web).
        // ---- Programmes (étape 3a) ----

        const int AheadHours = 6;      // SCHEDULE_AHEAD_MS du web
        const int KeepMinutes = 10;    // staleTime du web
        static readonly Dictionary<string, (DateTime At, List<LiveProgram> List)> schedules = new Dictionary<string, (DateTime, List<LiveProgram>)>();

        // Programmes déjà reçus pour cette chaîne, s'ils datent de moins de 10 minutes.
        public static List<LiveProgram> Schedule(string channelId)
        {
            if (channelId == null || !schedules.TryGetValue(channelId, out var s)) return null;
            return (DateTime.UtcNow - s.At).TotalMinutes < KeepMinutes ? s.List : null;
        }

        // Demande les programmes de la chaîne, du programme en cours à 6 heures plus tard.
        public static async Task<List<LiveProgram>> LoadSchedule(string channelId)
        {
            DateTime now = DateTime.UtcNow;
            ProgramsResult r = await Session.Client.Get<ProgramsResult>(Library.Q("/LiveTv/Programs",
                ("UserId", Session.UserId), ("ChannelIds", channelId),
                ("MinEndDate", now.ToString("yyyy-MM-ddTHH:mm:ssZ")), ("MaxStartDate", now.AddHours(AheadHours).ToString("yyyy-MM-ddTHH:mm:ssZ")),
                ("SortBy", "StartDate"), ("Fields", "Overview"), ("Limit", 40)));
            var list = new List<LiveProgram>();
            foreach (LiveProgram p in r?.Items ?? new LiveProgram[0]) if (p != null && !string.IsNullOrEmpty(p.Name)) list.Add(p);
            if (schedules.Count > 200) schedules.Clear();
            schedules[channelId] = (DateTime.UtcNow, list);
            return list;
        }

        // Début et fin d'un programme, à l'heure de la TV.
        public static bool Times(LiveProgram p, out DateTime start, out DateTime end)
        {
            start = end = default;
            return p != null && Date(p.StartDate, out start) && Date(p.EndDate, out end) && end > start;
        }

        static bool Date(string s, out DateTime d)
        {
            d = default;
            if (string.IsNullOrEmpty(s) || !DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out DateTime u)) return false;
            d = u.ToLocalTime();
            return true;
        }

        // Programme diffusé maintenant : d'après les programmes reçus, sinon celui que la liste
        // des chaînes a donné s'il n'est pas fini (airingAt du web).
        public static LiveProgram Airing(Channel c, DateTime now)
        {
            if (c == null) return null;
            List<LiveProgram> list = Schedule(c.Id);
            if (list != null)
                foreach (LiveProgram p in list)
                    if (Times(p, out DateTime s, out DateTime e) && s <= now && now < e) return p;
            LiveProgram cur = c.CurrentProgram;
            if (string.IsNullOrEmpty(cur?.Name)) return null;
            // Sans heures connues, gardé tel quel (comme avant l'étape 3).
            if (!Times(cur, out DateTime cs, out DateTime ce)) return cur;
            return cs <= now && now < ce ? cur : null;
        }

        // ---- Guide (étape 3b) ----
        // Programmes de plusieurs chaînes par tranches de 6 heures (0 h, 6 h, 12 h, 18 h, heure de
        // la TV) : une journée de 100 chaînes pèse 1,7 Mo (mesuré), une tranche des chaînes
        // visibles quelques dizaines de Ko. Gardées 10 minutes comme le reste (staleTime du web).

        public const int SliceHours = 6;
        static readonly Dictionary<string, (DateTime At, List<LiveProgram> List)> slices = new Dictionary<string, (DateTime, List<LiveProgram>)>();

        static string SliceKey(string channelId, DateTime slice) => channelId + "|" + slice.Ticks;

        // Début de la tranche qui contient t (heure locale).
        public static DateTime SliceOf(DateTime t) => t.Date.AddHours(t.Hour / SliceHours * SliceHours);

        // Vrai si la tranche de cette chaîne est reçue depuis moins de 10 minutes.
        public static bool HasSlice(string channelId, DateTime slice) =>
            slices.TryGetValue(SliceKey(channelId, slice), out var s) && (DateTime.UtcNow - s.At).TotalMinutes < KeepMinutes;

        // Programmes reçus d'une chaîne qui touchent [from, to), dans l'ordre, sans doublon ;
        // null si aucune tranche de la période n'est reçue (même ancienne).
        public static List<LiveProgram> Programs(string channelId, DateTime from, DateTime to)
        {
            if (channelId == null) return null;
            List<LiveProgram> all = null;
            var seen = new HashSet<string>();
            for (DateTime s = SliceOf(from); s < to; s = s.AddHours(SliceHours))
            {
                if (!slices.TryGetValue(SliceKey(channelId, s), out var got)) continue;
                if (all == null) all = new List<LiveProgram>();
                foreach (LiveProgram p in got.List)
                    if (Times(p, out DateTime ps, out DateTime pe) && pe > from && ps < to && seen.Add(p.Id ?? p.StartDate + p.Name)) all.Add(p);
            }
            if (all != null && all.Count > 1)
                all.Sort((a, b) => { Times(a, out DateTime x, out _); Times(b, out DateTime y, out _); return x.CompareTo(y); });
            return all;
        }

        // Demande une tranche pour ces chaînes (une seule requête) ; rend le nombre de programmes.
        public static async Task<int> LoadSlice(List<string> channelIds, DateTime slice)
        {
            DateTime a = slice.ToUniversalTime(), b = slice.AddHours(SliceHours).ToUniversalTime();
            ProgramsResult r = await Session.Client.GetSlow<ProgramsResult>(Library.Q("/LiveTv/Programs",
                ("UserId", Session.UserId), ("ChannelIds", string.Join(",", channelIds)),
                ("MinEndDate", a.ToString("yyyy-MM-ddTHH:mm:ssZ")), ("MaxStartDate", b.ToString("yyyy-MM-ddTHH:mm:ssZ")),
                ("SortBy", "StartDate"), ("Fields", "Overview")));
            var by = new Dictionary<string, List<LiveProgram>>();
            foreach (string id in channelIds) by[id] = new List<LiveProgram>();
            int n = 0;
            foreach (LiveProgram p in r?.Items ?? new LiveProgram[0])
                if (p?.ChannelId != null && !string.IsNullOrEmpty(p.Name) && by.TryGetValue(p.ChannelId, out var l)) { l.Add(p); n++; }
            if (slices.Count > 3000) slices.Clear();
            DateTime at = DateTime.UtcNow;
            foreach (var kv in by) slices[SliceKey(kv.Key, slice)] = (at, kv.Value);
            return n;
        }

        // Période annoncée par le guide du serveur (useGuideRange du web) ; null si inconnue.
        public static async Task<(DateTime From, DateTime To)?> GuideRange()
        {
            GuideInfo g = await Session.Client.Get<GuideInfo>("/LiveTv/GuideInfo");
            if (!Date(g?.StartDate, out DateTime from) || !Date(g?.EndDate, out DateTime to)) return null;
            return (from, to);
        }

        // ---- Rappels (étape 3b : posés et gardés ; fenêtre au moment venu : Ui/ReminderBox.cs) ----
        // Gardés sur la TV pour chaque utilisateur, comme le web (préférence live.reminders.{id}) :
        // une ligne par rappel, champs séparés par une tabulation. Oubliés 10 minutes après le
        // début du programme (LATE_MS du web).

        public class Reminder
        {
            public string Id, ChannelId, ChannelName, Title;
            public DateTime Start; // UTC
        }

        const int ReminderLateMinutes = 10;
        static List<Reminder> reminders;
        static string remindersUser;
        static string RemindersKey => "live.reminders." + Session.UserId;

        public static List<Reminder> Reminders()
        {
            if (reminders == null || remindersUser != Session.UserId)
            {
                remindersUser = Session.UserId;
                reminders = new List<Reminder>();
                try
                {
                    if (Preference.Contains(RemindersKey))
                        foreach (string line in (Preference.Get<string>(RemindersKey) ?? "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            string[] f = line.Split('\t');
                            if (f.Length < 5 || !long.TryParse(f[1], out long ticks)) continue;
                            reminders.Add(new Reminder { Id = f[0], Start = new DateTime(ticks, DateTimeKind.Utc), ChannelId = f[2], ChannelName = f[3], Title = f[4] });
                        }
                }
                catch (Exception e) { Probe.Log("live", "rappels illisibles : " + e.Message); }
            }
            DateTime limit = DateTime.UtcNow.AddMinutes(-ReminderLateMinutes);
            if (reminders.RemoveAll(r => r.Start < limit) > 0) StoreReminders();
            return reminders;
        }

        public static bool HasReminder(string programId) => programId != null && Reminders().Exists(r => r.Id == programId);

        // Pose ou retire le rappel d'un programme ; vrai s'il est posé.
        public static bool ToggleReminder(LiveProgram p, Channel c)
        {
            List<Reminder> l = Reminders();
            if (l.RemoveAll(r => r.Id == p.Id) > 0) { StoreReminders(); return false; }
            Times(p, out DateTime start, out _);
            l.Add(new Reminder { Id = p.Id, Start = start.ToUniversalTime(), ChannelId = c?.Id ?? p.ChannelId, ChannelName = c?.Name ?? "", Title = p.Name ?? "" });
            StoreReminders();
            return true;
        }

        // Étape 3c : rappel à montrer maintenant (programme qui commence dans moins d'une
        // minute, EARLY_MS du web), le plus tôt d'abord ; retiré de la liste. Null s'il n'y en a pas.
        public static Reminder TakeDueReminder()
        {
            List<Reminder> l = Reminders();
            DateTime soon = DateTime.UtcNow.AddMinutes(1);
            Reminder due = null;
            foreach (Reminder r in l)
                if (r.Start <= soon && (due == null || r.Start < due.Start)) due = r;
            if (due == null) return null;
            l.Remove(due);
            StoreReminders();
            return due;
        }

        // Sonde : rappel posé à la main (essai de la fenêtre sans attendre un vrai programme).
        public static void AddReminder(Reminder r)
        {
            Reminders().Add(r);
            StoreReminders();
        }

        static void StoreReminders()
        {
            string Clean(string s) => (s ?? "").Replace('\t', ' ').Replace('\n', ' ');
            var lines = new List<string>();
            foreach (Reminder r in reminders) lines.Add(string.Join("\t", Clean(r.Id), r.Start.Ticks.ToString(), Clean(r.ChannelId), Clean(r.ChannelName), Clean(r.Title)));
            Store.Set(RemindersKey, string.Join("\n", lines));
        }

        public static async Task<List<Item>> Search(string term)
        {
            var list = new List<Item>();
            ChannelsResult r = await Session.Client.GetSlow<ChannelsResult>(Library.Q("/Items",
                ("userId", Session.UserId), ("SearchTerm", term), ("Recursive", true), ("IncludeItemTypes", "TvChannel"), ("Limit", 48)));
            foreach (Channel c in r?.Items ?? new Channel[0]) if (c?.Id != null) list.Add(AsItem(c));
            return list;
        }

        // Une chaîne vue comme un titre (cartes de l'accueil et de la recherche), et inversement.
        public static Item AsItem(Channel c) => new Item
        {
            Id = c.Id, Name = c.Name, Type = "TvChannel", ImageTags = c.ImageTags, UserData = c.UserData,
            ChannelNumber = NumberOf(c), CurrentProgram = c.CurrentProgram,
        };

        public static Channel AsChannel(Item it) => new Channel
        {
            Id = it.Id, Name = it.Name, Type = it.Type, ChannelNumber = it.ChannelNumber, ImageTags = it.ImageTags,
            UserData = it.UserData, CurrentProgram = it.CurrentProgram,
        };

        // Logo d'une chaîne, réduit par le serveur.
        public static string Logo(Channel c, int w) => Library.Image(c.Id, "Primary", c.ImageTags?.Primary, w);

        // Numéro affiché : celui de la chaîne, sinon rien.
        public static string NumberOf(Channel c) => !string.IsNullOrEmpty(c.ChannelNumber) ? c.ChannelNumber : c.Number ?? "";

        public static bool IsFavorite(Channel c) => c?.UserData?.IsFavorite == true;

        // Flux HLS (adresse finissant par .m3u8, sans ce qui suit « ? »).
        public static bool IsHls(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            int q = path.IndexOf('?');
            return (q < 0 ? path : path.Substring(0, q)).EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase);
        }
    }

    [DataContract]
    public class LiveInfo
    {
        [DataMember] public bool IsEnabled;
    }

    [DataContract]
    public class ChannelsResult
    {
        [DataMember] public Channel[] Items;
        [DataMember] public int TotalRecordCount;
    }

    [DataContract]
    public class Channel
    {
        [DataMember] public string Id;
        [DataMember] public string Name;
        [DataMember] public string Type;
        [DataMember] public string Number;
        [DataMember] public string ChannelNumber;
        [DataMember] public ImageTags ImageTags;
        [DataMember] public UserItemData UserData;
        [DataMember] public LiveProgram CurrentProgram;
    }

    [DataContract]
    public class GuideInfo
    {
        [DataMember] public string StartDate;
        [DataMember] public string EndDate;
    }

    [DataContract]
    public class ProgramsResult
    {
        [DataMember] public LiveProgram[] Items;
    }

    [DataContract]
    public class LiveProgram
    {
        [DataMember] public string Id;
        [DataMember] public string ChannelId;
        [DataMember] public string Name;
        [DataMember] public string Overview;
        [DataMember] public string StartDate;
        [DataMember] public string EndDate;
    }
}
