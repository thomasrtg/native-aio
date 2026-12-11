// TV en direct, étape 3b (validée par l'auteur le 2026-12-10) : vue « Guide » de l'écran des
// chaînes (vue guide de app/live-tv/page.tsx du web). Pastilles « Guide » et « Chaînes » sur une
// seconde ligne à gauche, sous celles des groupes (comme le web ; demande de l'auteur), montrées
// seulement si le serveur a des programmes (une chaîne de la première page de « Toutes » en a un
// en cours), puis le bouton du jour en vue Guide (jours d'après /LiveTv/GuideInfo, 7 par défaut,
// comme le web). Vue retenue sur la TV (lastView du web).
// En haut à gauche, le programme regardé (chaîne, titre, jour et heures, barre s'il passe, résumé,
// ce que fait OK) ; à droite, l'aperçu réduit ; dessous, la grille (Ui/LiveGuide.cs).
// OK : programme en cours ou chaîne sans programme = plein écran ; programme à venir = rappel posé
// ou retiré (gardé sur la TV, cloche dans la case ; la fenêtre au moment venu est l'étape 3c) ;
// programme fini = rien (pas de rattrapage). CH+ / CH- : une page de chaînes. Retour : en haut, sur
// l'heure actuelle d'aujourd'hui ; un second Retour quitte l'écran. Arrêt de 0,5 s sur une ligne :
// la chaîne se lance dans l'aperçu, comme dans la liste (choix de l'auteur).
using System;
using System.Collections.Generic;
using Tizen.Applications;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using NativeAIO.Core;
using NativeAIO.Ui;
using Size = Tizen.NUI.Size;
using Rectangle = Tizen.Multimedia.Rectangle;

namespace NativeAIO.Screens
{
    partial class LiveScreen
    {
        const int GVW = 512, GVH = 288, GVX = 1920 - 96 - GVW, GVY = ListY, GridY = GVY + GVH + 32, GridRows = 6;
        const int PW = GVX - 48 - X, GOverviewChars = 480, GBellD = 18, GActionY = GVY + 208;
        const string DaySlot = "day", GuideSlot = "guide", ListSlot = "list", ViewKey = "live.view";

        LiveGuide guide;
        View listPane, guidePane, dayBtn, guideBtn, chanBtn, gBar, gBarFill;
        TextLabel dayText, guideText, chanText, gLine, gTitle, gTimes, gOverview, gAction;
        ImageView gBell;
        readonly View[] corners = new View[4];
        bool guideOn, hasGuide, guideKnown, relayout;
        int dayOffset; // jour affiché, compté depuis aujourd'hui
        readonly List<int> days = new List<int> { 0, 1, 2, 3, 4, 5, 6 };

        Rectangle Small => guideOn ? new Rectangle(GVX, GVY, GVW, GVH) : new Rectangle(VX, VY, VW, VH);
        DateTime GuideDay => DateTime.Today.AddDays(dayOffset);

        void BuildGuide()
        {
            guidePane = new View { Size = new Size(1920, 1080) };
            pane.Add(guidePane);
            guide = new LiveGuide(guidePane, X, GridY, 1920 - 96 - X, GridRows, () => Channels, () => cur?.Total ?? 0, () => PlayingId, Guard);
            guide.Moved = () => { DetailsSoon(false); RestSoon(); NearEnd(); };
            gLine = new TextLabel { Position = new Position(X, GVY), Size = new Size(PW, 28), PointSize = Theme.SizeInfo, TextColor = Theme.Grey, Ellipsis = true };
            gTitle = new TextLabel { Position = new Position(X, GVY + 28), Size = new Size(PW, 52), PointSize = Theme.SizeTitle, TextColor = Color.White, Ellipsis = true, VerticalAlignment = VerticalAlignment.Center };
            gTimes = new TextLabel { Position = new Position(X, GVY + 84), Size = new Size(PW, 28), PointSize = Theme.SizeInfo, TextColor = Theme.Grey, Ellipsis = true };
            gBar = new View { Position = new Position(X, GVY + 118), Size = new Size(LeftW, 4), BackgroundColor = Theme.White(0.2f) }.Rounded(2);
            gBarFill = new View { Size = new Size(0, 4), BackgroundColor = Color.White }.Rounded(2);
            gBar.Add(gBarFill);
            gOverview = new TextLabel { Position = new Position(X, GVY + 132), Size = new Size(PW, 72), PointSize = Theme.SizeInfo, TextColor = Theme.Soft, MultiLine = true };
            gBell = new ImageView(Icon("bell")) { Position = new Position(X, GActionY + (32 - GBellD) / 2), Size = new Size(GBellD, GBellD) };
            gAction = new TextLabel { Position = new Position(X, GActionY), Size = new Size(PW, 32), PointSize = Theme.SizeBody, TextColor = Color.White, VerticalAlignment = VerticalAlignment.Center, Ellipsis = true };
            foreach (View v in new View[] { gLine, gTitle, gTimes, gBar, gOverview, gBell, gAction }) guidePane.Add(v);
            gBar.Hide();
            gBell.Hide();
            dayBtn = Capsule(out dayText);
            guideBtn = Capsule(out guideText);
            chanBtn = Capsule(out chanText);
            pane.Add(dayBtn);
            pane.Add(guideBtn);
            pane.Add(chanBtn);
            try { guideOn = Preference.Contains(ViewKey) && Preference.Get<string>(ViewKey) == "guide"; }
            catch (Exception) { guideOn = false; }
            LoadDays();
        }

        // ---- Vue ----

        // Pastille Guide ou Chaînes choisie : même chaîne sélectionnée, vue retenue sur la TV.
        void SetView(bool on)
        {
            if (on == guideOn) return;
            int row = Focus;
            guideOn = on;
            Store.Set(ViewKey, on ? "guide" : "list");
            Probe.Log("live", on ? "vue Guide" : "vue Chaînes");
            if (!on) relayout = true;
            ApplyPanes();
            ResetRows(row);
            Paint(false);
            DetailsSoon(true);
        }

        // Panneaux de la vue en cours, aperçu à sa place.
        void ApplyPanes()
        {
            if (guideOn) { listPane.Hide(); guidePane.Show(); }
            else { guidePane.Hide(); listPane.Show(); }
            Rectangle r = Small;
            frame.Position = new Position(r.X, r.Y);
            frame.Size = new Size(r.Width, r.Height);
            int hy = guideOn ? 52 : 72;
            hint.Position = new Position(0, r.Height - hy);
            hint.Size = new Size(r.Width, 40);
            int k = Theme.RadiusLarge;
            corners[0].Position = new Position(r.X, r.Y);
            corners[1].Position = new Position(r.X + r.Width - k, r.Y);
            corners[2].Position = new Position(r.X, r.Y + r.Height - k);
            corners[3].Position = new Position(r.X + r.Width - k, r.Y + r.Height - k);
            if (guideOn)
            {
                message.Position = new Position(X, GridY + LiveGuide.RulerH + 10);
                message.Size = new Size(1920 - 96 - X, 100);
                state.Position = new Position(X, GActionY + 40);
                state.Size = new Size(PW, 28);
                state.PointSize = Theme.SizeInfo;
            }
            else
            {
                message.Position = new Position(X, ListY + 10);
                message.Size = new Size(ListW, 100);
                state.PointSize = Theme.SizeBody;
                relayout = true;
            }
            if (!full) { PlaceBands(r); video.Resize(r); }
            bigFor = null;
            BigLogo(Selected);
        }

        void ResetRows(int i)
        {
            if (guideOn) guide.Reset(i, GuideDay, dayOffset == 0 ? DateTime.Now : GuideDay + DateTime.Now.TimeOfDay);
            else list.Reset(i);
        }

        bool RowsMove(int i, bool slide)
        {
            if (guideOn) return guide.Move(i, slide);
            return list.Move(i, slide);
        }

        void RowsGrew()
        {
            if (guideOn) guide.Grew(); else list.Grew();
        }

        // Première page de « Toutes » : le serveur a un guide si une chaîne a un programme en cours.
        void CheckGuide(Lineup l)
        {
            if (guideKnown || l.Id.Length != 0) return;
            guideKnown = true;
            hasGuide = l.Items.Exists(c => c.CurrentProgram != null);
            Probe.Log("live", hasGuide ? "guide présent" : "pas de guide");
            if (!hasGuide && guideOn) { guideOn = false; ApplyPanes(); }
        }

        // Seconde ligne : Guide, Chaînes, puis le jour en vue Guide ; vide sans guide.
        List<string> ViewSlots()
        {
            var l = new List<string>();
            if (!hasGuide) return l;
            l.Add(GuideSlot);
            l.Add(ListSlot);
            if (guideOn) l.Add(DaySlot);
            return l;
        }

        // Pastille regardée en remontant de la liste ou de la grille.
        string UpSlot() => hasGuide ? (guideOn ? GuideSlot : ListSlot) : GroupPick >= 0 ? GroupsSlot : group;

        void PaintViewPills()
        {
            dayText.Text = DayLabel(dayOffset);
            guideText.Text = Lang.T("live.guide");
            chanText.Text = Lang.T("live.list");
            List<string> slots = ViewSlots();
            int x = X;
            foreach (var (key, box, text) in new[] { (GuideSlot, guideBtn, guideText), (ListSlot, chanBtn, chanText), (DaySlot, dayBtn, dayText) })
            {
                if (!slots.Contains(key)) { box.Hide(); continue; }
                if (key == DaySlot) x += 16; // le jour un peu à l'écart des deux vues
                int w = Width(text, 110, 400);
                box.Position = new Position(x, Ctrl2Y);
                Paint(box, text, w, ctrlSlot == key, key == GuideSlot ? guideOn : key == ListSlot && !guideOn);
                box.Show();
                x += w + 16;
            }
        }

        // OK sur une pastille de la vue ou du jour ; faux si ce n'en est pas une.
        bool ViewPillKey(string slot)
        {
            switch (slot)
            {
                case GuideSlot: SetView(true); return true;
                case ListSlot: SetView(false); return true;
                case DaySlot: OpenDays(); return true;
            }
            return false;
        }

        // ---- Jour ----

        async void LoadDays()
        {
            try
            {
                var r = await LiveTv.GuideRange();
                Guard("Days", () =>
                {
                    if (Closed || r == null) return;
                    DateTime today = DateTime.Today;
                    int back = r.Value.From < today ? (int)Math.Round((today - r.Value.From.Date).TotalDays) : 0;
                    int ahead = r.Value.To > today ? (int)Math.Round((r.Value.To - today).TotalDays) : 7;
                    back = Math.Min(back, 14);
                    ahead = Math.Max(1, Math.Min(ahead, 14));
                    days.Clear();
                    for (int i = -back; i < ahead; i++) days.Add(i);
                    Probe.Log("live", $"guide du {r.Value.From:dd/MM HH:mm} au {r.Value.To:dd/MM HH:mm} : {days.Count} jours");
                });
            }
            catch (Exception e) { Probe.Log("live", "période du guide : " + e.Message); }
        }

        static string DayLabel(int offset)
        {
            if (offset == 0) return Lang.T("live.today");
            if (offset == 1) return Lang.T("live.tomorrow");
            if (offset == -1) return Lang.T("live.yesterday");
            return Library.DayName(DateTime.Today.AddDays(offset));
        }

        void OpenDays()
        {
            var names = new List<string>(days.Count);
            foreach (int d in days) names.Add(DayLabel(d));
            picker.Open(names, Math.Max(0, days.IndexOf(dayOffset)), dayBtn.PositionX, 360, Ctrl2Y, Ctrl2Y + CtrlH, i => Guard("Day", () =>
            {
                if (i < 0 || i >= days.Count || days[i] == dayOffset) return;
                SetDay(days[i]);
            }));
        }

        // Autre jour : même chaîne, même heure de la journée (comme le web).
        void SetDay(int offset)
        {
            dayOffset = offset;
            Probe.Log("live", "jour du guide : " + DayLabel(offset));
            guide.Reset(Focus, GuideDay, GuideDay + DateTime.Now.TimeOfDay);
            Paint(false);
            DetailsSoon(true);
        }

        // ---- Touches de la grille ----

        bool GuideKey(string key)
        {
            switch (key)
            {
                case "Up":
                    if (Focus == 0) { inList = false; ctrlSlot = UpSlot(); Paint(false); return true; }
                    guide.Move(Focus - 1);
                    return true;
                case "Down":
                    if (!guide.Move(Focus + 1)) App.Current.KeyIgnored();
                    return true;
                case "Left":
                    return guide.Step(-1); // faux : barre latérale
                case "Right":
                    guide.Step(1);
                    return true;
                case "Return":
                case "KP_Enter":
                    GuideOk();
                    return true;
            }
            return false;
        }

        // CH+ / CH- dans la grille : une page de chaînes.
        void GuidePage(int sign)
        {
            if (!guide.Move(Focus + sign * (GridRows - 1))) App.Current.KeyIgnored();
        }

        // En cours (ou sans programme) : plein écran ; à venir : rappel ; fini : rien.
        void GuideOk()
        {
            Channel c = Selected;
            if (c == null) return;
            LiveProgram p = guide.Current;
            DateTime now = DateTime.Now;
            if (p == null || !LiveTv.Times(p, out DateTime s, out DateTime e) || (s <= now && now < e))
            {
                rest?.Stop();
                if (c.Id != video.Channel?.Id || video.HasFailed) Play(c, true);
                SetFull(true);
                return;
            }
            if (s <= now) { App.Current.KeyIgnored(); return; }
            bool on = LiveTv.ToggleReminder(p, c);
            Probe.Log("live", (on ? "rappel posé : " : "rappel retiré : ") + p.Name + " à " + s.ToString("HH:mm"));
            guide.Redo(Focus);
            PaintGuidePanel(c);
        }

        // Retour dans la grille : en haut, sur l'heure actuelle d'aujourd'hui ; faux s'il y est déjà.
        bool GuideBack()
        {
            bool home = Focus == 0 && dayOffset == 0 && Math.Abs((guide.At - DateTime.Now).TotalMinutes) < 30;
            if (home) return false;
            Guard("Back", () =>
            {
                seekId = null;
                dayOffset = 0;
                guide.Reset(0, GuideDay, DateTime.Now);
                Paint(false);
                DetailsSoon(true);
                RestSoon();
            });
            return true;
        }

        // ---- Rappels (étape 3c, Ui/ReminderBox.cs) ----

        // Vrai si cette chaîne passe en plein écran : le rappel n'a rien à demander.
        public bool Watching(string channelId) => full && channelId != null && PlayingId == channelId;

        // Rappel montré (donc retiré) : la cloche quitte la case de sa chaîne.
        public void ReminderGone(string channelId)
        {
            if (Closed || !guideOn || guide == null) return;
            Guard("Reminder", () =>
            {
                int i = Channels.FindIndex(c => c.Id == channelId);
                if (i >= 0) guide.Redo(i);
                if (!full) PaintGuidePanel(Selected);
            });
        }

        // « Regarder » dans la fenêtre d'un rappel : la chaîne en plein écran, retenue dans les
        // récentes (comme OK sur une chaîne).
        public void WatchNow(Channel c)
        {
            if (Closed) return;
            Guard("Reminder", () =>
            {
                Probe.Log("live", "rappel : plein écran sur " + c.Name);
                rest?.Stop();
                if (picker.IsOpen) { picker.Close(); menuKind = null; }
                if (sheetOn) CloseSheet(true);
                if (c.Id != video.Channel?.Id || video.HasFailed) Play(c, true);
                if (!full) SetFull(true);
                else ShowOsd();
            });
        }

        // ---- Programme regardé ----

        void PaintGuidePanel(Channel c)
        {
            if (gLine == null) return;
            if (c == null) { gLine.Text = gTitle.Text = gTimes.Text = gOverview.Text = gAction.Text = ""; gBar.Hide(); gBell.Hide(); return; }
            string num = LiveTv.NumberOf(c);
            gLine.Text = (num.Length > 0 ? num + " · " : "") + (c.Name ?? "");
            LiveProgram p = guide.Current;
            DateTime now = DateTime.Now;
            bool bell = false;
            if (p != null && LiveTv.Times(p, out DateTime s, out DateTime e))
            {
                gTitle.Text = p.Name;
                int d = (int)Math.Round((s.Date - DateTime.Today).TotalDays);
                string times = (d != 0 ? DayLabel(d) + " · " : "") + s.ToString("HH:mm") + " – " + e.ToString("HH:mm");
                bool airing = s <= now && now < e;
                string extra = airing ? Library.Duration((e - now).Ticks) : s > now ? Library.Duration((s - now).Ticks) : null;
                if (airing && extra != null) times += " · " + Lang.T("time.left", extra);
                else if (s > now && extra != null && (s - now).TotalHours < 12) times += " · " + Lang.T("live.in", extra);
                else if (e <= now) times += " · " + Lang.T("live.ended");
                gTimes.Text = times;
                if (airing)
                {
                    gBarFill.SizeWidth = (float)(LeftW * Math.Max(0, Math.Min(1, (now - s).TotalMilliseconds / (e - s).TotalMilliseconds)));
                    gBar.Show();
                }
                else gBar.Hide();
                gOverview.Text = Pictures.Cut(p.Overview?.Replace('\n', ' ').Trim() ?? "", GOverviewChars);
                if (airing) gAction.Text = Lang.T("live.ok_watch");
                else if (s > now)
                {
                    bell = LiveTv.HasReminder(p.Id);
                    gAction.Text = bell ? Lang.T("live.reminder_set", s.ToString("HH:mm")) : Lang.T("live.ok_remind");
                }
                else gAction.Text = "";
            }
            else
            {
                gTitle.Text = c.Name ?? "";
                gTimes.Text = gOverview.Text = "";
                gBar.Hide();
                gAction.Text = Lang.T("live.ok_watch");
            }
            if (bell) gBell.Show(); else gBell.Hide();
            gAction.PositionX = bell ? X + GBellD + 10 : X;
        }
    }
}
