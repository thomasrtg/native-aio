// Liste de chaînes de la TV en direct (étape 1), commune à l'écran des chaînes et au menu
// « Canaux » du plein écran (ChannelsSheet du web) : numéro, logo, nom, programme en cours ;
// point à l'accent sur le logo de la chaîne lue. Fenêtre fixe (charte) : les lignes glissent,
// seules les lignes entières se voient ; lignes faites près de la fenêtre, détruites loin d'elle ;
// fond blanc de la ligne regardée qui glisse (Ui/Highlight.cs) ; curseur de défilement à droite,
// sur le total du groupe, chargé ou non (comme le web). Étape 2 : cœur rouge au bout de la ligne
// d'une chaîne favorite (le web le met après le nom ; ici à place fixe, sans mesurer le nom).
using System;
using System.Collections.Generic;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using NativeAIO.Core;
using Size = Tizen.NUI.Size;

namespace NativeAIO.Ui
{
    class ChannelList
    {
        public const int RowH = 88, RowIn = 80;
        const int BuildAround = 3, NumX = 8, NumW = 56, LogoX = 76, LogoW = 112, LogoH = 64, NameX = LogoX + LogoW + 20, HeartD = 22;

        class Row
        {
            public int Index;
            public View Root, LogoBox, Dot;
            public TextLabel Number, Name, Prog;
            public bool Dead;
        }

        readonly int y, w, visible;
        readonly View track, rail, thumb;
        readonly Highlight light;
        readonly Func<List<Channel>> items;
        readonly Func<int> total;
        readonly Func<string> playingId;
        readonly Action<string, Action> guard;
        readonly Dictionary<int, Row> rows = new Dictionary<int, Row>();
        Animation scrollAnim, railAnim;
        Timer builder; // gardé dans un champ, sinon il s'arrête
        bool lit, lightOn;

        public int Focus { get; private set; }
        public int Top { get; private set; }
        public int Visible => visible;
        int NameW => w - NameX - 20;
        List<Channel> Channels => items() ?? new List<Channel>();

        // Liste posée dans parent en (x, y), large de w, visible lignes entières.
        public ChannelList(View parent, int x, int y, int w, int visible, Func<List<Channel>> items, Func<int> total,
            Func<string> playingId, Action<string, Action> guard)
        {
            this.y = y;
            this.w = w;
            this.visible = visible;
            this.items = items;
            this.total = total;
            this.playingId = playingId;
            this.guard = guard;
            track = new View { Position = new Position(x, y) };
            parent.Add(track);
            light = new Highlight(0, w, Theme.RadiusLarge);
            light.View.Hide();
            track.Add(light.View);
            rail = new View { Position = new Position(x + w + 12, y), Size = new Size(4, visible * RowH - (RowH - RowIn)), BackgroundColor = Theme.Faint }.Rounded(2);
            thumb = new View { Size = new Size(4, 40), BackgroundColor = Theme.White(0.35f) }.Rounded(2);
            rail.Add(thumb);
            rail.Hide();
            parent.Add(rail);
        }

        // Lignes refaites, la sélection sur la ligne donnée, sans animation.
        public void Reset(int focus)
        {
            foreach (Row r in rows.Values) Drop(r);
            rows.Clear();
            int n = Channels.Count;
            Focus = Math.Max(0, Math.Min(focus, n - 1));
            Top = Math.Max(0, Math.Min(Focus - visible / 2, n - visible));
            scrollAnim?.Stop();
            track.PositionY = y - Top * RowH;
            BuildRows();
            PlaceRail(false);
            Paint(lit, false);
        }

        // Page suivante arrivée : lignes et curseur remis à jour.
        public void Grew()
        {
            BuildRows();
            PlaceRail(false);
        }

        // Lignes refaites à leur place (une favorite ajoutée ou retirée).
        public void Redo()
        {
            foreach (Row r in rows.Values) Drop(r);
            rows.Clear();
            BuildRows();
        }

        public void Clear()
        {
            builder?.Stop();
            builder = null;
            foreach (Row r in rows.Values) Drop(r);
            rows.Clear();
            light.Stop();
        }

        // Déplace la sélection ; faux si elle ne bouge pas.
        public bool Move(int next, bool slide = true)
        {
            int n = Channels.Count;
            if (n == 0) return false;
            next = Math.Max(0, Math.Min(n - 1, next));
            if (next == Focus && slide) return false;
            Focus = next;
            int newTop = Top;
            if (Focus < Top + 1) newTop = Focus - 1;
            else if (Focus > Top + visible - 2) newTop = Focus - visible + 2;
            newTop = Math.Max(0, Math.Min(newTop, Math.Max(0, n - visible)));
            if (newTop != Top) Scroll(newTop, slide);
            Paint(lit, slide);
            if (slide) BuildSoon();
            return true;
        }

        // Fond blanc sur la ligne regardée si la liste a le focus (on).
        public void Paint(bool on, bool slide)
        {
            lit = on;
            on = on && Channels.Count > 0;
            if (!on) { light.Stop(); light.View.Hide(); lightOn = false; Recolor(); return; }
            float ly = Focus * RowH;
            if (slide && lightOn) light.SlideTo(ly, RowIn, Recolor);
            else { light.Place(ly, RowIn); light.View.Show(); lightOn = true; Recolor(); }
        }

        // Textes foncés sur la ligne regardée ; point sur la chaîne lue.
        public void Recolor()
        {
            foreach (Row r in rows.Values) Tint(r, lit && r.Index == Focus);
        }

        public void ShowRail()
        {
            if (Math.Max(total(), Channels.Count) > visible) rail.Show(); else rail.Hide();
        }

        // Lignes faites au tour de boucle suivant (pas pendant le traitement d'une touche).
        void BuildSoon()
        {
            if (builder != null) return;
            builder = new Timer(1);
            builder.Tick += (s, e) => { builder = null; guard("Build", BuildRows); return false; };
            builder.Start();
        }

        void BuildRows()
        {
            int from = Math.Max(0, Top - BuildAround), to = Math.Min(Channels.Count, Top + visible + BuildAround);
            var gone = new List<int>();
            foreach (var kv in rows) if (kv.Key < from || kv.Key >= to) gone.Add(kv.Key);
            foreach (int i in gone) { Drop(rows[i]); rows.Remove(i); }
            for (int i = from; i < to; i++) if (!rows.ContainsKey(i)) rows[i] = MakeRow(i);
        }

        Row MakeRow(int i)
        {
            Channel c = Channels[i];
            var r = new Row { Index = i };
            r.Root = new View { Position = new Position(0, i * RowH), Size = new Size(w, RowIn) };
            r.Root.Opacity = i >= Top && i < Top + visible ? 1f : 0f;
            r.Number = new TextLabel { Position = new Position(NumX, 0), Size = new Size(NumW, RowIn), PointSize = Theme.SizeInfo, Text = LiveTv.NumberOf(c), HorizontalAlignment = HorizontalAlignment.End, VerticalAlignment = VerticalAlignment.Center };
            r.Root.Add(r.Number);
            r.LogoBox = new View { Position = new Position(LogoX, (RowIn - LogoH) / 2), Size = new Size(LogoW, LogoH), BackgroundColor = Theme.Surface }.Rounded(Theme.RadiusSmall);
            r.Root.Add(r.LogoBox);
            r.Dot = new View { Position = new Position(LogoW - 14, 6), Size = new Size(8, 8), BackgroundColor = Theme.Accent }.Rounded(4);
            r.LogoBox.Add(r.Dot);
            string prog = c.CurrentProgram?.Name;
            bool two = !string.IsNullOrEmpty(prog);
            bool fav = LiveTv.IsFavorite(c);
            int nameW = fav ? NameW - HeartD - 12 : NameW;
            if (fav)
                r.Root.Add(new ImageView(Tizen.Applications.Application.Current.DirectoryInfo.Resource + "icons/heart_solid.png")
                {
                    Position = new Position(NameX + NameW - HeartD, two ? 15 : (RowIn - HeartD) / 2),
                    Size = new Size(HeartD, HeartD),
                });
            r.Name = new TextLabel { Position = new Position(NameX, two ? 8 : 0), Size = new Size(nameW, two ? 36 : RowIn), PointSize = Theme.SizeBody, Text = c.Name ?? "", Ellipsis = true, VerticalAlignment = two ? VerticalAlignment.Bottom : VerticalAlignment.Center };
            r.Root.Add(r.Name);
            if (two)
            {
                r.Prog = new TextLabel { Position = new Position(NameX, 44), Size = new Size(NameW, 28), PointSize = Theme.SizeInfo, Text = prog, Ellipsis = true, VerticalAlignment = VerticalAlignment.Top };
                r.Root.Add(r.Prog);
            }
            track.Add(r.Root);
            Tint(r, lit && i == Focus);
            string url = LiveTv.Logo(c, LogoW * 2);
            if (url != null)
                ImageCache.Request(url, () => r.Dead ? int.MaxValue : Math.Abs(r.Index - Focus), path => guard("Logo", () => OnLogo(r, path)));
            return r;
        }

        void OnLogo(Row r, string path)
        {
            if (r.Dead || path == null) return;
            ImageView v = Fit(path, LogoW - 8, LogoH - 8);
            if (v == null) return;
            v.Position = new Position((LogoW - v.Size.Width) / 2, (LogoH - v.Size.Height) / 2);
            r.LogoBox.Add(v);
            r.Dot.RaiseToTop();
        }

        // Image tenue dans w×h sans être déformée (« object-contain » du web) ; grow : agrandie si
        // elle est plus petite (sinon gardée à sa taille, comme le web).
        public static ImageView Fit(string path, int w, int h, bool grow = true)
        {
            Pictures.ImageSize(path, out int iw, out int ih);
            if (iw > 0 && ih > 0)
            {
                double k = Math.Min(w / (double)iw, h / (double)ih);
                if (!grow) k = Math.Min(1, k);
                w = Math.Max(1, (int)(iw * k));
                h = Math.Max(1, (int)(ih * k));
            }
            return Pictures.Decoded(path, w, h);
        }

        static void Drop(Row r)
        {
            r.Dead = true;
            r.Root.Unparent();
            r.Root.Dispose();
        }

        void Tint(Row r, bool on)
        {
            Color main = on ? Theme.Ink : Color.White;
            Color sub = on ? Theme.Ink : Theme.Grey;
            string playing = playingId();
            if (r.Index < Channels.Count && Channels[r.Index].Id == playing) r.Dot.Show(); else r.Dot.Hide();
            r.Number.TextColor = sub;
            r.Name.TextColor = main;
            if (r.Prog != null) r.Prog.TextColor = sub;
        }

        // La liste glisse ; une ligne qui sort s'efface en 0,1 s, une ligne qui entre apparaît
        // en 0,2 s à la fin du défilement (charte : listes à fenêtre fixe).
        void Scroll(int newTop, bool slide)
        {
            int oldTop = Top;
            Top = newTop;
            BuildRows();
            scrollAnim?.Stop();
            if (!slide)
            {
                track.PositionY = y - Top * RowH;
                foreach (Row r in rows.Values) r.Root.Opacity = r.Index >= Top && r.Index < Top + visible ? 1f : 0f;
                PlaceRail(false);
                return;
            }
            var a = new Animation(Theme.Slide * 2);
            a.AnimateTo(track, "PositionY", (float)(y - Top * RowH), 0, Theme.Slide, Theme.Ease());
            foreach (Row r in rows.Values)
            {
                bool was = r.Index >= oldTop && r.Index < oldTop + visible;
                bool now = r.Index >= Top && r.Index < Top + visible;
                if (was && !now) a.AnimateTo(r.Root, "Opacity", 0f, 0, 100);
                else if (!was && now) { r.Root.Opacity = 0f; a.AnimateTo(r.Root, "Opacity", 1f, Theme.Slide, Theme.Slide * 2); }
                else r.Root.Opacity = now ? 1f : 0f;
            }
            a.Play();
            scrollAnim = a;
            PlaceRail(true);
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
    }
}
