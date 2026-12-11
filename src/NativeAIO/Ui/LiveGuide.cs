// Grille du guide de la TV en direct (étape 3b, Guide du web : app/live-tv/_components/guide.tsx) :
// chaînes de haut en bas, heures de gauche à droite, une journée à la fois. Colonne des chaînes à
// gauche (numéro, logo, nom, point sur la chaîne lue), réglette des demi-heures en haut, trait
// rouge à l'heure actuelle. Une case par programme, large comme sa durée : regardée = fond blanc,
// en cours = blanc à 16 %, finie = pâlie, à venir = blanc à 8 % ; cloche si un rappel est posé.
// Chaîne sans programme : une seule longue case à son nom (comme le web).
//
// La grille garde le focus elle-même : une ligne et une heure (GuideFocus du web). Haut / Bas
// gardent l'heure ; Gauche / Droite vont au programme d'avant / d'après (par demi-heure sans
// programme). La fenêtre des heures ne bouge que si le programme regardé sort de la vue.
//
// Fluidité (LECONS.md) : une seule ligne de texte par case, pas de texte dans une case étroite ;
// cases dessinées seulement autour de la fenêtre ; lignes faites une par tour de boucle, jamais
// pendant une touche. La TV ne coupe pas ce qui dépasse d'une vue : les cases hors de la fenêtre
// sont cachées sous deux caches opaques (à gauche sous la colonne des chaînes, à droite), ce qui
// permet de faire glisser les heures. Programmes demandés par tranches de 6 h (LiveTv.LoadSlice)
// pour les chaînes visibles et un peu autour.
using System;
using System.Collections.Generic;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using NativeAIO.Core;
using Size = Tizen.NUI.Size;

namespace NativeAIO.Ui
{
    class LiveGuide
    {
        public const int ColW = 360, RulerH = 40, RowH = 70, RowIn = 62, PxPerMin = 6;
        const int BuildAround = 3, NumW = 44, LogoX = 56, LogoW = 96, LogoH = 54, NameX = LogoX + LogoW + 14, NameChars = 46;
        const int EdgeMin = 15, MarginMin = 60, LoadAroundHours = 3, HalfHour = 30, TextPad = 12, MinTextW = 44, BellD = 18;
        const int Marks = 14; // repères de la réglette : fenêtre (~3 h 50) et marges

        class Cell
        {
            public View Box;
            public TextLabel Text;
            public ImageView Bell;
            public LiveProgram P; // null : case d'une chaîne sans programme
            public DateTime Start, End;
        }

        class Row
        {
            public int Index;
            public View Col, LogoBox, Dot, Cells;
            public TextLabel Number, Name;
            public readonly List<Cell> Items = new List<Cell>();
            public DateTime DrawnFrom; // fenêtre pour laquelle les cases ont été faites
            public bool Dirty, Dead;
        }

        readonly int w, visible;
        readonly View root, hScroll, vTrack, colTrack, marksBox, nowLine, rail, thumb;
        readonly TextLabel[] markText = new TextLabel[Marks];
        readonly View[] markTick = new View[Marks];
        readonly Func<List<Channel>> items;
        readonly Func<int> total;
        readonly Func<string> playingId;
        readonly Action<string, Action> guard;
        readonly Dictionary<int, Row> rows = new Dictionary<int, Row>();
        // Tranches demandées (chaîne|début) et heure de la demande ; une demande restée 20 s sans
        // réponse est refaite.
        readonly Dictionary<string, int> pending = new Dictionary<string, int>();
        const int PendingMs = 20000;
        Animation vAnim, hAnim, railAnim;
        Timer builder;
        bool lit;

        public int Focus { get; private set; }
        public int Top { get; private set; }
        public DateTime At { get; private set; }   // heure regardée
        public DateTime Day { get; private set; }  // minuit du jour affiché
        public DateTime From { get; private set; } // début de la fenêtre des heures
        public int Visible => visible;
        public Action Moved;    // le focus a bougé (ou le programme regardé a changé)
        DateTime DayEnd => Day.AddDays(1);
        int WindowMin => (w - ColW) / PxPerMin;
        DateTime To => From.AddMinutes(WindowMin);
        List<Channel> Channels => items() ?? new List<Channel>();

        public LiveGuide(View parent, int x, int y, int w, int visible, Func<List<Channel>> items, Func<int> total,
            Func<string> playingId, Action<string, Action> guard)
        {
            this.w = w;
            this.visible = visible;
            this.items = items;
            this.total = total;
            this.playingId = playingId;
            this.guard = guard;
            int h = RulerH + visible * RowH;
            root = new View { Position = new Position(x, y), Size = new Size(w, h) };
            parent.Add(root);

            // Heures : tout ce qui glisse de gauche à droite, en minutes depuis minuit.
            hScroll = new View { Position = new Position(ColW, 0) };
            root.Add(hScroll);
            vTrack = new View { Position = new Position(0, RulerH) };
            hScroll.Add(vTrack);
            nowLine = new View { Size = new Size(2, visible * RowH - (RowH - RowIn)), Position = new Position(0, RulerH), BackgroundColor = new Color(0.937f, 0.267f, 0.267f, 1f) }; // bg-red-500 du web
            nowLine.Hide();
            hScroll.Add(nowLine);
            // Réglette : fond opaque sur toute la journée, les lignes passent dessous en glissant.
            var rulerBack = new View { Position = new Position(-MarginMin * PxPerMin, 0), Size = new Size((24 * 60 + 2 * MarginMin) * PxPerMin, RulerH), BackgroundColor = App.Background };
            hScroll.Add(rulerBack);
            marksBox = new View();
            hScroll.Add(marksBox);
            for (int i = 0; i < Marks; i++)
            {
                markTick[i] = new View { Size = new Size(1, RulerH - 12), Position = new Position(0, 6), BackgroundColor = Theme.Marked };
                markText[i] = new TextLabel { Size = new Size(HalfHour * PxPerMin - 16, RulerH), PointSize = Theme.SizeInfo, TextColor = Theme.Grey, VerticalAlignment = VerticalAlignment.Center };
                marksBox.Add(markTick[i]);
                marksBox.Add(markText[i]);
            }

            // Caches opaques : les cases hors de la fenêtre ne se voient pas.
            root.Add(new View { Position = new Position(-x, 0), Size = new Size(x + ColW, h), BackgroundColor = App.Background });
            root.Add(new View { Position = new Position(w, 0), Size = new Size(1920 - x - w, h), BackgroundColor = App.Background });

            colTrack = new View { Position = new Position(0, RulerH) };
            root.Add(colTrack);
            rail = new View { Position = new Position(w + 12, RulerH), Size = new Size(4, visible * RowH - (RowH - RowIn)), BackgroundColor = Theme.Faint }.Rounded(2);
            thumb = new View { Size = new Size(4, 40), BackgroundColor = Theme.White(0.35f) }.Rounded(2);
            rail.Add(thumb);
            rail.Hide();
            root.Add(rail);
            Day = DateTime.Today;
            From = At = DateTime.Now;
        }

        public void Show() => root.Show();
        public void Hide() => root.Hide();

        static float Px(DateTime t, DateTime day) => (float)((t - day).TotalMinutes * PxPerMin);
        float Px(DateTime t) => Px(t, Day);

        // ---- Programmes ----

        List<LiveProgram> Progs(int row)
        {
            List<Channel> l = Channels;
            return row >= 0 && row < l.Count ? LiveTv.Programs(l[row].Id, Day, DayEnd) : null;
        }

        // Le programme à l'heure donnée, ou le suivant (programmeAt du web).
        static LiveProgram ProgramAt(List<LiveProgram> l, DateTime at)
        {
            if (l == null) return null;
            foreach (LiveProgram p in l) if (LiveTv.Times(p, out _, out DateTime e) && e > at) return p;
            return null;
        }

        // Programme regardé (null : chaîne sans programme à cette heure).
        public LiveProgram Current => ProgramAt(Progs(Focus), At);

        // Début et fin de la case regardée, ramenés à la journée.
        void Span(out DateTime s, out DateTime e)
        {
            LiveProgram p = Current;
            if (p != null && LiveTv.Times(p, out s, out e))
            {
                if (s < Day) s = Day;
                if (e > DayEnd) e = DayEnd;
                return;
            }
            s = e = At;
        }

        // ---- Placement ----

        // Lignes refaites : sélection sur la ligne donnée, jour et heure donnés, sans animation.
        public void Reset(int focus, DateTime day, DateTime at)
        {
            foreach (Row r in rows.Values) Drop(r);
            rows.Clear();
            int n = Channels.Count;
            Focus = Math.Max(0, Math.Min(focus, n - 1));
            Top = Math.Max(0, Math.Min(Focus - visible / 2, n - visible));
            Day = day.Date;
            At = at < Day ? Day : at >= DayEnd ? DayEnd.AddMinutes(-1) : at;
            From = Clamp(Floor(At.AddMinutes(-HalfHour)));
            vAnim?.Stop();
            hAnim?.Stop();
            vTrack.PositionY = colTrack.PositionY = RulerH - Top * RowH;
            hScroll.PositionX = ColW - Px(From);
            PlaceMarks();
            PlaceNow();
            PlaceRail(false);
            ShowRail();
            BuildSoon();
            Load();
        }

        DateTime Floor(DateTime t) => Day.AddMinutes(Math.Floor((t - Day).TotalMinutes / HalfHour) * HalfHour);

        DateTime Clamp(DateTime from)
        {
            DateTime last = Floor(DayEnd.AddMinutes(-WindowMin + HalfHour - 1));
            if (from > last) from = last;
            return from < Day ? Day : from;
        }

        // Page suivante arrivée.
        public void Grew()
        {
            BuildSoon();
            PlaceRail(false);
            ShowRail();
            Load();
        }

        public void Clear()
        {
            builder?.Stop();
            builder = null;
            foreach (Row r in rows.Values) Drop(r);
            rows.Clear();
        }

        // Ligne d'une chaîne à refaire (rappel posé ou retiré).
        public void Redo(int row)
        {
            if (rows.TryGetValue(row, out Row r)) { r.Dirty = true; BuildSoon(); }
        }

        // ---- Touches ----

        // Ligne au-dessus ou en dessous, à la même heure ; faux si elle ne bouge pas.
        public bool Move(int next, bool slide = true)
        {
            int n = Channels.Count;
            if (n == 0) return false;
            next = Math.Max(0, Math.Min(n - 1, next));
            if (next == Focus) return false;
            int old = Focus;
            Focus = next;
            int newTop = Top;
            if (Focus < Top + 1) newTop = Focus - 1;
            else if (Focus > Top + visible - 2) newTop = Focus - visible + 2;
            newTop = Math.Max(0, Math.Min(newTop, Math.Max(0, n - visible)));
            if (newTop != Top) Scroll(newTop, slide);
            Follow(slide);
            Recolor(old);
            Recolor(Focus);
            Moved?.Invoke();
            return true;
        }

        // Programme d'avant (-1) ou d'après (1) ; faux si Gauche doit quitter la grille (début de
        // la journée), comme le web.
        public bool Step(int sign)
        {
            List<LiveProgram> l = Progs(Focus);
            LiveProgram cur = ProgramAt(l, At);
            DateTime at;
            if (cur == null || !LiveTv.Times(cur, out DateTime cs, out DateTime ce))
            {
                at = At.AddMinutes(sign * HalfHour);
                if (at < Day) return false;
                if (at >= DayEnd) { App.Current.KeyIgnored(); return true; }
            }
            else
            {
                int i = l.IndexOf(cur);
                LiveProgram next = i + sign >= 0 && i + sign < l.Count ? l[i + sign] : null;
                if (next != null && LiveTv.Times(next, out DateTime ns, out DateTime ne) && ne > Day && ns < DayEnd)
                    at = ns < Day ? Day : ns;
                else if (sign < 0)
                {
                    // Rien d'avant dans ce qui est reçu : début de la journée, ou tranche d'avant
                    // pas encore là (l'heure recule, la tranche est demandée, la case suivra).
                    if (cs <= Day) return false;
                    at = cs.AddMinutes(-1);
                }
                else
                {
                    if (ce >= DayEnd) { App.Current.KeyIgnored(); return true; }
                    at = ce;
                }
            }
            LiveProgram before = cur;
            At = at;
            Follow(true);
            if (ProgramAt(Progs(Focus), At) != before || before == null) Recolor(Focus);
            Moved?.Invoke();
            return true;
        }

        // La fenêtre des heures suit la case regardée si elle sort de la vue (marge de 15 min).
        void Follow(bool slide)
        {
            Span(out DateTime s, out DateTime e);
            if (e > From.AddMinutes(EdgeMin) && s < To.AddMinutes(-EdgeMin)) return;
            DateTime next = Clamp(Floor(s.AddMinutes(-EdgeMin)));
            if (next == From) return;
            From = next;
            hAnim?.Stop();
            float to = ColW - Px(From);
            if (slide)
            {
                hAnim = new Animation(Theme.Slide);
                hAnim.AnimateTo(hScroll, "PositionX", to, Theme.Ease());
                hAnim.Play();
            }
            else hScroll.PositionX = to;
            PlaceMarks();
            foreach (Row r in rows.Values) r.Dirty = true; // textes ramenés au début de la fenêtre
            BuildSoon();
            Load();
        }

        void Scroll(int newTop, bool slide)
        {
            int oldTop = Top;
            Top = newTop;
            BuildSoon();
            Load();
            vAnim?.Stop();
            float y = RulerH - Top * RowH;
            if (!slide)
            {
                vTrack.PositionY = colTrack.PositionY = y;
                foreach (Row r in rows.Values) Fade(r, r.Index >= Top && r.Index < Top + visible ? 1f : 0f);
                PlaceRail(false);
                return;
            }
            var a = new Animation(Theme.Slide * 2);
            a.AnimateTo(vTrack, "PositionY", y, 0, Theme.Slide, Theme.Ease());
            a.AnimateTo(colTrack, "PositionY", y, 0, Theme.Slide, Theme.Ease());
            foreach (Row r in rows.Values)
            {
                bool was = r.Index >= oldTop && r.Index < oldTop + visible;
                bool now = r.Index >= Top && r.Index < Top + visible;
                if (was && !now) { a.AnimateTo(r.Col, "Opacity", 0f, 0, 100); a.AnimateTo(r.Cells, "Opacity", 0f, 0, 100); }
                else if (!was && now)
                {
                    Fade(r, 0f);
                    a.AnimateTo(r.Col, "Opacity", 1f, Theme.Slide, Theme.Slide * 2);
                    a.AnimateTo(r.Cells, "Opacity", 1f, Theme.Slide, Theme.Slide * 2);
                }
                else Fade(r, now ? 1f : 0f);
            }
            a.Play();
            vAnim = a;
            PlaceRail(true);
        }

        static void Fade(Row r, float o) { r.Col.Opacity = o; r.Cells.Opacity = o; }

        // ---- Dessin ----

        // Case regardée en blanc si la grille a le focus (on).
        public void Paint(bool on)
        {
            lit = on;
            foreach (Row r in rows.Values) Recolor(r);
        }

        // Heure qui passe (toutes les 30 s) : trait rouge et couleurs des cases.
        public void Tick()
        {
            PlaceNow();
            foreach (Row r in rows.Values) Recolor(r);
            Load(); // tranches de plus de 10 minutes redemandées
        }

        void Recolor(int row)
        {
            if (rows.TryGetValue(row, out Row r)) Recolor(r);
        }

        void Recolor(Row r)
        {
            LiveProgram focused = lit && r.Index == Focus ? Current : null;
            bool focusEmpty = lit && r.Index == Focus && focused == null;
            DateTime now = DateTime.Now;
            foreach (Cell c in r.Items)
            {
                bool on = c.P == null ? focusEmpty : c.P == focused;
                Color back, text;
                if (on) { back = Color.White; text = Theme.Ink; }
                else if (c.P == null) { back = Theme.Faint; text = Theme.Grey; }
                else if (c.Start <= now && now < c.End) { back = Theme.Marked; text = Color.White; }
                else if (c.End <= now) { back = Theme.Faint; text = Theme.White(0.35f); }
                else { back = Theme.Surface; text = Color.White; }
                c.Box.BackgroundColor = back;
                if (c.Text != null) c.Text.TextColor = text;
                if (c.Bell != null) c.Bell.Color = on ? Theme.Ink : Color.White;
            }
            string playing = playingId();
            if (r.Index < Channels.Count && Channels[r.Index].Id == playing) r.Dot.Show(); else r.Dot.Hide();
        }

        // Point sur la chaîne lue.
        public void RecolorDots()
        {
            string playing = playingId();
            foreach (Row r in rows.Values)
                if (r.Index < Channels.Count && Channels[r.Index].Id == playing) r.Dot.Show(); else r.Dot.Hide();
        }

        void PlaceMarks()
        {
            DateTime first = From.AddMinutes(-MarginMin);
            for (int i = 0; i < Marks; i++)
            {
                DateTime t = first.AddMinutes(i * HalfHour);
                if (t < Day || t >= DayEnd) { markText[i].Hide(); markTick[i].Hide(); continue; }
                float x = Px(t);
                markTick[i].PositionX = x;
                markText[i].PositionX = x + 8;
                markText[i].Text = t.ToString("HH:mm");
                markText[i].Show();
                markTick[i].Show();
            }
        }

        void PlaceNow()
        {
            DateTime now = DateTime.Now;
            if (now < Day || now >= DayEnd) { nowLine.Hide(); return; }
            nowLine.PositionX = Px(now) - 1;
            nowLine.Show();
        }

        void ShowRail()
        {
            if (Math.Max(total(), Channels.Count) > visible) rail.Show(); else rail.Hide();
        }

        void PlaceRail(bool slide)
        {
            int n = Math.Max(total(), Channels.Count);
            if (n <= visible) return;
            float h = rail.SizeHeight;
            float th = Math.Max(24f, h * visible / n);
            float ty = (h - th) * Top / Math.Max(1, n - visible);
            thumb.SizeHeight = th;
            railAnim?.Stop();
            if (!slide) { thumb.PositionY = ty; return; }
            railAnim = new Animation(Theme.Slide);
            railAnim.AnimateTo(thumb, "PositionY", ty, Theme.Ease());
            railAnim.Play();
        }

        // ---- Lignes, faites une par tour de boucle ----

        void BuildSoon()
        {
            if (builder != null) return;
            builder = new Timer(1);
            builder.Tick += (s, e) =>
            {
                bool more = false;
                guard("Guide", () => more = BuildOne());
                if (!more) builder = null;
                return more;
            };
            builder.Start();
        }

        // Fait ou refait une ligne : la regardée d'abord, puis les visibles, puis les voisines.
        // Rend vrai s'il en reste.
        bool BuildOne()
        {
            int n = Channels.Count;
            int from = Math.Max(0, Top - BuildAround), to = Math.Min(n, Top + visible + BuildAround);
            var gone = new List<int>();
            foreach (var kv in rows) if (kv.Key < from || kv.Key >= to) gone.Add(kv.Key);
            foreach (int i in gone) { Drop(rows[i]); rows.Remove(i); }
            int pick = -1;
            if (Focus >= from && Focus < to && Needs(Focus)) pick = Focus;
            for (int i = Top; pick < 0 && i < Math.Min(to, Top + visible); i++) if (Needs(i)) pick = i;
            for (int i = from; pick < 0 && i < to; i++) if (Needs(i)) pick = i;
            if (pick < 0) return false;
            long t0 = Probe.Now;
            if (rows.TryGetValue(pick, out Row r)) DrawCells(r);
            else rows[pick] = MakeRow(pick);
            long ms = Probe.Now - t0;
            if (ms > 30) Probe.Log("guide", $"ligne {pick + 1} faite en {ms} ms");
            return true;
        }

        bool Needs(int i) => !rows.TryGetValue(i, out Row r) || r.Dirty;

        Row MakeRow(int i)
        {
            Channel c = Channels[i];
            var r = new Row { Index = i };
            float o = i >= Top && i < Top + visible ? 1f : 0f;
            r.Col = new View { Position = new Position(0, i * RowH), Size = new Size(ColW, RowIn), Opacity = o };
            r.Number = new TextLabel { Size = new Size(NumW, RowIn), PointSize = Theme.SizeInfo, TextColor = Theme.Grey, Text = LiveTv.NumberOf(c), HorizontalAlignment = HorizontalAlignment.End, VerticalAlignment = VerticalAlignment.Center };
            r.Col.Add(r.Number);
            r.LogoBox = new View { Position = new Position(LogoX, (RowIn - LogoH) / 2), Size = new Size(LogoW, LogoH), BackgroundColor = Theme.Surface }.Rounded(Theme.RadiusSmall);
            r.Col.Add(r.LogoBox);
            r.Dot = new View { Position = new Position(LogoW - 13, 5), Size = new Size(8, 8), BackgroundColor = Theme.Accent }.Rounded(4);
            r.LogoBox.Add(r.Dot);
            r.Name = new TextLabel { Position = new Position(NameX, 0), Size = new Size(ColW - NameX - 16, RowIn), PointSize = Theme.SizeInfo, TextColor = Color.White, MultiLine = true, VerticalAlignment = VerticalAlignment.Center, Text = Pictures.Cut(c.Name ?? "", NameChars) };
            r.Col.Add(r.Name);
            colTrack.Add(r.Col);
            r.Cells = new View { Position = new Position(0, i * RowH), Opacity = o };
            vTrack.Add(r.Cells);
            DrawCells(r);
            string url = LiveTv.Logo(c, LogoW * 2);
            if (url != null)
                ImageCache.Request(url, () => r.Dead ? int.MaxValue : Math.Abs(r.Index - Focus), path => guard("GuideLogo", () => OnLogo(r, path)));
            return r;
        }

        void OnLogo(Row r, string path)
        {
            if (r.Dead || path == null) return;
            ImageView v = ChannelList.Fit(path, LogoW - 8, LogoH - 8, false);
            if (v == null) return;
            v.Position = new Position((LogoW - v.Size.Width) / 2, (LogoH - v.Size.Height) / 2);
            r.LogoBox.Add(v);
            r.Dot.RaiseToTop();
        }

        // Cases de la ligne autour de la fenêtre (1 h de marge de chaque côté, pour le glissement).
        void DrawCells(Row r)
        {
            foreach (Cell c in r.Items) { c.Box.Unparent(); c.Box.Dispose(); }
            r.Items.Clear();
            r.Dirty = false;
            r.DrawnFrom = From;
            DateTime a = From.AddMinutes(-MarginMin), b = To.AddMinutes(MarginMin);
            if (a < Day) a = Day;
            if (b > DayEnd) b = DayEnd;
            List<LiveProgram> l = Progs(r.Index);
            bool any = false;
            if (l != null)
                foreach (LiveProgram p in l)
                {
                    if (!LiveTv.Times(p, out DateTime s, out DateTime e)) continue;
                    any = true;
                    DateTime cs = s < Day ? Day : s, ce = e > DayEnd ? DayEnd : e;
                    if (ce <= a || cs >= b) continue;
                    AddCell(r, p, cs, ce, p.Name, LiveTv.HasReminder(p.Id));
                }
            if (!any)
                AddCell(r, null, a, b, r.Index < Channels.Count ? Channels[r.Index].Name : "", false);
            Recolor(r);
        }

        void AddCell(Row r, LiveProgram p, DateTime s, DateTime e, string text, bool bell)
        {
            float x = Px(s), cw = Px(e) - x;
            var c = new Cell { P = p, Start = s, End = e };
            if (p != null && LiveTv.Times(p, out DateTime ps, out DateTime pe)) { c.Start = ps; c.End = pe; }
            c.Box = new View { Position = new Position(x + 2, 0), Size = new Size(Math.Max(1, cw - 4), RowIn) }.Rounded(Theme.RadiusSmall);
            // Texte au début de la partie visible de la case (sticky du web).
            float off = Math.Max(0, Px(From) - x);
            float tw = cw - 4 - off - 2 * TextPad;
            if (tw >= MinTextW && !string.IsNullOrEmpty(text))
            {
                float tx = off + TextPad;
                if (bell && tw >= MinTextW + BellD + 8)
                {
                    c.Bell = new ImageView(Tizen.Applications.Application.Current.DirectoryInfo.Resource + "icons/bell.png") { Position = new Position(tx, (RowIn - BellD) / 2), Size = new Size(BellD, BellD) };
                    c.Box.Add(c.Bell);
                    tx += BellD + 8;
                    tw -= BellD + 8;
                }
                c.Text = new TextLabel { Position = new Position(tx, 0), Size = new Size(tw, RowIn), PointSize = Theme.SizeBody, Text = text, Ellipsis = true, VerticalAlignment = VerticalAlignment.Center };
                c.Box.Add(c.Text);
            }
            r.Cells.Add(c.Box);
            r.Items.Add(c);
        }

        static void Drop(Row r)
        {
            r.Dead = true;
            r.Col.Unparent();
            r.Col.Dispose();
            r.Cells.Unparent();
            r.Cells.Dispose();
        }

        // ---- Programmes demandés ----

        // Tranches de la fenêtre (3 h de plus de chaque côté) pour les lignes visibles et voisines,
        // une requête par tranche pour les chaînes qui ne l'ont pas.
        void Load()
        {
            List<Channel> l = Channels;
            int from = Math.Max(0, Top - BuildAround), to = Math.Min(l.Count, Top + visible + BuildAround);
            if (from >= to) return;
            DateTime a = From.AddHours(-LoadAroundHours), b = To.AddHours(LoadAroundHours);
            if (a < Day) a = Day;
            if (b > DayEnd) b = DayEnd;
            for (DateTime s = LiveTv.SliceOf(a); s < b; s = s.AddHours(LiveTv.SliceHours))
            {
                var ids = new List<string>();
                for (int i = from; i < to; i++)
                {
                    string id = l[i].Id;
                    if (id != null && !LiveTv.HasSlice(id, s) && !Pending(id + "|" + s.Ticks)) ids.Add(id);
                }
                if (ids.Count > 0) Fetch(ids, s);
            }
        }

        bool Pending(string key) =>
            pending.TryGetValue(key, out int at) && unchecked(Environment.TickCount - at) < PendingMs;

        async void Fetch(List<string> ids, DateTime slice)
        {
            foreach (string id in ids) pending[id + "|" + slice.Ticks] = Environment.TickCount;
            long t0 = Probe.Now;
            Probe.Log("guide", $"tranche {slice:dd/MM HH}h demandée : {ids.Count} chaînes");
            int n = -1;
            try { n = await LiveTv.LoadSlice(ids, slice); }
            catch (Exception e) { Probe.Log("guide", "programmes : " + e.Message); }
            guard("GuideLoaded", () =>
            {
                foreach (string id in ids) pending.Remove(id + "|" + slice.Ticks);
                if (n < 0) return;
                Probe.Log("guide", $"tranche {slice:dd/MM HH}h : {ids.Count} chaînes, {n} programmes en {Probe.Now - t0} ms");
                var set = new HashSet<string>(ids);
                bool focusRow = false;
                List<Channel> l = Channels;
                foreach (Row r in rows.Values)
                    if (r.Index < l.Count && set.Contains(l[r.Index].Id)) { r.Dirty = true; if (r.Index == Focus) focusRow = true; }
                BuildSoon();
                if (focusRow) Moved?.Invoke();
            });
        }
    }
}
