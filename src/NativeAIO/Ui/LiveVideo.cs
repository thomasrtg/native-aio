// Lecture d'une chaîne en direct (TV en direct, étape 1), dans un rectangle de l'écran (mode Roi,
// comme les bandes-annonces des cartes) : à côté de la liste des chaînes, puis agrandie à tout
// l'écran sans rouvrir le flux (Resize). Un seul flux ouvert à la fois (abonnement à une seule
// connexion) : l'ancien est fermé avant d'ouvrir le suivant, et le lecteur prend son tour après
// les bandes-annonces (CardTrailer.Claim). Lien HLS d'abord (choix de l'auteur), sinon le premier ;
// le lien choisi dans le menu Versions est retenu pour la chaîne jusqu'à la fermeture de
// l'application (lastVersions du web).
// Relance automatique, règles de la version web (lib/playback/live-recovery.ts) : un flux qui
// s'arrête, tombe en erreur, ne démarre pas en 20 s ou reste figé 10 s est rouvert après 0, 1, 3
// puis 5 s (2 essais seulement s'il n'a jamais joué), abandon après 20 s de coupure ; 15 s de
// lecture sans accroc remettent le compte à zéro ; « Reconnexion… » si la relance dépasse 2 s.
// Ajout de Native AIO (périmètre) : avant d'abandonner, l'autre lien de la chaîne est essayé une fois.
// Pistes audio : choisies au démarrage selon les langues des réglages (Core/AudioPick.cs), ou la
// langue choisie à la main sur cette chaîne ; en HLS, le lecteur de la TV joue les pistes dans
// l'ordre inverse de leurs langues (LECONS.md) : le numéro est retourné en parlant au lecteur.
// Sous-titres : pistes trouvées par le lecteur de la TV dans le flux, désactivés au lancement ;
// la langue choisie à la main est retenue pour la chaîne (session). Le lecteur ne transmet que
// du texte (SubtitleUpdated) : des sous-titres en image ne s'afficheraient pas (non vérifié).
// Les flux s'ouvrent avec l'identité du lecteur VLC, comme le web (« les panneaux IPTV peuvent
// refuser celle d'un lecteur »).
// Pause (étape 2) : le flux reste ouvert ; le retard pris sur le direct est compté à l'horloge
// (useBehindLive du web) et remis à zéro à chaque réouverture du flux ; « Revenir au direct »
// rouvre le lien en cours (goLive du web). Pendant la pause, la vidéo arrêtée n'est pas une coupure.
// Tous les appels au lecteur se font hors du fil d'interface, les uns après les autres.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Tizen.Multimedia;
using Tizen.NUI;
using NativeAIO.Core;
using Timer = Tizen.NUI.Timer;
using Rectangle = Tizen.Multimedia.Rectangle;

namespace NativeAIO.Ui
{
    class LiveVideo
    {
        const string UserAgent = "VLC/3.0.24 LibVLC/3.0.24"; // HEADER_PRESETS.vlc du web (89f03f6)
        static readonly int[] Delays = { 0, 1000, 3000, 5000 };
        const int UnplayedTries = 2, OutageLimit = 20000, HealthyMs = 15000, StartLimit = 20000,
            ReopenLimit = 10000, StallLimit = 10000, StaleMs = 300, NoticeMs = 2000, ProgressChecks = 2;

        // Retenus pour la session : lien choisi (id) et langue audio choisie, par chaîne.
        static readonly Dictionary<string, string> versions = new Dictionary<string, string>();
        static readonly Dictionary<string, string> audioPicks = new Dictionary<string, string>();
        static readonly Dictionary<string, string> subPicks = new Dictionary<string, string>(); // "" : désactivés

        public Action Shown;              // la vidéo avance : première image
        public Action<string> Failed;     // abandon : texte court de l'erreur (journal)
        public Action<bool> Reconnecting; // relance de plus de 2 s en cours, puis finie
        public Action Changed;            // liens ou pistes audio connus, lien changé
        public Action<string, int> Subtitle; // réplique de la piste choisie (texte, durée en ms ; null : effacer)

        public Channel Channel { get; private set; }
        public Source Source { get; private set; }
        public List<Source> Sources { get; private set; } = new List<Source>();
        public List<string> AudioLangs { get; private set; } = new List<string>(); // dans l'ordre des langues
        public int AudioSelected { get; private set; } = -1;
        public List<string> SubLangs { get; private set; } = new List<string>();
        public int SubSelected { get; private set; } = -1; // -1 : désactivés
        public bool SubsUnreadable { get; private set; } // pistes refusées par la TV (HLS, vu le 2026-12-10)

        // Pour les statistiques.
        public string VideoInfo { get; private set; } = "-";
        public string StateText { get { try { return player?.State.ToString() ?? "-"; } catch (Exception) { return "?"; } } }
        public long OpenMs { get; private set; } = -1;
        public long FirstFrameMs { get; private set; } = -1;
        public int Reopens { get; private set; }
        public int Drops { get; private set; }
        public int SubEvents { get; private set; }
        public string LastDrop { get; private set; } = "-";
        public bool TriedOther => triedOther;
        public bool IsShown { get; private set; }
        public bool HasFailed { get; private set; }
        public bool Active => Channel != null;
        public bool Paused => paused;
        public long BehindMs => behind + (paused ? Math.Max(0, Probe.Now - pausedAt) : 0);

        readonly System.Threading.SynchronizationContext ui = System.Threading.SynchronizationContext.Current;
        readonly Action<string, Action> guard;
        Task ops = Task.CompletedTask;
        int gen, lastPos, moves;
        Player player;
        TaskCompletionSource<bool> done;
        Rectangle rect, applied;
        long tOpen, lastMoveAt, since, reopenedAt;
        int tries;
        bool polling, played, reopening, triedOther, noticeShown, playing, paused;
        long pausedAt, behind; // pause en cours depuis ; retard des pauses finies (ms)
        // Gardés dans des champs, sinon ils s'arrêtent.
        Timer poll, limit, retry, notice, healthy;

        public LiveVideo(Action<string, Action> guard) { this.guard = guard; }

        // Ouvre la chaîne dans le rectangle donné ; ferme d'abord celle en cours.
        public void Play(Channel ch, Rectangle r)
        {
            Stop();
            Channel = ch;
            rect = r;
            tOpen = Probe.Now;
            Load(ch, gen);
        }

        // Réessai après un abandon (OK sur le message d'erreur) : la chaîne est rouverte.
        public void Retry()
        {
            if (Channel != null) Play(Channel, rect);
        }

        // Change le rectangle de la vidéo en cours, sans rouvrir le flux.
        public void Resize(Rectangle r)
        {
            rect = r;
            Player p = player;
            if (p == null || Same(r, applied)) return;
            applied = r;
            long t0 = Probe.Now;
            On(() =>
            {
                try { p.DisplaySettings.SetRoi(r); Probe.Log("live", $"rectangle {r.Width}×{r.Height} posé en {Probe.Now - t0} ms"); }
                catch (Exception e) { Probe.Log("live", "rectangle refusé : " + e.GetType().Name + " " + e.Message); }
            });
        }

        // Arrêt immédiat ; le lecteur est fermé en arrière-plan. La chaîne est oubliée.
        public void Stop()
        {
            Close();
            EndOutage();
            played = false;
            triedOther = false;
            HasFailed = false;
            Channel = null;
            Source = null;
            Sources = new List<Source>();
            AudioLangs = new List<string>();
            AudioSelected = -1;
            ResetInfo();
        }

        void ResetInfo()
        {
            SubLangs = new List<string>();
            SubSelected = -1;
            SubsUnreadable = false;
            VideoInfo = "-";
            OpenMs = FirstFrameMs = -1;
            Reopens = Drops = SubEvents = 0;
            LastDrop = "-";
        }

        // Autre lien choisi dans le menu Versions : flux fermé puis rouvert au direct.
        public void Switch(Source s)
        {
            if (Channel == null || s == null || s == Source) return;
            versions[Channel.Id] = s.Id;
            Probe.Log("live", "« " + Channel.Name + " » : lien " + Label(s) + " choisi");
            Close();
            EndOutage();
            played = false;
            triedOther = false;
            HasFailed = false;
            Source = s;
            tOpen = Probe.Now;
            Open(gen);
            Changed?.Invoke();
        }

        // Piste audio choisie (place dans l'ordre des langues), retenue pour la chaîne.
        public void SetAudio(int i)
        {
            Player p = player;
            if (p == null || i < 0 || i >= AudioLangs.Count) return;
            AudioSelected = i;
            if (!string.IsNullOrEmpty(AudioLangs[i])) audioPicks[Channel.Id] = AudioLangs[i];
            bool hls = LiveTv.IsHls(Source?.Path);
            On(() =>
            {
                try
                {
                    PlayerTrackInfo a = p.AudioTrackInfo;
                    int n = a.GetCount();
                    a.Selected = ToPlayer(i, n, hls);
                    Probe.Log("audio", $"direct : piste {i} sur {n} choisie{(hls ? " (ordre du lecteur inversé, HLS)" : "")}");
                }
                catch (Exception e) { Probe.Log("audio", "direct : piste refusée : " + e.Message); }
            });
        }

        // Piste de sous-titres choisie (-1 : désactivés), retenue pour la chaîne.
        public void SetSubtitle(int i)
        {
            if (Channel == null || i >= SubLangs.Count) return;
            SubSelected = i < 0 ? -1 : i;
            subPicks[Channel.Id] = i < 0 ? "" : SubLangs[i] ?? "";
            Subtitle?.Invoke(null, 0);
            Player p = player;
            if (p == null || i < 0) { Probe.Log("subs", "direct : sous-titres désactivés"); return; }
            On(() =>
            {
                try { p.SubtitleTrackInfo.Selected = i; Probe.Log("subs", $"direct : piste {i} sur {SubLangs.Count} choisie"); }
                catch (Exception e) { Probe.Log("subs", "direct : piste refusée : " + e.Message); }
            });
        }

        // Pause ou reprise de la vidéo affichée ; false si ce n'est pas possible maintenant.
        public bool SetPaused(bool on)
        {
            Player p = player;
            if (on == paused || p == null || (on && !IsShown)) return false;
            long now = Probe.Now;
            if (on) { paused = true; pausedAt = now; }
            else { paused = false; behind += Math.Max(0, now - pausedAt); lastMoveAt = now; moves = 0; }
            int g = gen;
            On(() => { if (on) p.Pause(); else p.Start(); }).ContinueWith(t => Post(() =>
            {
                if (g != gen || p != player) return;
                if (!t.IsFaulted) { Probe.Log("live", on ? "pause" : $"reprise, {BehindMs / 1000} s de retard"); return; }
                string why = t.Exception?.InnerException?.Message ?? "?";
                Probe.Log("live", (on ? "pause refusée : " : "reprise refusée : ") + why);
                if (on) { paused = false; Changed?.Invoke(); }
                else Dropped("reprise : " + why);
            }));
            return true;
        }

        // « Revenir au direct » : le lien en cours est rouvert, au direct.
        public void GoLive()
        {
            if (Channel == null || Source == null) return;
            Probe.Log("live", $"« {Channel.Name} » : retour au direct ({BehindMs / 1000} s de retard)");
            Close();
            EndOutage();
            played = false;
            triedOther = false;
            HasFailed = false;
            tOpen = Probe.Now;
            Open(gen);
            Changed?.Invoke();
        }

        // Nom court d'un lien : HLS ou MPEG-TS (description du serveur chez l'auteur).
        public static string Label(Source s)
        {
            if (s == null) return "";
            if (LiveTv.IsHls(s.Path)) return "HLS";
            if (string.Equals(s.Container, "ts", StringComparison.OrdinalIgnoreCase)) return "MPEG-TS";
            return (s.Container ?? s.Name ?? "").ToUpperInvariant();
        }

        static int ToPlayer(int i, int n, bool hls) => hls && i >= 0 && i < n ? n - 1 - i : i;

        // ---- Ouverture ----

        async void Load(Channel ch, int g)
        {
            PlaybackInfo info;
            StartLimitTimer(g);
            try { info = await Library.Versions(ch.Id); }
            catch (Exception e) { if (g == gen) Dropped("liens : " + e.Message); return; }
            if (g != gen) return;
            var list = new List<Source>();
            foreach (Source s in info?.MediaSources ?? new Source[0]) if (s != null) list.Add(s);
            Sources = list;
            Source pick = null;
            versions.TryGetValue(ch.Id, out string wanted);
            foreach (Source s in list)
            {
                if (wanted != null && s.Id == wanted) { pick = s; break; }
                if (pick == null || (!LiveTv.IsHls(pick.Path) && LiveTv.IsHls(s.Path))) pick = s;
            }
            if (pick == null) { StopTimer(ref limit); Fail("aucun lien"); return; }
            Source = pick;
            Probe.Log("live", $"« {ch.Name} » : {list.Count} liens, liste en {Probe.Now - tOpen} ms");
            Changed?.Invoke();
            Open(g);
        }

        // Ouvre le lien en cours (première ouverture, relance ou changement de lien).
        async void Open(int g)
        {
            Channel ch = Channel;
            Source src = Source;
            if (ch == null || src == null) return;
            StartLimitTimer(g);
            // Réglages lus sur le fil d'interface.
            List<string> langs = AudioPick.Languages(null, out bool preferDefault, out _);
            if (audioPicks.TryGetValue(ch.Id, out string mine)) { langs.Insert(0, mine); preferDefault = false; }
            List<string> codes = AudioPick.Codes(langs, src);
            List<string> order = Prefs.AudioTypes;
            subPicks.TryGetValue(ch.Id, out string subWish);
            bool hls = LiveTv.IsHls(src.Path);
            long t0 = Probe.Now;

            await CardTrailer.Claim(out TaskCompletionSource<bool> claim);
            if (g != gen) { claim.TrySetResult(true); return; }
            Player p = null;
            Rectangle at = rect;
            var found = new List<string>();
            var subs = new List<string>();
            int chosen = -1, subChosen = -1;
            bool subsBad = false;
            try
            {
                p = new Player();
                try { p.UserAgent = UserAgent; } catch (Exception) { }
                p.Display = new Display(Window.Instance);
                p.DisplaySettings.Mode = PlayerDisplayMode.Roi;
                p.DisplaySettings.SetRoi(at);
                Player pp = p;
                p.ErrorOccurred += (s, e) => Post(() => { if (pp == player) Dropped("lecteur : " + e.Error); });
                p.PlaybackCompleted += (s, e) => Post(() => { if (pp == player) Dropped("flux terminé"); });
                p.SubtitleUpdated += (s, e) => { string text = e.Text; int dur = (int)e.Duration; Post(() => { if (pp == player) OnSubtitle(text, dur); }); };
                p.VideoStreamChanged += (s, e) => { string v = VideoText(pp, e.Size.Width, e.Size.Height, e.Fps, e.BitRate); Post(() => { if (pp == player) VideoInfo = v; }); };
                p.SetSource(new MediaUriSource(Playback.StreamUrl(ch.Id, src)));
                await On(() =>
                {
                    pp.PrepareAsync().GetAwaiter().GetResult();
                    chosen = PickAudio(pp, hls, codes, preferDefault, order, found);
                    subChosen = PickSubtitle(pp, subWish, subs, out subsBad);
                    pp.Start();
                });
            }
            catch (Exception e)
            {
                Release(p, claim);
                if (g == gen) Dropped("ouverture : " + e.Message);
                return;
            }
            if (g != gen) { Release(p, claim); return; }
            player = p;
            done = claim;
            applied = at;
            AudioLangs = found;
            AudioSelected = chosen;
            SubLangs = subs;
            SubSelected = subChosen;
            SubsUnreadable = subsBad;
            OpenMs = Probe.Now - t0;
            ReadVideo(p);
            Probe.Log("live", $"« {ch.Name} » : {Label(src)} démarrée en {Probe.Now - t0} ms ({Probe.Now - tOpen} ms depuis l'appui){(reopening ? ", relance" : "")}");
            Changed?.Invoke();
            if (!Same(rect, at)) Resize(rect); // agrandie ou réduite pendant l'ouverture
            lastPos = -1;
            moves = 0;
            lastMoveAt = Probe.Now;
            poll = new Timer(250);
            poll.Tick += (s, e) => { Poll(p, g); return true; };
            poll.Start();
        }

        // Hors du fil d'interface, avant le démarrage : piste audio selon les langues. Rend la
        // piste en cours dans l'ordre des langues ; found reçoit les langues du lecteur.
        static int PickAudio(Player p, bool hls, List<string> codes, bool preferDefault, List<string> order, List<string> found)
        {
            try
            {
                PlayerTrackInfo a = p.AudioTrackInfo;
                int n = a.GetCount();
                var tracks = new List<AudioPick.Track>();
                for (int i = 0; i < n; i++)
                {
                    string lang = null;
                    try { lang = a.GetLanguageCode(i); } catch (Exception) { }
                    found.Add(lang);
                    tracks.Add(new AudioPick.Track { Index = i, Lang = lang });
                }
                int cur = ToPlayer(a.Selected, n, hls);
                AudioPick.Track t = AudioPick.Choose(tracks, cur, codes, preferDefault, order, out string why);
                if (t == null || t.Index == cur)
                {
                    Probe.Log("audio", $"direct : {n} pistes [{string.Join(" ", found)}], langues [{string.Join(", ", codes)}] : piste {cur} gardée ({why})");
                    return cur;
                }
                a.Selected = ToPlayer(t.Index, n, hls);
                Probe.Log("audio", $"direct : {n} pistes [{string.Join(" ", found)}], langues [{string.Join(", ", codes)}] : piste {t.Index} ({why}){(hls ? ", ordre du lecteur inversé (HLS)" : "")}");
                return t.Index;
            }
            catch (Exception e) { Probe.Log("audio", "direct : pistes illisibles : " + e.Message); return -1; }
        }

        // Hors du fil d'interface, avant le démarrage : pistes de sous-titres du lecteur ; la langue
        // retenue pour la chaîne est reprise (wish : null ou "" = désactivés). Rend la piste prise.
        static int PickSubtitle(Player p, string wish, List<string> found, out bool unreadable)
        {
            unreadable = false;
            try
            {
                PlayerTrackInfo t = p.SubtitleTrackInfo;
                int n = t.GetCount();
                for (int i = 0; i < n; i++)
                {
                    string lang = null;
                    try { lang = t.GetLanguageCode(i); } catch (Exception) { }
                    found.Add(lang);
                }
                int pick = string.IsNullOrEmpty(wish) ? -1 : found.FindIndex(l => l != null && Languages.Same(l, wish));
                if (pick >= 0) t.Selected = pick;
                Probe.Log("subs", $"direct : {n} pistes de sous-titres [{string.Join(" ", found)}]" + (pick >= 0 ? $", piste {pick} reprise" : ""));
                return pick;
            }
            catch (Exception e) { unreadable = true; Probe.Log("subs", "direct : pistes illisibles : " + e.Message); return -1; }
        }

        // En HLS, la TV refuse de compter les pistes de sous-titres (« InvalidOperation », avant comme
        // après la première image, vu le 2026-12-10) ; en MPEG-TS elle les compte. Nouvel essai
        // après la première image, au cas où.
        void ReadSubtitles(Player p, int g)
        {
            Channel ch = Channel;
            subPicks.TryGetValue(ch?.Id ?? "", out string wish);
            var found = new List<string>();
            bool bad = false;
            On(() => PickSubtitle(p, wish, found, out bad)).ContinueWith(t => Post(() =>
            {
                if (g != gen || p != player || t.IsFaulted) return;
                SubLangs = found;
                SubSelected = t.Result;
                SubsUnreadable = bad;
                Changed?.Invoke();
            }));
        }

        void OnSubtitle(string text, int duration)
        {
            SubEvents++;
            if (SubEvents <= 3) Probe.Log("subs", $"direct : réplique {SubEvents} du lecteur, {text?.Length ?? 0} caractères, {duration} ms");
            if (SubSelected >= 0) Subtitle?.Invoke(text, duration);
        }

        // Vidéo lue par la TV (statistiques), relue hors du fil d'interface.
        void ReadVideo(Player p)
        {
            On(() =>
            {
                string v;
                try { VideoStreamProperties x = p.StreamInfo.GetVideoProperties(); v = VideoText(p, x.Size.Width, x.Size.Height, x.Fps, x.BitRate); }
                catch (Exception e) { v = e.Message; }
                Post(() => { if (p == player) VideoInfo = v; });
            });
        }

        static string VideoText(Player p, int w, int h, int fps, int bitrate)
        {
            string codec = "?";
            try { codec = p.StreamInfo.GetVideoCodec(); } catch (Exception) { }
            return $"{w}×{h}, {fps} i/s, {codec}" + (bitrate > 0 ? $", {bitrate / 1000000.0:0.0} Mb/s" : "");
        }

        // Position relue hors du fil d'interface : la vidéo avance = première image, puis
        // lecture rétablie (2 relevés de suite après une relance) ; figée 10 s = coupure.
        void Poll(Player p, int g)
        {
            if (polling) return;
            polling = true;
            On(() => p.GetPlayPosition()).ContinueWith(t => Post(() =>
            {
                polling = false;
                if (g != gen || p != player || t.IsFaulted) return;
                int pos = t.Result;
                long now = Probe.Now;
                bool moved = lastPos >= 0 && pos > lastPos;
                lastPos = pos;
                if (moved) { moves++; lastMoveAt = now; } else moves = 0;
                if (paused) lastMoveAt = now; // vidéo arrêtée volontairement
                if (moved && !IsShown)
                {
                    IsShown = true;
                    Probe.Log("live", $"image après {now - tOpen} ms");
                    FirstFrameMs = now - tOpen;
                    ReadVideo(p);
                    if (SubLangs.Count == 0) ReadSubtitles(p, g);
                    Shown?.Invoke();
                }
                if (!playing && moves >= (reopening ? ProgressChecks : 1)) Playing();
                if (poll != null && playing) poll.Interval = 1000;
                if (playing && now - lastMoveAt > StallLimit) Dropped("image figée");
            }));
        }

        // ---- Relance ----

        // Limite d'attente de l'ouverture : 20 s, 10 s pour une relance.
        void StartLimitTimer(int g)
        {
            StopTimer(ref limit);
            limit = new Timer((uint)(reopening ? ReopenLimit : StartLimit));
            limit.Tick += (s, e) =>
            {
                limit = null;
                Guard(() => { if (g == gen && !playing) Dropped(reopening ? "relance sans réponse" : "ne démarre pas"); });
                return false;
            };
            limit.Start();
        }

        void Playing()
        {
            if (reopening) Probe.Log("live", "lecture rétablie");
            playing = true;
            played = true;
            reopening = false;
            StopTimer(ref retry);
            StopTimer(ref limit);
            HideNotice();
            if (healthy == null)
            {
                healthy = new Timer(HealthyMs);
                healthy.Tick += (s, e) => { healthy = null; tries = 0; return false; };
                healthy.Start();
            }
        }

        void Dropped(string why)
        {
            if (Channel == null) return;
            long now = Probe.Now;
            if (now - reopenedAt < StaleMs) return; // fin de l'ancien flux, signalée après la relance
            StopTimer(ref retry);
            StopTimer(ref limit);
            StopTimer(ref healthy);
            Close(); // la connexion est rendue tout de suite (une seule autorisée)
            Drops++;
            LastDrop = why;
            if (tries == 0) since = now;
            int max = played ? Delays.Length : UnplayedTries;
            if (tries >= max || now - since > OutageLimit)
            {
                Source other = Sources.Find(s => s != Source);
                if (!triedOther && other != null)
                {
                    Probe.Log("live", $"{why} ; abandon de {Label(Source)} après {tries} relances, essai de {Label(other)}");
                    triedOther = true;
                    Source = other;
                    tries = 0;
                    played = false;
                    Changed?.Invoke();
                    Reopen();
                    return;
                }
                Probe.Log("live", $"{why} ; abandon après {tries} relances");
                EndOutage();
                Fail(why);
                return;
            }
            int delay = Delays[tries++];
            Probe.Log("live", $"{why} ; relance {tries} dans {delay} ms");
            if (notice == null && !noticeShown)
            {
                notice = new Timer(NoticeMs);
                notice.Tick += (s, e) => { notice = null; noticeShown = true; Guard(() => Reconnecting?.Invoke(true)); return false; };
                notice.Start();
            }
            retry = new Timer((uint)Math.Max(1, delay));
            retry.Tick += (s, e) => { retry = null; Guard(Reopen); return false; };
            retry.Start();
        }

        void Reopen()
        {
            if (Channel == null) return;
            Reopens++;
            reopening = true;
            reopenedAt = Probe.Now;
            if (Source == null) Load(Channel, gen); // la liste des liens n'était pas venue
            else Open(gen);
        }

        void HideNotice()
        {
            StopTimer(ref notice);
            if (!noticeShown) return;
            noticeShown = false;
            Reconnecting?.Invoke(false);
        }

        void EndOutage()
        {
            StopTimer(ref retry);
            StopTimer(ref limit);
            StopTimer(ref healthy);
            HideNotice();
            tries = 0;
            reopening = false;
        }

        static void StopTimer(ref Timer t)
        {
            t?.Stop();
            t = null;
        }

        // Abandon : le message d'erreur est à l'écran.
        void Fail(string text)
        {
            Probe.Log("live", (Channel != null ? "« " + Channel.Name + " » : " : "") + text);
            Close();
            HasFailed = true;
            Failed?.Invoke(text);
        }

        // Flux fermé ; la chaîne et ses liens restent connus.
        void Close()
        {
            gen++;
            IsShown = false;
            playing = false;
            paused = false;
            behind = 0;
            StopTimer(ref poll);
            Subtitle?.Invoke(null, 0);
            if (player != null) Release(player, done);
            player = null;
            done = null;
        }

        static bool Same(Rectangle a, Rectangle b) => a.X == b.X && a.Y == b.Y && a.Width == b.Width && a.Height == b.Height;

        Task On(Action a)
        {
            Task t = ops.ContinueWith(_ => a(), TaskScheduler.Default);
            ops = t;
            return t;
        }

        Task<T> On<T>(Func<T> a)
        {
            Task<T> t = ops.ContinueWith(_ => a(), TaskScheduler.Default);
            ops = t;
            return t;
        }

        void Release(Player p, TaskCompletionSource<bool> mine)
        {
            if (p == null) { mine?.TrySetResult(true); return; }
            On(() =>
            {
                try { p.Stop(); } catch (Exception) { }
                try { p.Unprepare(); } catch (Exception) { }
                try { p.Dispose(); } catch (Exception) { }
            }).ContinueWith(_ => mine?.TrySetResult(true), TaskScheduler.Default);
        }

        void Guard(Action a) => guard("Live", a);

        void Post(Action a) => ui.Post(_ => guard("Live", a), null);
    }
}
