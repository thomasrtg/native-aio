// TV en direct, étape 1 (cadrage validé par l'auteur le 2026-12-10) : écran des chaînes comme
// la vue « Canaux » de la version web (app/live-tv/page.tsx, features/live-tv/channel-list.tsx).
// - En haut : les pastilles « Favoris » et « Récentes » (étape 2, montrées seulement si elles ont
//   des chaînes, comme le web), « Toutes », puis le bouton des groupes de l'addon, qui ouvre la
//   boîte de choix commune (le web les met dans une liste à recherche quand ils ne tiennent pas
//   en pastilles : 344 groupes chez l'auteur).
//   L'écran s'ouvre toujours sur « Toutes » (choix de l'auteur ; le web rouvre le dernier groupe).
// - À gauche, la liste (Ui/ChannelList.cs), chargée par pages de 100, la suivante demandée à 20
//   lignes de la fin (CHANNEL_PAGE et BATCH du web) : le serveur de l'auteur a 24 490 chaînes.
// - À droite, l'aperçu : la chaîne lue dans un rectangle ; sans lecture, le logo de la chaîne
//   sélectionnée. Dessous, le détail de la chaîne sélectionnée, qui suit la sélection après
//   150 ms (DETAILS_DELAY_MS du web), le bouton cœur (Droite depuis la liste ; favori sur le
//   serveur, comme le bouton du détail du web), puis l'état de la lecture.
//   Étape 3a (ChannelDetails du web) : pour une chaîne qui a un programme, à gauche le programme
//   en cours (titre, heures et temps restant, barre, résumé sur 2 lignes) puis le cœur, à droite
//   « Plus tard » (4 programmes suivants) puis l'état ; relu toutes les 30 s.
// Chaînes récentes (étape 2) : retenues quand leur lecture démarre à la demande (OK, CH+ / CH-,
// panneau Canaux, carte de l'accueil ou de la recherche) ou passe en plein écran ; pas quand
// elle se lance d'elle-même dans l'aperçu (le web les retient au démarrage de la lecture, mais
// n'a pas ce lancement automatique). Ouvert depuis une carte : la chaîne en plein écran, Retour
// mène à l'écran des chaînes.
// Touches : Haut/Bas déplacent la sélection ; une chaîne où la sélection s'arrête 0,5 s se lance
// d'elle-même dans l'aperçu (demande de l'auteur, 2026-12-10) ; OK l'agrandit à tout l'écran
// (même lecture, sans rouvrir le flux ; lancée d'abord si elle ne l'est pas) ; Retour la remet
// dans l'aperçu. CH+ / CH- : chaîne suivante ou précédente de la liste (pas Haut/Bas, choix de
// l'auteur). Un seul flux ouvert à la fois (Ui/LiveVideo.cs).
// Plein écran (bandeau du direct du web, features/player/live.tsx) : une flèche ou OK montre le
// bandeau (logo, « EN DIRECT », numéro et nom, programme et son avancement s'il est connu) et les
// boutons : à gauche Lecture/Pause et Chaîne précédente (étape 2), à droite Canaux, Favori
// (étape 2), Versions, Audio, Sous-titres et Statistiques (ordre du lecteur) ; caché après 3 s sans
// touche (Theme.ControlsMs, comme le lecteur) sauf en pause, montré aussi à l'entrée en plein
// écran et à chaque changement de chaîne.
// Étape 2 : la touche Lecture/Pause ou le bouton met la chaîne en pause ; la pastille devient
// alors « Revenir au direct » suivie du retard (LiveBar du web), atteinte par Haut depuis les
// boutons, et OK y rouvre la chaîne au direct. Chaîne précédente : la dernière regardée en plein
// écran avant celle-ci (previousChannel du web, qui la propose dans le panneau Canaux ; ici un
// bouton de la rangée, choix de l'auteur), gardée jusqu'à la fermeture de l'application.
// Réouverture : l'écran se place dans « Toutes » sur la dernière chaîne regardée (la première des
// récentes, gardée sur la TV), cherchée sur 20 pages au plus comme le web, et l'y lance dans
// l'aperçu après 0,5 s (choix de l'auteur). Canaux ouvre la liste du groupe dans un panneau à droite
// (ChannelsSheet du web, demande de l'auteur) ; les autres, la boîte de choix commune.
// Sous-titres (pistes du flux) au style des réglages, en plein écran seulement, remontés quand le
// bandeau est là (comme le lecteur) ; statistiques en haut à gauche, relues chaque seconde.
// « Reconnexion… » pendant une relance de plus de 2 s ; après un abandon, message d'erreur en
// plein écran (OK réessaie, Retour revient à la liste).
// Étape 3b : vue « Guide » (grille des programmes), dans Screens/LiveScreenGuide.cs.
// La vidéo passe sous la fenêtre : la fenêtre est transparente tant que l'écran se voit, et le
// fond de l'écran est fait de quatre bandes autour du rectangle de la vidéo (comme l'accueil).
using System;
using System.Collections.Generic;
using System.Globalization;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using NativeAIO.Core;
using NativeAIO.Ui;
using Size = Tizen.NUI.Size;
using Item = NativeAIO.Core.Item;
using Rectangle = Tizen.Multimedia.Rectangle;

namespace NativeAIO.Screens
{
    partial class LiveScreen : Screen
    {
        const int X = 96, TopY = 60, TitleH = 56, CtrlY = TopY + TitleH + 24, CtrlH = 44;
        // Seconde ligne de pastilles (Guide, Chaînes, jour ; étape 3b, demande de l'auteur) sous la première.
        const int Ctrl2Y = CtrlY + CtrlH + 12, ListY = Ctrl2Y + CtrlH + 32;
        const int ListW = 744, Visible = 8, Batch = 20;
        const int VX = X + ListW + 48, VY = ListY, VW = 1920 - VX - 96, VH = VW * 9 / 16;
        const int InfoY = VY + VH + 24, GroupMaxW = 640, DetailsMs = 150, RestMs = 500, BigLogoW = 360, BigLogoH = 200;
        // Plein écran : marges et boutons du lecteur (PlayerScreen).
        const int M = 60, BarY = 968, BtnY = 998, BtnD = 52, BtnIcon = 30, OsdMs = Theme.ControlsMs, MenuW = 380, StatsW = 340;
        const int SubH = 480, SubLiftPct = 19; // comme le lecteur
        const int OLogoW = 112, OLogoH = 64, OLogoY = 872, OTextX = M + OLogoW + 20;
        const int SheetW = 680, SheetX = 1920 - SheetW, SheetListY = 104, SheetRows = 10;
        const int HeartD = 56, HeartIcon = 26; // bouton cœur sous l'aperçu (boutons ronds de la page d'un titre)
        // Étape 3a, chaîne qui a un programme : à gauche le programme en cours, à droite « Plus tard ».
        const int LeftW = 540, RightX = VX + LeftW + 40, RightW = VX + VW - RightX, Later = 4, LaterH = 32, LaterTimeW = 72;
        const int OverviewChars = 160; // 2 lignes de 15 pt sur 540 px (~6,2 px par caractère, LECONS.md)
        const int ClockMs = 30000;     // programme relu toutes les 30 s (useNow du web)
        const string GroupsSlot = "groups"; // bouton des groupes dans la ligne des pastilles

        const int SeekPages = 20; // NUMBER_PAGES du web
        // Boutons du plein écran : PlayBtn et PrevBtn à gauche (LeftButtons), les autres à droite.
        const int PlayBtn = 0, PrevBtn = 1, ChannelsBtn = 2, FavBtn = 3, LeftButtons = 2;
        static readonly string[] BtnIcons = { "pause", "previous", "nav_tv", "heart", "layers", "audio", "captions", "stats" };
        static readonly string[] BtnTips = { null, "live.previous", "live.channels", "live.favourite", "live.versions", "player.audio", "player.subtitles", "player.stats_title" };
        static readonly string[] MenuKinds = { null, null, null, null, "versions", "audio", "subs", "stats" };
        static readonly Color IconRest = Theme.White(0.85f);
        static readonly Color LiveRed = new Color(0.863f, 0.149f, 0.149f, 1f); // bg-red-600 du web

        // Chaînes d'un groupe, chargées page après page.
        class Lineup
        {
            public string Id; // "" : toutes ; LiveTv.Favorites, LiveTv.Recent ; sinon un groupe du serveur
            public string Sig; // récentes : liste retenue au chargement
            public readonly List<Channel> Items = new List<Channel>();
            public int Total = -1;
            public bool Loading, Failed;
        }

        View root, pane, frame, favBtn, recBtn, allBtn, groupBtn, heartBox;
        View[] bands;
        TextLabel favText, recText, allText, groupText, heartHint;
        ImageView heartImg;
        string heartIcon = "heart", fullHeartIcon = "heart";
        ImageView bigLogo;
        Guarded guard;
        Picker picker;
        ChannelList list;
        TextLabel title, message, hint, detLine, detTitle, state;
        LiveVideo video;
        readonly Dictionary<string, Lineup> lineups = new Dictionary<string, Lineup>();
        List<Item> groups = new List<Item>();
        Lineup cur;
        Timer details, rest, clock;
        TextLabel pTimes, pOverview, laterLabel;
        View pBar, pBarFill;
        readonly TextLabel[] laterTime = new TextLabel[Later], laterName = new TextLabel[Later];
        string scheduleFor; // chaîne dont les programmes sont demandés
        bool progShown;     // disposition « programme » sous l'aperçu
        Channel resume;  // chaîne à rouvrir au retour de l'arrière-plan
        Channel start;   // chaîne à lancer en plein écran à l'ouverture (carte de l'accueil, recherche)
        string bigFor;   // chaîne dont le grand logo est demandé
        string group = "";     // groupe affiché ("" : toutes)
        string ctrlSlot = "";  // pastille regardée : un groupe propre, "" (toutes) ou GroupsSlot
        string noteFor;  // chaîne à retenir dans les récentes quand sa lecture démarre
        string seekId;   // dernière chaîne regardée, cherchée dans « Toutes » à l'ouverture
        int seekPages;   // pages lues pour la trouver
        int favCount;    // chaînes favorites sur le serveur
        bool inList, inSidebar, full, onHeart, toggling;

        // Plein écran.
        View osd, oLogoBox, pill, pillDot, oBar, oBarFill, tip, sheet, noticeBox, errBox;
        ImageView oLogo;
        TextLabel pillText, oBehind, oName, oProg, oTimes, tipLabel, noticeText, errTitle, errHint;
        readonly View[] btnBox = new View[8];
        readonly ImageView[] btnImg = new ImageView[8];
        string playIcon = "pause";
        Timer behindTick; // retard relu chaque seconde tant que le bandeau est là
        SubtitleLook subtitle;
        TextLabel stats;
        Animation liftAnim;
        Timer subHide, statsTimer;
        int statsPage; // 0 : désactivées, 1 : lecture, 2 : relance, 3 : pistes
        bool lifted;
        ChannelList sheetList;
        Animation osdAnim, sheetAnim;
        Timer osdHide;
        string oLogoFor, menuKind; // menuKind : "versions", "audio", "subs", "stats" ou null
        int btnFocus;
        bool osdOn, sheetOn, errOn, onPill; // onPill : « Revenir au direct » regardé

        // Chaîne précédente : la dernière regardée en plein écran avant celle en cours (session).
        static Channel watched, previous;
        static string watchedUser;
        Channel PrevChannel => previous != null && previous.Id != PlayingId && watchedUser == Session.UserId ? previous : null;

        List<Channel> Channels => cur?.Items ?? new List<Channel>();
        int Focus => guideOn ? guide?.Focus ?? 0 : list?.Focus ?? 0;
        Channel Selected => Focus >= 0 && Focus < Channels.Count ? Channels[Focus] : null;
        int GroupPick => groups.FindIndex(g => g.Id == group);

        public LiveScreen(Channel start = null) { this.start = start; }
        string PlayingId => video?.Channel?.Id ?? resume?.Id;

        public override string SidebarSection => full ? null : "live";

        static Rectangle Whole => new Rectangle(0, 0, 1920, 1080);
        static string Icon(string name) => Tizen.Applications.Application.Current.DirectoryInfo.Resource + "icons/" + name + ".png";

        protected override View Build()
        {
            root = new View { Size = new Size(1920, 1080) };
            guard = new Guarded(root);
            bands = new View[4];
            for (int i = 0; i < 4; i++) { bands[i] = new View { BackgroundColor = App.Background }; root.Add(bands[i]); }
            PlaceBands(Small);

            pane = new View { Size = new Size(1920, 1080) };
            root.Add(pane);
            title = new TextLabel { Position = new Position(X, TopY), Size = new Size(1200, TitleH), PointSize = Theme.SizeTitle, TextColor = Color.White, VerticalAlignment = VerticalAlignment.Bottom };
            pane.Add(title);
            favBtn = Capsule(out favText);
            recBtn = Capsule(out recText);
            allBtn = Capsule(out allText);
            groupBtn = Capsule(out groupText);
            pane.Add(favBtn);
            pane.Add(recBtn);
            pane.Add(allBtn);
            pane.Add(groupBtn);
            listPane = new View { Size = new Size(1920, 1080) };
            pane.Add(listPane);

            list = new ChannelList(listPane, X, ListY, ListW, Visible, () => Channels, () => cur?.Total ?? 0, () => PlayingId, Guard);
            message = new TextLabel { Position = new Position(X, ListY + 10), Size = new Size(ListW, 100), PointSize = Theme.SizeBody, MultiLine = true, TextColor = Theme.Grey };
            pane.Add(message);

            // Aperçu : uni avec le logo de la chaîne sélectionnée tant que la vidéo ne se voit pas.
            frame = new View { Position = new Position(VX, VY), Size = new Size(VW, VH), BackgroundColor = Theme.Placeholder }.Rounded(Theme.RadiusLarge);
            hint = new TextLabel { Position = new Position(0, VH - 72), Size = new Size(VW, 40), PointSize = Theme.SizeBody, TextColor = Theme.Grey, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            frame.Add(hint);
            pane.Add(frame);
            // Coins arrondis par-dessus la vidéo, qui passe à angles droits sous la fenêtre
            // (charte : toutes les images arrondies) : pièces de 12 px à la couleur du fond, au
            // quart de cercle transparent (tools/corners.mjs). Cachés en plein écran avec le reste.
            string dir = Tizen.Applications.Application.Current.DirectoryInfo.Resource + "images/";
            int r = Theme.RadiusLarge;
            string[] cornerNames = { "tl", "tr", "bl", "br" };
            for (int i = 0; i < 4; i++)
            {
                corners[i] = new ImageView(dir + "corner12_" + cornerNames[i] + ".png") { Size = new Size(r, r), Color = App.Background };
                pane.Add(corners[i]);
            }
            detLine = new TextLabel { Position = new Position(VX, InfoY), Size = new Size(VW, 28), PointSize = Theme.SizeInfo, TextColor = Theme.Grey, Ellipsis = true };
            listPane.Add(detLine);
            detTitle = new TextLabel { Position = new Position(VX, InfoY + 30), Size = new Size(VW, 44), PointSize = 22, TextColor = Color.White, Ellipsis = true };
            listPane.Add(detTitle);
            // Bouton cœur : rond, blanc à 16 % au repos, blanc regardé (icône foncée ; cœur plein
            // rouge), son nom à droite quand il est regardé (comme la page d'un titre).
            heartBox = new View { Position = new Position(VX, InfoY + 84), Size = new Size(HeartD, HeartD) }.Rounded(HeartD / 2);
            heartImg = new ImageView(Icon("heart")) { Position = new Position((HeartD - HeartIcon) / 2, (HeartD - HeartIcon) / 2), Size = new Size(HeartIcon, HeartIcon) };
            heartBox.Add(heartImg);
            heartBox.Hide();
            listPane.Add(heartBox);
            heartHint = new TextLabel { Position = new Position(VX + HeartD + 16, InfoY + 84), Size = new Size(VW - HeartD - 16, HeartD), PointSize = Theme.SizeBody, TextColor = Theme.Grey, VerticalAlignment = VerticalAlignment.Center, Ellipsis = true };
            heartHint.Hide();
            listPane.Add(heartHint);
            state = new TextLabel { Position = new Position(VX, InfoY + 156), Size = new Size(VW, 32), PointSize = Theme.SizeBody, TextColor = Theme.Grey, Ellipsis = true };
            pane.Add(state);
            BuildProgramme();
            BuildGuide();

            BuildSubtitles();
            BuildOsd();
            BuildSheet();
            BuildMessages();

            picker = new Picker();
            root.Add(picker.View);

            video = new LiveVideo(Guard) { Shown = VideoShown, Failed = VideoFailed, Reconnecting = VideoReconnecting, Changed = VideoChanged, Subtitle = VideoSubtitle };
            LoadGroups();
            LoadFavCount();
            List<string> rec = LiveTv.RecentIds();
            seekId = start?.Id ?? (rec.Count > 0 ? rec[0] : null);
            ApplyPanes();
            Choose("");
            return root;
        }

        static View Capsule(out TextLabel text)
        {
            var v = new View { Size = new Size(120, CtrlH) }.Rounded(CtrlH / 2f);
            text = new TextLabel { Size = new Size(120, CtrlH), PointSize = Theme.SizeBody, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Ellipsis = true };
            v.Add(text);
            return v;
        }

        public override void ApplyTexts()
        {
            title.Text = Lang.T("live.title");
            PaintPill();
            noticeText.Text = Lang.T("live.reconnecting");
            errTitle.Text = Lang.T("live.failed_full");
            errHint.Text = Lang.T("live.failed_hint");
            sheetTitle.Text = Lang.T("live.channels").ToUpper(CultureInfo.CurrentCulture);
            PaintControls();
            ShowState();
            ShowDetails();
            PlaceNotice();
        }

        void Guard(string where, Action run) => guard.Run(where, run);

        // ---- Données ----

        async void LoadGroups()
        {
            try
            {
                List<Item> l = await LiveTv.Groups();
                Guard("Groups", () => { if (Closed) return; groups = l; Probe.Log("live", l.Count + " groupes"); PaintControls(); });
            }
            catch (Exception e) { Probe.Log("live", "groupes : " + e.Message); }
        }

        async void LoadFavCount()
        {
            try
            {
                int n = await LiveTv.FavoriteCount();
                Guard("FavCount", () => { if (Closed) return; favCount = n; Probe.Log("live", n + " favorites"); PaintControls(); });
            }
            catch (Exception e) { Probe.Log("live", "favorites : " + e.Message); }
        }

        static string RecentSig() => string.Join(",", LiveTv.RecentIds());

        // Groupe choisi ("" : toutes) : liste gardée, sinon première page demandée. Récentes :
        // redemandées si elles ont changé depuis.
        void Choose(string id)
        {
            group = id;
            if (id == LiveTv.Recent && lineups.TryGetValue(id, out Lineup old) && !old.Loading && old.Sig != RecentSig()) lineups.Remove(id);
            if (!lineups.TryGetValue(id, out Lineup l)) lineups[id] = l = new Lineup { Id = id };
            cur = l;
            PaintControls();
            Show();
            if (l.Total < 0 && !l.Loading) More(l);
        }

        // Page suivante du groupe.
        async void More(Lineup l)
        {
            if (l.Loading || (l.Total >= 0 && l.Items.Count >= l.Total)) return;
            l.Loading = true;
            l.Failed = false;
            if (l == cur) ShowState();
            long t0 = Probe.Now;
            int start = l.Items.Count;
            try
            {
                ChannelsResult r;
                if (l.Id == LiveTv.Recent)
                {
                    l.Sig = RecentSig();
                    List<Channel> rc = await LiveTv.RecentChannels();
                    r = new ChannelsResult { Items = rc.ToArray(), TotalRecordCount = rc.Count };
                }
                else r = await LiveTv.Channels(l.Id.Length == 0 ? null : l.Id, start);
                Guard("Channels", () =>
                {
                    l.Loading = false;
                    Channel[] items = r?.Items ?? new Channel[0];
                    foreach (Channel c in items) if (c?.Id != null) l.Items.Add(c);
                    // Fin de la liste : page incomplète, ou total atteint.
                    l.Total = items.Length < LiveTv.Page ? l.Items.Count : Math.Max(r.TotalRecordCount, l.Items.Count);
                    Probe.Log("live", $"chaînes {start}-{l.Items.Count} sur {l.Total} en {Probe.Now - t0} ms");
                    if (Closed) return;
                    if (start == 0) CheckGuide(l);
                    if (l != cur) return;
                    if (start == 0) Show();
                    else { RowsGrew(); if (sheetOn) sheetList.Grew(); ShowState(); }
                    if (Seek(l)) return;
                    NearEnd();
                });
            }
            catch (Exception e)
            {
                Probe.Log("live", "chaînes : " + e.Message);
                Guard("Channels", () => { l.Loading = false; l.Failed = true; if (!Closed && l == cur) ShowState(); });
            }
        }

        // Réouverture sur la dernière chaîne regardée (lastChannelId du web) : cherchée dans
        // « Toutes » page après page, 20 pages au plus ; trouvée, la sélection s'y pose et la chaîne
        // se lance dans l'aperçu après 0,5 s. Une touche pressée entre-temps arrête la recherche.
        // Rend true si une page de plus est demandée.
        bool Seek(Lineup l)
        {
            if (seekId == null || l.Id.Length != 0) return false;
            int i = l.Items.FindIndex(c => c.Id == seekId);
            seekPages++;
            if (i < 0)
            {
                if (seekPages < SeekPages && l.Items.Count < l.Total) { More(l); return true; }
                Probe.Log("live", $"dernière chaîne absente des {l.Items.Count} premières");
                seekId = null;
                return false;
            }
            seekId = null;
            Probe.Log("live", $"dernière chaîne retrouvée ligne {i + 1} ({seekPages} pages)");
            ResetRows(i);
            if (!inSidebar && !picker.IsOpen) { inList = true; onHeart = false; }
            Paint(false);
            DetailsSoon(true);
            if (!full && inList) RestSoon();
            return false;
        }

        // À 20 lignes de la fin de ce qui est chargé (liste ou panneau Canaux) : page suivante.
        void NearEnd()
        {
            if (cur == null) return;
            int at = sheetOn ? sheetList.Focus : Focus;
            if (at >= cur.Items.Count - Batch) More(cur);
        }

        // Liste du groupe en cours : sélection sur la chaîne lue si elle y est, sinon en haut.
        void Show()
        {
            int playing = PlayingIndex();
            ResetRows(playing >= 0 ? playing : 0);
            if (Channels.Count == 0 && inList) inList = onHeart = false;
            ShowState();
            Paint(false);
            DetailsSoon(true);
        }

        int PlayingIndex()
        {
            string id = PlayingId;
            return id == null ? -1 : Channels.FindIndex(c => c.Id == id);
        }

        void ShowState()
        {
            if (message == null || cur == null) return;
            bool empty = Channels.Count == 0;
            string text = !empty ? null : cur.Failed ? Lang.T("live.error") : cur.Loading || cur.Total < 0 ? Lang.T("live.loading") : Lang.T("live.empty");
            message.Text = text ?? "";
            message.TextColor = cur.Failed ? Theme.Error : Theme.Grey;
            if (text == null) message.Hide(); else message.Show();
            if (!guideOn) list.ShowRail();
        }

        // ---- Pastilles et bouton des groupes ----

        // Pastilles montrées, dans l'ordre du web : Favoris et Récentes s'il y en a, Toutes, groupes.
        List<string> Slots()
        {
            var l = new List<string>();
            if (favCount > 0 || group == LiveTv.Favorites) l.Add(LiveTv.Favorites);
            if (LiveTv.RecentIds().Count > 0 || group == LiveTv.Recent) l.Add(LiveTv.Recent);
            l.Add("");
            if (groups.Count > 0) l.Add(GroupsSlot);
            return l;
        }

        void PaintControls()
        {
            if (allText == null) return;
            favText.Text = Lang.T("live.favourites");
            recText.Text = Lang.T("live.recent");
            allText.Text = Lang.T("live.all");
            int gp = GroupPick;
            groupText.Text = gp >= 0 ? groups[gp].Name ?? "" : Lang.T("live.groups");
            List<string> slots = Slots();
            if (!slots.Contains(ctrlSlot) && !ViewSlots().Contains(ctrlSlot)) ctrlSlot = "";
            int x = X;
            foreach (var (key, box, text, max) in new[] { (LiveTv.Favorites, favBtn, favText, 400), (LiveTv.Recent, recBtn, recText, 400), ("", allBtn, allText, 400), (GroupsSlot, groupBtn, groupText, GroupMaxW) })
            {
                if (!slots.Contains(key)) { box.Hide(); continue; }
                int w = Width(text, key == GroupsSlot ? 140 : 110, max);
                box.Position = new Position(x, CtrlY);
                Paint(box, text, w, ctrlSlot == key, key == GroupsSlot ? gp >= 0 : key == group);
                box.Show();
                x += w + 16;
            }
            PaintViewPills();
        }

        static int Width(TextLabel t, int min, int max)
        {
            float w = t.NaturalSize2D.Width;
            if (w <= 0) w = Lang.Len(t.Text) * 12;
            return Math.Max(min, Math.Min(max, (int)w + 44));
        }

        // Regardé : fond blanc, texte foncé ; choix en cours : blanc à 24 % ; sinon 8 %.
        void Paint(View box, TextLabel text, int w, bool cursor, bool chosen)
        {
            bool on = cursor && !inList && !inSidebar && !full;
            box.Size = new Size(w, CtrlH);
            text.Size = new Size(w - 24, CtrlH);
            text.PositionX = 12;
            box.BackgroundColor = on ? Color.White : chosen ? Theme.Chosen : Theme.Surface;
            text.TextColor = on ? Theme.Ink : chosen ? Color.White : Theme.Text;
        }

        void OpenGroups()
        {
            var names = new List<string>(groups.Count);
            foreach (Item g in groups) names.Add(g.Name ?? "");
            float x = groupBtn.PositionX;
            picker.Open(names, Math.Max(0, GroupPick), x, 720, CtrlY, CtrlY + CtrlH, i => Guard("Group", () =>
            {
                if (i < 0 || i >= groups.Count) return;
                if (groups[i].Id != group) Choose(groups[i].Id);
            }));
        }

        // ---- Focus de la liste ----

        void Paint(bool slide)
        {
            PaintControls();
            bool on = inList && !onHeart && !inSidebar && !full;
            if (guideOn) guide.Paint(on); else list.Paint(on, slide);
            PaintHeart();
        }

        // Bouton cœur de la chaîne sélectionnée.
        void PaintHeart()
        {
            if (heartBox == null) return;
            Channel c = Selected;
            if (c == null) { heartBox.Hide(); heartHint.Hide(); return; }
            bool fav = LiveTv.IsFavorite(c), on = onHeart && inList && !inSidebar && !full;
            string icon = fav ? "heart_solid" : "heart";
            if (icon != heartIcon) { heartIcon = icon; heartImg.ResourceUrl = Icon(icon); }
            heartBox.BackgroundColor = on ? Color.White : Theme.Marked;
            heartImg.Color = fav || !on ? Color.White : Theme.Ink;
            heartHint.Text = Lang.T(fav ? "live.unfavourite" : "live.favourite");
            heartBox.Show();
            if (on) heartHint.Show(); else heartHint.Hide();
        }

        // Ajoute ou retire la chaîne des favorites (sur le serveur) ; listes, pastille « Favoris »,
        // cœurs et bouton du plein écran remis à jour.
        async void ToggleFavorite(Channel c)
        {
            if (c?.Id == null || toggling) { App.Current.KeyIgnored(); return; }
            toggling = true;
            bool was = LiveTv.IsFavorite(c);
            string id = c.Id;
            bool now;
            try { now = await LiveTv.SetFavorite(id, !was); }
            catch (Exception e)
            {
                Probe.Log("live", "favori : " + e.Message);
                Guard("Favorite", () =>
                {
                    toggling = false;
                    if (Closed || full) return;
                    state.TextColor = Theme.Error;
                    state.Text = Lang.T("live.favourite_failed");
                });
                return;
            }
            Guard("Favorite", () =>
            {
                toggling = false;
                if (Closed) return;
                Probe.Log("live", (now ? "favorite ajoutée : " : "favorite retirée : ") + c.Name);
                void Mark(Channel x)
                {
                    if (x?.Id != id) return;
                    if (x.UserData == null) x.UserData = new UserItemData();
                    x.UserData.IsFavorite = now;
                }
                foreach (Lineup l in lineups.Values) foreach (Channel x in l.Items) Mark(x);
                Mark(c);
                Mark(video.Channel);
                Mark(resume);
                Mark(watched);
                Mark(previous);
                if (now != was) favCount = Math.Max(0, favCount + (now ? 1 : -1));
                // Liste des favorites redemandée la prochaine fois, sauf si elle est affichée.
                if (lineups.TryGetValue(LiveTv.Favorites, out Lineup f) && f != cur) lineups.Remove(LiveTv.Favorites);
                list.Redo();
                if (sheetOn) sheetList.Redo();
                Paint(false);
                if (full && osdOn) PaintButtons();
            });
        }

        void MoveFocus(int next, bool slide = true)
        {
            if (Channels.Count == 0) return;
            if (!RowsMove(next, slide)) { if (slide) App.Current.KeyIgnored(); return; }
            DetailsSoon(false);
            RestSoon();
            NearEnd();
        }

        // Arrêt de 0,5 s sur une chaîne de la liste : elle se lance dans l'aperçu (l'ancien flux
        // est fermé avant : une seule connexion).
        void RestSoon()
        {
            rest?.Stop();
            rest = new Timer(RestMs);
            rest.Tick += (s, e) =>
            {
                rest = null;
                Guard("Rest", () =>
                {
                    if (Closed || full || !inList || inSidebar || picker.IsOpen || Focus < 0 || Focus >= Channels.Count) return;
                    Channel c = Channels[Focus];
                    if (c.Id != video.Channel?.Id) Play(c);
                });
                return false;
            };
            rest.Start();
        }

        public override void OnSidebar(bool focused)
        {
            inSidebar = focused;
            Paint(false);
        }

        // ---- Détail de la chaîne sélectionnée ----

        // Le détail suit la sélection une fois qu'elle s'arrête (150 ms, comme le web).
        void DetailsSoon(bool now)
        {
            details?.Stop();
            if (now) { details = null; ShowDetails(); return; }
            details = new Timer(DetailsMs);
            details.Tick += (s, e) => { details = null; Guard("Details", ShowDetails); return false; };
            details.Start();
        }

        void ShowDetails()
        {
            if (detLine == null) return;
            Channel c = Selected;
            PaintHeart();
            if (guideOn) { PaintGuidePanel(c); BigLogo(c); hint.Text = Lang.T("live.hint"); return; }
            if (c == null) { detLine.Text = detTitle.Text = ""; PaintProgramme(null); BigLogo(null); return; }
            string num = LiveTv.NumberOf(c);
            detLine.Text = (num.Length > 0 ? num + " · " : "") + (c.Name ?? "");
            PaintProgramme(c);
            LoadSchedule(c);
            BigLogo(c);
            hint.Text = Lang.T("live.hint");
        }

        // ---- Programmes de la chaîne sélectionnée (étape 3a, ChannelDetails du web) ----

        void BuildProgramme()
        {
            pTimes = new TextLabel { Position = new Position(VX, InfoY + 76), Size = new Size(LeftW, 26), PointSize = Theme.SizeInfo, TextColor = Theme.Grey, Ellipsis = true };
            pBar = new View { Position = new Position(VX, InfoY + 108), Size = new Size(LeftW, 4), BackgroundColor = Theme.White(0.2f) }.Rounded(2);
            pBarFill = new View { Size = new Size(0, 4), BackgroundColor = Color.White }.Rounded(2);
            pBar.Add(pBarFill);
            pOverview = new TextLabel { Position = new Position(VX, InfoY + 122), Size = new Size(LeftW, 48), PointSize = Theme.SizeInfo, TextColor = Theme.Soft, MultiLine = true };
            laterLabel = new TextLabel { Position = new Position(RightX, InfoY + 36), Size = new Size(RightW, 20), PointSize = Theme.SizeSmall, TextColor = Theme.Grey, Text = Lang.T("live.later").ToUpper(CultureInfo.CurrentCulture) };
            foreach (View v in new View[] { pTimes, pBar, pOverview, laterLabel }) { v.Hide(); listPane.Add(v); }
            for (int i = 0; i < Later; i++)
            {
                int y = InfoY + 62 + i * LaterH;
                laterTime[i] = new TextLabel { Position = new Position(RightX, y), Size = new Size(LaterTimeW, LaterH), PointSize = Theme.SizeInfo, TextColor = Theme.Grey };
                laterName[i] = new TextLabel { Position = new Position(RightX + LaterTimeW, y), Size = new Size(RightW - LaterTimeW, LaterH), PointSize = Theme.SizeInfo, TextColor = Color.White, Ellipsis = true };
                laterTime[i].Hide();
                laterName[i].Hide();
                listPane.Add(laterTime[i]);
                listPane.Add(laterName[i]);
            }
            clock = new Timer(ClockMs);
            clock.Tick += (s, e) =>
            {
                Guard("Clock", () =>
                {
                    if (Closed || full) return;
                    if (guideOn) { guide.Tick(); PaintGuidePanel(Selected); }
                    else if (Selected != null) { PaintProgramme(Selected); LoadSchedule(Selected); }
                });
                return !Closed;
            };
            clock.Start();
        }

        // Programmes des 6 heures qui viennent, demandés seulement pour une chaîne dont la liste
        // donne un programme en cours (chez l'auteur, les autres n'ont pas de guide).
        async void LoadSchedule(Channel c)
        {
            if (c?.Id == null || c.CurrentProgram == null || LiveTv.Schedule(c.Id) != null || scheduleFor == c.Id) return;
            string want = c.Id;
            scheduleFor = want;
            long t0 = Probe.Now;
            try
            {
                List<LiveProgram> l = await LiveTv.LoadSchedule(want);
                Guard("Schedule", () =>
                {
                    if (scheduleFor == want) scheduleFor = null;
                    Probe.Log("live", $"programmes de {c.Name} : {l.Count} en {Probe.Now - t0} ms");
                    if (Closed || Selected?.Id != want) return;
                    PaintProgramme(Selected);
                });
            }
            catch (Exception e)
            {
                if (scheduleFor == want) scheduleFor = null;
                Probe.Log("live", "programmes : " + e.Message);
            }
        }

        // Sans programme : titre = nom de la chaîne, cœur et état à leur place de l'étape 1.
        // Avec : titre, heures et temps restant, barre, résumé, cœur dessous ; « Plus tard » à droite.
        void PaintProgramme(Channel c)
        {
            if (guideOn) return; // vue Guide : PaintGuidePanel
            DateTime now = DateTime.Now;
            LiveProgram cur = LiveTv.Airing(c, now);
            bool prog = cur != null;
            detTitle.Text = prog ? cur.Name : c?.Name ?? "";
            if (prog)
            {
                string times = "";
                if (LiveTv.Times(cur, out DateTime start, out DateTime end))
                {
                    times = start.ToString("HH:mm") + " – " + end.ToString("HH:mm");
                    string left = Library.Duration((end - now).Ticks);
                    if (left != null) times += " · " + Lang.T("time.left", left);
                    double share = Math.Max(0, Math.Min(1, (now - start).TotalMilliseconds / (end - start).TotalMilliseconds));
                    pBarFill.SizeWidth = (float)(LeftW * share);
                    pBar.Show();
                }
                else pBar.Hide();
                pTimes.Text = times;
                pOverview.Text = Pictures.Cut(cur.Overview?.Replace('\n', ' ').Trim() ?? "", OverviewChars);
            }
            // Plus tard : les 4 programmes suivants (LATER du web).
            int n = 0;
            List<LiveProgram> list = prog ? LiveTv.Schedule(c.Id) : null;
            if (list != null)
                foreach (LiveProgram p in list)
                {
                    if (n == Later) break;
                    if (!LiveTv.Times(p, out DateTime s, out DateTime _) || s <= now) continue;
                    laterTime[n].Text = s.ToString("HH:mm");
                    laterName[n].Text = p.Name;
                    laterTime[n].Show();
                    laterName[n].Show();
                    n++;
                }
            for (int i = n; i < Later; i++) { laterTime[i].Hide(); laterName[i].Hide(); }
            if (n > 0) laterLabel.Show(); else laterLabel.Hide();
            if (prog) { pTimes.Show(); pOverview.Show(); }
            else { pTimes.Hide(); pBar.Hide(); pOverview.Hide(); }
            if (prog == progShown && !relayout) return;
            progShown = prog;
            relayout = false;
            detTitle.SizeWidth = prog ? LeftW : VW;
            heartBox.PositionY = heartHint.PositionY = InfoY + (prog ? 184 : 84);
            heartHint.SizeWidth = (prog ? LeftW : VW) - HeartD - 16;
            state.Position = prog ? new Position(RightX, InfoY + 196) : new Position(VX, InfoY + 156);
            state.SizeWidth = prog ? RightW : VW;
        }

        // Aperçu sans vidéo : grand logo de la chaîne sélectionnée.
        void BigLogo(Channel c)
        {
            if (c?.Id == bigFor) return;
            bigFor = c?.Id;
            if (bigLogo != null) { bigLogo.Unparent(); bigLogo.Dispose(); bigLogo = null; }
            string url = c == null ? null : LiveTv.Logo(c, BigLogoW);
            if (url == null) return;
            string want = c.Id;
            ImageCache.Request(url, () => Closed || bigFor != want ? int.MaxValue : 0, path => Guard("BigLogo", () =>
            {
                if (Closed || bigFor != want || path == null) return;
                Rectangle fr = Small;
                ImageView v = guideOn ? ChannelList.Fit(path, 240, 120) : ChannelList.Fit(path, BigLogoW, BigLogoH);
                if (v == null) return;
                int below = guideOn ? 52 : 72;
                v.Position = new Position((fr.Width - v.Size.Width) / 2, (fr.Height - below - v.Size.Height) / 2 + 12);
                if (bigLogo != null) { bigLogo.Unparent(); bigLogo.Dispose(); }
                bigLogo = v;
                frame.Add(v);
            }));
        }

        // ---- Touches ----

        public override bool OnKey(string key)
        {
            bool done = true;
            Guard("Key " + key, () =>
            {
                seekId = null; // quelqu'un est là : la sélection n'est plus déplacée
                if (picker.IsOpen) { MenuKey(key); return; }
                bool ch = key == "XF86RaiseChannel" || key == "XF86LowerChannel";
                if (ch && guideOn && !full && inList) { GuidePage(key == "XF86RaiseChannel" ? 1 : -1); return; }
                if (key == "XF86RaiseChannel") { Zap(1); return; }
                if (key == "XF86LowerChannel") { Zap(-1); return; }
                if (full) { FullKey(key); return; }
                done = inList ? ListKey(key) : ControlsKey(key);
            });
            return done;
        }

        public override bool OnBack()
        {
            if (picker.IsOpen) { Guard("Back", () => { picker.Close(); menuKind = null; if (full) ShowOsd(); }); return true; }
            if (!full)
            {
                // Retour dans la liste : elle revient tout en haut (demande de l'auteur) ; un
                // second Retour, ou Retour depuis les pastilles, quitte l'écran.
                if (guideOn && inList && !inSidebar && Channels.Count > 0) return GuideBack();
                if (!inList || inSidebar || Channels.Count == 0 || (Focus == 0 && !onHeart)) return false;
                Guard("Back", () =>
                {
                    seekId = null;
                    onHeart = false;
                    list.Reset(0);
                    Paint(false);
                    DetailsSoon(true);
                    RestSoon();
                });
                return true;
            }
            Guard("Back", () => { if (sheetOn) CloseSheet(); else SetFull(false); });
            return true;
        }

        bool ControlsKey(string key)
        {
            bool second = ViewSlots().Contains(ctrlSlot);
            List<string> slots = second ? ViewSlots() : Slots();
            int at = Math.Max(0, slots.IndexOf(ctrlSlot));
            switch (key)
            {
                case "Left":
                    if (at == 0) return false; // barre latérale
                    ctrlSlot = slots[at - 1];
                    PaintControls();
                    return true;
                case "Right":
                    if (at >= slots.Count - 1) { App.Current.KeyIgnored(); return true; }
                    ctrlSlot = slots[at + 1];
                    PaintControls();
                    return true;
                case "Return":
                case "KP_Enter":
                    if (ctrlSlot == GroupsSlot) { OpenGroups(); return true; }
                    if (ViewPillKey(ctrlSlot)) return true;
                    if (ctrlSlot != group) Choose(ctrlSlot);
                    else if (cur != null && cur.Failed) More(cur);
                    return true;
                case "Down":
                    if (!second && hasGuide) { ctrlSlot = guideOn ? GuideSlot : ListSlot; PaintControls(); return true; }
                    if (Channels.Count == 0) { if (cur != null && cur.Failed) More(cur); else App.Current.KeyIgnored(); return true; }
                    inList = true;
                    onHeart = false;
                    Paint(false);
                    RestSoon();
                    return true;
                case "Up":
                    if (second) { ctrlSlot = GroupPick >= 0 ? GroupsSlot : group; PaintControls(); return true; }
                    App.Current.KeyIgnored();
                    return true;
            }
            return false;
        }

        // Bouton cœur sous l'aperçu : Gauche revient à la liste, OK ajoute ou retire la favorite.
        bool HeartKey(string key)
        {
            switch (key)
            {
                case "Left":
                    onHeart = false;
                    Paint(false);
                    return true;
                case "Return":
                case "KP_Enter":
                    ToggleFavorite(Selected);
                    return true;
                case "Up":
                case "Down":
                case "Right":
                    App.Current.KeyIgnored();
                    return true;
            }
            return false;
        }

        bool ListKey(string key)
        {
            if (guideOn) return GuideKey(key);
            if (onHeart) return HeartKey(key);
            switch (key)
            {
                case "Up":
                    if (Focus == 0) { inList = false; ctrlSlot = UpSlot(); Paint(false); return true; }
                    MoveFocus(Focus - 1);
                    return true;
                case "Down":
                    MoveFocus(Focus + 1);
                    return true;
                case "Left":
                    return false; // barre latérale
                case "Right":
                    if (Selected == null) { App.Current.KeyIgnored(); return true; }
                    onHeart = true;
                    Paint(false);
                    return true;
                case "Return":
                case "KP_Enter":
                    if (Focus < 0 || Focus >= Channels.Count) return true;
                    Channel c = Channels[Focus];
                    rest?.Stop();
                    if (c.Id != video.Channel?.Id || video.HasFailed) Play(c, true);
                    SetFull(true);
                    return true;
            }
            return false;
        }

        // Plein écran : message d'erreur, panneau Canaux, puis bandeau et boutons.
        void FullKey(string key)
        {
            bool ok = key == "Return" || key == "KP_Enter";
            if (errOn)
            {
                if (ok) { HideError(); Probe.Log("live", "réessai demandé"); video.Retry(); ShowOsd(); }
                else App.Current.KeyIgnored();
                return;
            }
            // Touches multimédia (noms vus sur la télécommande de l'auteur : XF86PlayBack).
            switch (key)
            {
                case "XF86PlayBack": TogglePause(); return;
                case "XF86AudioPlay": if (video.Paused) TogglePause(); else ShowOsd(); return;
                case "XF86AudioPause": if (!video.Paused) TogglePause(); else ShowOsd(); return;
            }
            if (sheetOn) { SheetKey(key, ok); return; }
            if (key != "Up" && key != "Down" && key != "Left" && key != "Right" && !ok) { App.Current.KeyIgnored(); return; }
            if (!osdOn) { ShowOsd(); return; }
            if (onPill)
            {
                if (ok) { GoLive(); return; }
                if (key == "Down") { onPill = false; PaintButtons(); PaintPill(); }
                else App.Current.KeyIgnored();
                ShowOsd();
                return;
            }
            switch (key)
            {
                case "Left":
                case "Right":
                    int next = NextButton(btnFocus, key == "Left" ? -1 : 1);
                    if (next < 0) App.Current.KeyIgnored();
                    else { btnFocus = next; PaintButtons(); }
                    break;
                case "Up":
                    if (video.BehindMs >= 1000) { onPill = true; PaintButtons(); PaintPill(); }
                    else App.Current.KeyIgnored();
                    break;
                case "Return":
                case "KP_Enter":
                    Press(btnFocus);
                    return;
                default:
                    App.Current.KeyIgnored();
                    break;
            }
            ShowOsd();
        }

        void Press(int b)
        {
            switch (b)
            {
                case PlayBtn: TogglePause(); break;
                case PrevBtn: PlayPrevious(); break;
                case ChannelsBtn: OpenSheet(); break;
                case FavBtn: ToggleFavorite(video.Channel ?? resume); break;
                default: OpenMenu(MenuKinds[b]); break;
            }
        }

        // Pause ou reprise ; en pause, le bandeau reste affiché.
        void TogglePause()
        {
            if (!video.SetPaused(!video.Paused)) { App.Current.KeyIgnored(); return; }
            ShowOsd();
        }

        // « Revenir au direct » : la chaîne est rouverte au direct.
        void GoLive()
        {
            onPill = false;
            video.GoLive();
            state.TextColor = Theme.Grey;
            state.Text = Lang.T("live.opening", video.Channel?.Name ?? "");
            ShowOsd();
        }

        // Chaîne précédente, lancée en plein écran ; la sélection de la liste la suit si elle y est.
        void PlayPrevious()
        {
            Channel c = PrevChannel;
            if (c == null) { App.Current.KeyIgnored(); return; }
            Probe.Log("live", "chaîne précédente : " + c.Name);
            Play(c, true);
            int i = Channels.FindIndex(x => x.Id == c.Id);
            if (i >= 0) RowsMove(i, false);
            DetailsSoon(true);
            ShowOsd();
        }

        // Chaîne vue en plein écran : celle d'avant devient la chaîne précédente.
        static void Watch(Channel c)
        {
            if (c?.Id == null) return;
            if (watchedUser != Session.UserId) { watchedUser = Session.UserId; watched = previous = null; }
            if (watched != null && watched.Id != c.Id) previous = watched;
            watched = c;
        }

        // CH+ / CH- : chaîne suivante ou précédente de ce qui est chargé, en boucle ; la
        // sélection la suit.
        void Zap(int step)
        {
            int n = Channels.Count;
            if (n == 0) { App.Current.KeyIgnored(); return; }
            int at = PlayingIndex();
            if (at < 0) at = step > 0 ? Focus - 1 : Focus + 1;
            int next = ((at + step) % n + n) % n;
            Play(Channels[next], true);
            if (!full) inList = true;
            MoveFocus(next, !full);
            if (full) { DetailsSoon(true); if (sheetOn) CloseSheet(); ShowOsd(); }
        }

        // ---- Lecture ----

        // user : lecture demandée (retenue dans les récentes quand elle démarre).
        void Play(Channel c, bool user = false)
        {
            resume = null;
            noteFor = user ? c.Id : null;
            HideError();
            onPill = false;
            if (full) Watch(c);
            video.Play(c, full ? Whole : Small);
            if (!full) frame.Show();
            state.TextColor = Theme.Grey;
            state.Text = Lang.T("live.opening", c.Name ?? "");
            list.Recolor();
            guide?.RecolorDots();
            ShowDetails();
            UpdateOsd();
        }

        void VideoShown()
        {
            if (Closed) return;
            if (noteFor != null && noteFor == video.Channel?.Id) Note(noteFor);
            frame.Hide();
            state.Text = "";
        }

        void VideoFailed(string why)
        {
            if (Closed) return;
            frame.Show();
            state.TextColor = Theme.Error;
            state.Text = Lang.T("live.failed");
            if (picker.IsOpen && menuKind != null) { picker.Close(); menuKind = null; }
            if (full) ShowError();
        }

        void VideoReconnecting(bool on)
        {
            if (Closed) return;
            if (on) { frame.Show(); state.TextColor = Theme.Grey; state.Text = Lang.T("live.reconnecting"); }
            else if (state.Text == Lang.T("live.reconnecting")) state.Text = "";
            if (on && full) { PlaceNotice(); noticeBox.Show(); } else noticeBox.Hide();
        }

        // Liens ou pistes connus, lien changé : menu ouvert remis à jour.
        void VideoChanged()
        {
            if (Closed) return;
            if (picker.IsOpen && menuKind != null) OpenMenu(menuKind, true);
            if (full && osdOn) { PaintButtons(); PaintPill(); }
        }

        // Plein écran : même lecture, rectangle agrandi ; l'interface et la barre latérale se cachent.
        void SetFull(bool on)
        {
            if (on == full) return;
            if (on && !video.Active) return;
            full = on;
            Probe.Log("live", on ? "plein écran" : "aperçu");
            if (on) { if (video.IsShown) Note(video.Channel.Id); else noteFor = video.Channel.Id; Watch(video.Channel); }
            if (!on && video.Paused) video.SetPaused(false); // l'aperçu ne reste pas en pause
            if (on) { pane.Hide(); foreach (View b in bands) b.Hide(); }
            else
            {
                pane.Show();
                PlaceBands(Small);
                if (picker.IsOpen) { picker.Close(); menuKind = null; }
                if (sheetOn) CloseSheet(true);
                HideOsd(true);
                HideError();
                noticeBox.Hide();
                subtitle.SetText(null);
            }
            video.Resize(on ? Whole : Small);
            App.Current.SyncSidebar();
            Paint(false);
            if (on) { btnFocus = ChannelsBtn; onPill = false; UpdateOsd(); ShowOsd(); if (video.HasFailed) ShowError(); }
            else DetailsSoon(true);
            ShowStats();
        }

        // Chaîne retenue dans les récentes ; la pastille « Récentes » apparaît au besoin.
        void Note(string id)
        {
            noteFor = null;
            LiveTv.NotePlayed(id);
            PaintControls();
        }

        // Fond opaque autour du rectangle de la vidéo.
        void PlaceBands(Rectangle r)
        {
            var b = new[]
            {
                new Rectangle(0, 0, 1920, r.Y),
                new Rectangle(0, r.Y + r.Height, 1920, 1080 - r.Y - r.Height),
                new Rectangle(0, r.Y, r.X, r.Height),
                new Rectangle(r.X + r.Width, r.Y, 1920 - r.X - r.Width, r.Height),
            };
            for (int i = 0; i < 4; i++)
            {
                if (b[i].Width <= 0 || b[i].Height <= 0) { bands[i].Hide(); continue; }
                bands[i].Position = new Position(b[i].X, b[i].Y);
                bands[i].Size = new Size(b[i].Width, b[i].Height);
                bands[i].BackgroundColor = App.Background;
                bands[i].Show();
            }
        }

        // ---- Bandeau du plein écran ----

        void BuildOsd()
        {
            osd = new View { Size = new Size(1920, 1080), Opacity = 0f };
            osd.Hide();
            root.Add(osd);
            osd.Add(Gradient.Make(new Position(0, 1080 - 300), new Size(1920, 300), false, t => 0.85f * t));
            oLogoBox = new View { Position = new Position(M, OLogoY), Size = new Size(OLogoW, OLogoH), BackgroundColor = Theme.Surface }.Rounded(Theme.RadiusSmall);
            osd.Add(oLogoBox);
            // Pastille « EN DIRECT » : rouge, point blanc, petites capitales (live-pill du web).
            pill = new View { Position = new Position(OTextX, OLogoY + 2), Size = new Size(140, 28), BackgroundColor = LiveRed }.Rounded(6);
            pillDot = new View { Position = new Position(10, 11), Size = new Size(6, 6), BackgroundColor = Color.White }.Rounded(3);
            pill.Add(pillDot);
            pillText = new TextLabel { Position = new Position(22, 0), Size = new Size(116, 28), PointSize = Theme.SizeSmall, TextColor = Color.White, VerticalAlignment = VerticalAlignment.Center, FontStyle = Theme.SemiBold() };
            pill.Add(pillText);
            osd.Add(pill);
            // Retard sur le direct après une pause (« -0:42 », gris, comme le web).
            oBehind = new TextLabel { Position = new Position(OTextX, OLogoY + 2), Size = new Size(160, 28), PointSize = Theme.SizeBody, TextColor = Theme.Grey, VerticalAlignment = VerticalAlignment.Center };
            osd.Add(oBehind);
            oName = new TextLabel { Position = new Position(OTextX, OLogoY - 4), Size = new Size(1100, 36), PointSize = Theme.SizeHeading, TextColor = Color.White, Ellipsis = true, VerticalAlignment = VerticalAlignment.Center, FontStyle = Theme.SemiBold() };
            osd.Add(oName);
            oProg = new TextLabel { Position = new Position(OTextX, OLogoY + 34), Size = new Size(1100, 32), PointSize = Theme.SizeBody, TextColor = Theme.Soft, Ellipsis = true, VerticalAlignment = VerticalAlignment.Center };
            osd.Add(oProg);
            oTimes = new TextLabel { Position = new Position(1920 - M - 300, OLogoY + 34), Size = new Size(300, 32), PointSize = Theme.SizeBody, TextColor = Theme.Grey, HorizontalAlignment = HorizontalAlignment.End, VerticalAlignment = VerticalAlignment.Center };
            osd.Add(oTimes);
            oBar = new View { Position = new Position(M, BarY), Size = new Size(1920 - 2 * M, 4), BackgroundColor = Theme.White(0.2f) }.Rounded(2);
            oBarFill = new View { Size = new Size(0, 4), BackgroundColor = Color.White }.Rounded(2);
            oBar.Add(oBarFill);
            osd.Add(oBar);
            for (int i = 0; i < btnBox.Length; i++)
            {
                var box = new View { Size = new Size(BtnD, BtnD) }.Rounded(BtnD / 2);
                box.Position = new Position(1920 - M + (BtnD - BtnIcon) / 2 - (btnBox.Length - i) * (BtnD + 12) + 12, BtnY); // à gauche : LayoutButtons
                int o = (BtnD - BtnIcon) / 2;
                btnImg[i] = new ImageView(Icon(BtnIcons[i])) { Position = new Position(o, o), Size = new Size(BtnIcon, BtnIcon), Color = IconRest };
                box.Add(btnImg[i]);
                osd.Add(box);
                btnBox[i] = box;
            }
            // Bulle au-dessus du bouton regardé : son nom (comme le lecteur).
            tip = new View { Size = new Size(200, 44), BackgroundColor = Theme.Panel }.Rounded(Theme.RadiusLarge);
            tipLabel = new TextLabel { Size = new Size(200, 44), PointSize = Theme.SizeBody, TextColor = Color.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            tip.Add(tipLabel);
            osd.Add(tip);
        }

        // Textes du bandeau : chaîne lue, programme en cours s'il est connu (serveur de l'auteur :
        // aucun programme aujourd'hui). Sans programme, ni heures ni barre.
        void UpdateOsd()
        {
            if (osd == null) return;
            Channel c = video.Channel ?? resume;
            if (c == null) return;
            string num = LiveTv.NumberOf(c);
            PaintPill();
            oName.Text = (num.Length > 0 ? num + " · " : "") + (c.Name ?? "");
            LiveProgram p = LiveTv.Airing(c, DateTime.Now);
            bool hasProg = !string.IsNullOrEmpty(p?.Name);
            DateTime start = default, end = default;
            bool timed = hasProg && TryDate(p.StartDate, out start) && TryDate(p.EndDate, out end) && end > start;
            oProg.Text = hasProg ? p.Name : "";
            oTimes.Text = timed ? start.ToString("HH:mm") + " – " + end.ToString("HH:mm") : "";
            if (timed)
            {
                double share = Math.Max(0, Math.Min(1, (DateTime.Now - start).TotalMilliseconds / (end - start).TotalMilliseconds));
                oBarFill.SizeWidth = (float)(oBar.SizeWidth * share);
                oBar.Show();
            }
            else oBar.Hide();
            // Sans programme, nom et pastille centrés sur le logo.
            int dy = hasProg ? 0 : 16;
            pill.PositionY = OLogoY + 2 + dy;
            oBehind.PositionY = OLogoY + 2 + dy;
            oName.PositionY = OLogoY - 4 + dy;
            if (c.Id != oLogoFor)
            {
                oLogoFor = c.Id;
                if (oLogo != null) { oLogo.Unparent(); oLogo.Dispose(); oLogo = null; }
                string url = LiveTv.Logo(c, OLogoW * 2);
                string want = c.Id;
                if (url != null)
                    ImageCache.Request(url, () => Closed || oLogoFor != want ? int.MaxValue : 0, path => Guard("OsdLogo", () =>
                    {
                        if (Closed || oLogoFor != want || path == null) return;
                        ImageView v = ChannelList.Fit(path, OLogoW - 8, OLogoH - 8);
                        if (v == null) return;
                        v.Position = new Position((OLogoW - v.Size.Width) / 2, (OLogoH - v.Size.Height) / 2);
                        if (oLogo != null) { oLogo.Unparent(); oLogo.Dispose(); }
                        oLogo = v;
                        oLogoBox.Add(v);
                    }));
            }
        }

        static string OnAir => Lang.T("live.on_air").ToUpper(CultureInfo.CurrentCulture);

        // Pastille : « EN DIRECT » rouge ; après une pause, « REVENIR AU DIRECT » (blanc à 20 %,
        // blanche quand elle est regardée) suivie du retard ; le nom de la chaîne vient après.
        void PaintPill()
        {
            if (pill == null) return;
            long ms = video?.BehindMs ?? 0;
            bool behind = ms >= 1000;
            if (!behind) onPill = false;
            pillText.Text = behind ? Lang.T("live.go_live").ToUpper(CultureInfo.CurrentCulture) : OnAir;
            pill.BackgroundColor = onPill ? Color.White : behind ? Theme.White(0.2f) : LiveRed;
            pillDot.BackgroundColor = onPill ? Theme.Ink : behind ? Theme.White(0.6f) : Color.White;
            pillText.TextColor = onPill ? Theme.Ink : Color.White;
            float tw = pillText.NaturalSize2D.Width;
            int pw = tw > 0 ? (int)tw + 32 : 110; // point et marges de 10 px
            pill.SizeWidth = pw;
            pillText.SizeWidth = pw - 22;
            int x = OTextX + pw + 14;
            oBehind.Text = behind ? "-" + Clock(ms) : "";
            oBehind.PositionX = x;
            if (behind)
            {
                float bw = oBehind.NaturalSize2D.Width;
                x += (bw > 0 ? (int)bw : Lang.Len(oBehind.Text) * 12) + 14;
            }
            oName.PositionX = x;
        }

        // m:ss, ou h:mm:ss au-delà d'une heure.
        static string Clock(long ms)
        {
            var t = TimeSpan.FromMilliseconds(ms);
            return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
        }

        static bool TryDate(string s, out DateTime d)
        {
            d = default;
            if (string.IsNullOrEmpty(s) || !DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime u)) return false;
            d = u.ToLocalTime();
            return true;
        }

        // Chaîne précédente : montrée seulement s'il y en a une.
        bool ButtonShown(int i) => i != PrevBtn || PrevChannel != null;

        // Bouton voisin montré, dans la direction dir ; -1 s'il n'y en a pas.
        int NextButton(int from, int dir)
        {
            for (int i = from + dir; i >= 0 && i < btnBox.Length; i += dir)
                if (ButtonShown(i)) return i;
            return -1;
        }

        // Boutons de gauche à partir de la marge (comme le lecteur) ; ceux de droite sont fixes.
        void LayoutButtons()
        {
            int x = M - (BtnD - BtnIcon) / 2;
            for (int i = 0; i < LeftButtons; i++)
            {
                if (!ButtonShown(i)) { btnBox[i].Hide(); continue; }
                btnBox[i].PositionX = x;
                btnBox[i].Show();
                x += BtnD + 12;
            }
            if (!ButtonShown(btnFocus)) btnFocus = ChannelsBtn;
        }

        void PaintButtons()
        {
            LayoutButtons();
            string play = video.Paused ? "play_lu" : "pause";
            if (play != playIcon) { playIcon = play; btnImg[PlayBtn].ResourceUrl = Icon(play); }
            // Favori : cœur plein (rouge, jamais teinté) si la chaîne lue est favorite.
            bool fav = LiveTv.IsFavorite(video.Channel ?? resume);
            string heart = fav ? "heart_solid" : "heart";
            if (heart != fullHeartIcon) { fullHeartIcon = heart; btnImg[FavBtn].ResourceUrl = Icon(heart); }
            for (int i = 0; i < btnBox.Length; i++)
            {
                bool on = i == btnFocus && !onPill;
                btnBox[i].BackgroundColor = on ? Color.White : Color.Transparent;
                btnImg[i].Color = i == FavBtn && fav ? Color.White : on ? Theme.Ink : IconRest;
            }
            // Bulle centrée au-dessus du bouton, gardée dans l'écran ; largeur estimée (10 px par
            // caractère à 18 pt, comme le lecteur).
            string text = btnFocus == FavBtn ? Lang.T(fav ? "live.unfavourite" : "live.favourite")
                : btnFocus == PlayBtn ? Lang.T(video.Paused ? "player.tip_play" : "player.tip_pause")
                : Lang.T(BtnTips[btnFocus]);
            int w = 40 + Lang.Len(text) * 10;
            int x = (int)btnBox[btnFocus].PositionX + BtnD / 2 - w / 2;
            x = Math.Max(M - 12, Math.Min(1920 - M + 12 - w, x));
            tipLabel.Text = text;
            tip.Size = new Size(w, 44);
            tipLabel.Size = new Size(w, 44);
            tip.Position = new Position(x, BtnY - 56);
        }

        // Bandeau montré (fondu de 0,3 s) ; caché après 3 s sans touche (Theme.ControlsMs, comme le lecteur), sauf menu ouvert.
        void ShowOsd()
        {
            if (!full || errOn || sheetOn) return;
            UpdateOsd();
            PaintButtons();
            if (picker.IsOpen || onPill) tip.Hide(); else tip.Show();
            Lift(true);
            if (!osdOn)
            {
                osdOn = true;
                osd.Show();
                Fade(ref osdAnim, osd, 1f, 300, null);
            }
            if (behindTick == null)
            {
                behindTick = new Timer(1000);
                behindTick.Tick += (s, e) => { Guard("Behind", () => { if (osdOn && video.Paused) PaintPill(); }); return true; };
                behindTick.Start();
            }
            osdHide?.Stop();
            osdHide = new Timer(OsdMs);
            osdHide.Tick += (s, e) => { osdHide = null; Guard("OsdHide", () => { if (!picker.IsOpen && !video.Paused) HideOsd(false); }); return false; };
            osdHide.Start();
        }

        void HideOsd(bool now)
        {
            osdHide?.Stop();
            osdHide = null;
            behindTick?.Stop();
            behindTick = null;
            if (!osdOn) return;
            osdOn = false;
            onPill = false;
            Lift(false);
            if (now) { osdAnim?.Stop(); osd.Opacity = 0f; osd.Hide(); return; }
            Fade(ref osdAnim, osd, 0f, 300, () => { if (!osdOn) osd.Hide(); });
        }

        // Fondu de la valeur affichée vers « to » ; then à la fin.
        static void Fade(ref Animation anim, View v, float to, int ms, Action then)
        {
            anim?.Stop(); // l'opacité reste où elle en est (comme Ui/CardFocus.cs)
            var a = new Animation(ms);
            a.AnimateTo(v, "Opacity", to);
            if (then != null) a.Finished += (s, e) => then();
            a.Play();
            anim = a;
        }

        // ---- Menus Versions et Audio (boîte de choix commune, au-dessus du bouton) ----

        void OpenMenu(string kind, bool refresh = false)
        {
            var items = new List<Picker.Item>();
            int selected = -1;
            string head, note = null;
            bool any;
            if (kind == "versions")
            {
                head = Lang.T("live.versions");
                List<Source> sources = video.Sources;
                for (int i = 0; i < sources.Count; i++)
                {
                    Source s = sources[i];
                    string desc = s.Aio?.Description;
                    string label = LiveVideo.Label(s);
                    items.Add(new Picker.Item { Text = label, Detail = string.IsNullOrEmpty(desc) || desc.Trim() == label ? null : desc.Trim() });
                    if (s == video.Source) selected = i;
                }
                any = sources.Count > 0;
            }
            else if (kind == "subs")
            {
                head = Lang.T("player.subtitles");
                items.Add(new Picker.Item { Text = Lang.T("player.subtitles_off") });
                List<string> langs = video.SubLangs;
                for (int i = 0; i < langs.Count; i++) items.Add(new Picker.Item { Text = TrackName(langs[i], i) });
                selected = video.SubSelected + 1;
                any = true;
                if (video.SubsUnreadable) note = Lang.T("live.subs_unreadable");
            }
            else if (kind == "stats")
            {
                head = Lang.T("player.stats_title");
                for (int i = 0; i < 4; i++) items.Add(new Picker.Item { Text = Lang.T(i == 2 ? "live.stats_item2" : "player.stats_item" + i) });
                selected = statsPage;
                any = true;
            }
            else
            {
                head = Lang.T("player.audio");
                List<string> langs = video.AudioLangs;
                for (int i = 0; i < langs.Count; i++) items.Add(new Picker.Item { Text = TrackName(langs[i], i) });
                selected = video.AudioSelected;
                any = langs.Count > 0;
            }
            if (!any) items.Add(new Picker.Item { Text = Lang.T("player.no_tracks"), Muted = true });
            int b = Array.IndexOf(MenuKinds, kind);
            int mw = kind == "stats" ? StatsW : MenuW;
            int x = (int)btnBox[b].PositionX + BtnD - mw;
            x = Math.Max(M, Math.Min(1920 - M - mw, x));
            int wanted = refresh ? picker.Focus : Math.Max(0, selected);
            picker.OpenAbove(items, selected, any ? wanted : 0, x, mw, BarY - 24, head, note);
            menuKind = kind;
            tip.Hide();
            osdHide?.Stop();
            osdHide = null;
            if (!refresh) Probe.Log("live", "menu " + kind + " : " + items.Count + " lignes");
        }

        void MenuKey(string key)
        {
            if (menuKind == null) { if (!picker.OnKey(key)) App.Current.KeyIgnored(); return; } // groupes
            switch (key)
            {
                case "Return":
                case "KP_Enter":
                    MenuChoose();
                    return;
                case "Up":
                case "Down":
                    if (!picker.OnKey(key)) App.Current.KeyIgnored();
                    return;
                default:
                    App.Current.KeyIgnored();
                    return;
            }
        }

        void MenuChoose()
        {
            int i = picker.Focus;
            string kind = menuKind;
            picker.Close();
            menuKind = null;
            if (kind == "versions" && i >= 0 && i < video.Sources.Count) video.Switch(video.Sources[i]);
            else if (kind == "audio" && i >= 0 && i < video.AudioLangs.Count) video.SetAudio(i);
            else if (kind == "subs" && i >= 0 && i <= video.SubLangs.Count) video.SetSubtitle(i - 1);
            else if (kind == "stats" && i >= 0 && i < 4) SetStats(i);
            ShowOsd();
        }

        // Nom d'une piste : sa langue, sinon « Piste n ».
        static string TrackName(string code, int i)
        {
            string name = Languages.Name(code);
            return name ?? (string.IsNullOrEmpty(code) ? Lang.T("player.track", i + 1) : code);
        }

        // ---- Sous-titres et statistiques ----

        void BuildSubtitles()
        {
            // Bas du texte à (97 - hauteur) % de l'écran, comme le lecteur et la version web.
            subtitle = new SubtitleLook(1600, SubH, 1f);
            subtitle.View.PositionX = 160;
            subtitle.Apply();
            subtitle.SetText(null);
            root.Add(subtitle.View);
            PlaceSubtitle(false);
            stats = new TextLabel
            {
                Position = new Position(M, 60),
                Size = new Size(1100, 560),
                PointSize = 15,
                MultiLine = true,
                TextColor = Color.White,
                BackgroundColor = new Color(0f, 0f, 0f, 0.65f),
                VerticalAlignment = VerticalAlignment.Top,
            };
            stats.Hide();
            root.Add(stats);
        }

        // Sous-titre remonté au-dessus du bandeau quand il est là (fondu de position de 0,3 s).
        void PlaceSubtitle(bool animate)
        {
            int height = Prefs.SubtitlePosition;
            int h = lifted ? Math.Max(height, SubLiftPct) : height;
            float sy = 1080f * (97 - h) / 100 - SubH;
            liftAnim?.Stop();
            if (!animate) { subtitle.View.PositionY = sy; return; }
            liftAnim = new Animation(300);
            liftAnim.AnimateTo(subtitle.View, "PositionY", sy, new AlphaFunction(AlphaFunction.BuiltinFunctions.EaseOut));
            liftAnim.Play();
        }

        void Lift(bool on)
        {
            if (on == lifted) return;
            lifted = on;
            PlaceSubtitle(true);
        }

        // Réplique du lecteur : montrée en plein écran pendant sa durée (500 ms au moins).
        void VideoSubtitle(string text, int duration)
        {
            if (Closed) return;
            subHide?.Stop();
            subtitle.SetText(full && !string.IsNullOrEmpty(text) ? text : null);
            if (string.IsNullOrEmpty(text)) return;
            subHide = new Timer((uint)Math.Max(500, duration));
            subHide.Tick += (s, e) => { subHide = null; Guard("SubHide", () => subtitle.SetText(null)); return false; };
            subHide.Start();
        }

        void SetStats(int page)
        {
            statsPage = page;
            statsTimer?.Stop();
            statsTimer = null;
            if (page == 0) { stats.Hide(); return; }
            ShowStats();
            statsTimer = new Timer(1000);
            statsTimer.Tick += (s, e) => { Guard("Stats", ShowStats); return true; };
            statsTimer.Start();
        }

        void ShowStats()
        {
            if (!full || statsPage == 0 || sheetOn || errOn) { stats.Hide(); return; }
            stats.Text = StatsText();
            stats.Show();
        }

        string StatsText()
        {
            string Ms(long t) => t < 0 ? "-" : (t / 1000.0).ToString("0.0") + " s";
            switch (statsPage)
            {
                case 1:
                    return Lang.T("live.stats_play", video.StateText, LiveVideo.Label(video.Source), video.VideoInfo, Ms(video.OpenMs), Ms(video.FirstFrameMs), video.Sources.Count);
                case 2:
                    return Lang.T("live.stats_retry", video.Drops, video.Reopens, video.LastDrop, video.TriedOther ? Lang.T("live.yes") : Lang.T("live.no"));
                case 3:
                    return Lang.T("live.stats_tracks", TrackLines(video.AudioLangs, video.AudioSelected), TrackLines(video.SubLangs, video.SubSelected), video.SubEvents);
            }
            return "";
        }

        static string TrackLines(List<string> langs, int current)
        {
            if (langs.Count == 0) return "     -";
            var l = new List<string>();
            for (int i = 0; i < langs.Count; i++) l.Add((i == current ? "  ✓ " : "     ") + TrackName(langs[i], i));
            return string.Join("\n", l);
        }

        // ---- Panneau Canaux ----

        TextLabel sheetTitle;

        void BuildSheet()
        {
            sheet = new View { Size = new Size(1920, 1080), Opacity = 0f };
            sheet.Hide();
            root.Add(sheet);
            sheet.Add(new View { Size = new Size(SheetX, 1080), BackgroundColor = Theme.Veil });
            sheet.Add(new View { Position = new Position(SheetX, 0), Size = new Size(SheetW, 1080), BackgroundColor = App.Background });
            sheetTitle = new TextLabel { Position = new Position(SheetX + 48, 44), Size = new Size(SheetW - 96, 32), PointSize = Theme.SizeSmall, TextColor = Theme.Grey, VerticalAlignment = VerticalAlignment.Center, FontStyle = Theme.SemiBold() };
            sheet.Add(sheetTitle);
            sheetList = new ChannelList(sheet, SheetX + 40, SheetListY, SheetW - 40 - 48, SheetRows, () => Channels, () => cur?.Total ?? 0, () => PlayingId, Guard);
        }

        void OpenSheet()
        {
            if (Channels.Count == 0) { App.Current.KeyIgnored(); return; }
            HideOsd(true);
            int at = PlayingIndex();
            sheetOn = true;
            sheetList.Reset(at >= 0 ? at : Focus);
            sheetList.Paint(true, false);
            sheetList.ShowRail();
            sheet.Show();
            Fade(ref sheetAnim, sheet, 1f, Theme.Slide, null);
            ShowStats();
            Probe.Log("live", "panneau Canaux");
        }

        void CloseSheet(bool now = false)
        {
            if (!sheetOn) return;
            sheetOn = false;
            if (now) { sheetAnim?.Stop(); sheet.Opacity = 0f; sheet.Hide(); sheetList.Clear(); return; }
            Fade(ref sheetAnim, sheet, 0f, Theme.Slide, () => { if (!sheetOn) { sheet.Hide(); sheetList.Clear(); } });
            ShowOsd();
        }

        void SheetKey(string key, bool ok)
        {
            switch (key)
            {
                case "Up":
                case "Down":
                    if (!sheetList.Move(sheetList.Focus + (key == "Up" ? -1 : 1))) App.Current.KeyIgnored();
                    else NearEnd();
                    return;
            }
            if (!ok) { App.Current.KeyIgnored(); return; }
            int i = sheetList.Focus;
            if (i < 0 || i >= Channels.Count) return;
            Channel c = Channels[i];
            CloseSheet();
            if (c.Id != video.Channel?.Id || video.HasFailed)
            {
                Play(c, true);
                RowsMove(i, false);
                DetailsSoon(true);
            }
            ShowOsd();
        }

        // ---- Messages du plein écran ----

        void BuildMessages()
        {
            // « Reconnexion… » : capsule en haut, comme le bandeau « Serveur déconnecté ».
            noticeBox = new View { Size = new Size(300, 44), BackgroundColor = Theme.Panel }.Rounded(22);
            noticeText = new TextLabel { Size = new Size(300, 44), PointSize = Theme.SizeBody, TextColor = Color.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            noticeBox.Add(noticeText);
            noticeBox.Hide();
            root.Add(noticeBox);
            // Erreur après abandon : panneau au centre.
            errBox = new View { Position = new Position(560, 440), Size = new Size(800, 200), BackgroundColor = Theme.Panel }.Rounded(Theme.RadiusLarge);
            errTitle = new TextLabel { Position = new Position(40, 44), Size = new Size(720, 44), PointSize = Theme.SizeHeading, TextColor = Theme.Error, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Ellipsis = true };
            errHint = new TextLabel { Position = new Position(40, 108), Size = new Size(720, 40), PointSize = Theme.SizeBody, TextColor = Theme.Grey, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Ellipsis = true };
            errBox.Add(errTitle);
            errBox.Add(errHint);
            errBox.Hide();
            root.Add(errBox);
        }

        void PlaceNotice()
        {
            if (noticeBox == null) return;
            int w = Math.Max(200, (int)noticeText.NaturalSize2D.Width + 40);
            noticeBox.Size = new Size(w, 44);
            noticeText.Size = new Size(w, 44);
            noticeBox.Position = new Position((1920 - w) / 2, 24);
        }

        void ShowError()
        {
            errOn = true;
            HideOsd(true);
            if (sheetOn) CloseSheet(true);
            noticeBox.Hide();
            errBox.Show();
            ShowStats();
        }

        void HideError()
        {
            if (!errOn) return;
            errOn = false;
            errBox.Hide();
        }

        // ---- Vie de l'écran ----

        public override void OnShow()
        {
            Window.Instance.BackgroundColor = Color.Transparent;
            if (start != null)
            {
                Channel c = start;
                start = null;
                Probe.Log("live", "ouverte sur " + c.Name);
                Play(c, true);
                SetFull(true);
                return;
            }
            if (resume != null) Play(resume);
        }

        public override void OnHide()
        {
            Pause();
            Window.Instance.BackgroundColor = App.Background;
        }

        public override void OnAppPause() => Pause();

        public override void OnAppResume()
        {
            if (Closed) return;
            App.Current.SyncSidebar(); // cachée si l'arrière-plan est venu en plein écran
            if (resume != null) Play(resume);
        }

        // Flux fermé (une seule connexion) ; la chaîne est rouverte au retour, dans l'aperçu.
        void Pause()
        {
            if (video == null) return;
            if (video.Channel != null) resume = video.Channel;
            video.Stop();
            if (full)
            {
                full = false;
                pane.Show();
                PlaceBands(Small);
                Paint(false);
            }
            if (picker.IsOpen) { picker.Close(); menuKind = null; }
            CloseSheet(true);
            HideOsd(true);
            HideError();
            noticeBox.Hide();
            subtitle.SetText(null);
            stats.Hide();
            frame.Show();
        }

        public override void OnClose()
        {
            resume = null;
            video?.Stop();
            list?.Clear();
            guide?.Clear();
            sheetList?.Clear();
            details?.Stop();
            rest?.Stop();
            clock?.Stop();
            osdHide?.Stop();
            behindTick?.Stop();
            statsTimer?.Stop();
            subHide?.Stop();
            picker?.Close();
            Window.Instance.BackgroundColor = App.Background;
        }
    }
}
