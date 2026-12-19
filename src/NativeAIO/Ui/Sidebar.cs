// Barre latérale (module 13), comme la version web : une colonne d'icônes dans la marge
// de gauche des écrans principaux (Accueil, Découvrir, Recherche, Favoris, Historique,
// Calendrier, Paramètres), dans l'ordre de la version web. TV en direct (2026-12-10) : au-dessus
// du Calendrier (choix de l'auteur), seulement si le serveur a des chaînes (LiveTv.Check).
// - En haut, le profil (photo, sinon l'initiale) : OK ouvre « Qui regarde ? ».
// - Puis les sections, Paramètres tout en bas. Icônes Boxicons de la version web.
// - On y entre par Gauche depuis le bord gauche d'un écran ; Droite ou Retour en sort.
// - Icônes seules par défaut (choix de l'auteur). Option Interface : les noms apparaissent sur un dégradé
//   pendant le focus, comme dans TvRail du web.
using System;
using System.Collections.Generic;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using NativeAIO.Core;
using NativeAIO.Screens;
using Size = Tizen.NUI.Size;

namespace NativeAIO.Ui
{
    class Sidebar
    {
        const int D = 56, X = 20, IconSize = 32, TopY = 60, FirstY = 164, Step = 72, BottomY = 964;
        const int TipH = 44, LabelX = X + D + 16, OpenWidth = 300, ShadeWidth = 680;

        class Entry
        {
            public string Section, TextKey;
            public Func<Screen> Make; // null : l'accueil
            public int Y;
            public bool Hidden; // section absente (TV en direct sans chaînes)
            public View Box;
            public ImageView Light, Dark;
            public TextLabel Label;
        }

        readonly Navigator nav;
        readonly List<Entry> entries = new List<Entry>();
        View ring, avatar, tip;
        TextLabel initial, tipLabel;
        ImageView photo;
        View panel, activePage, highlight;
        Animation fade;
        bool expanded;
        string current, userShown, photoUrl;
        int focus;
        Func<string> message; // remplace le nom du profil dans la bulle (chargement, erreur)
        Screen owner; // écran qui a prêté son focus

        public View View { get; } = new View { Size = new Size(X + D + 20, 1080) };
        public bool Focused { get; private set; }

        public Sidebar(Navigator nav)
        {
            this.nav = nav;
            View.Hide();

            // Profil : contour (blanc, puis liseré sombre) caché hors focus, rond à l'accent du
            // thème avec l'initiale, photo par-dessus quand le serveur en a une.
            ring = Theme.RoundRing(D);
            ring.Position = new Position(X - Theme.RingOut, TopY - Theme.RingOut);
            ring.Hide();
            View.Add(ring);
            avatar = new View { Position = new Position(X, TopY), Size = new Size(D, D), BackgroundColor = Theme.Accent }.Rounded(D / 2);
            initial = new TextLabel
            {
                Size = new Size(D, D),
                PointSize = Theme.SizeBody,
                TextColor = Theme.OnAccent,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            avatar.Add(initial);
            View.Add(avatar);
            entries.Add(new Entry { Section = "profile", Y = TopY });

            Add("home", "nav_home", "nav.home", null, FirstY);
            Add("discover", "nav_compass", "nav.discover", () => new DiscoverScreen(), FirstY + Step);
            Add("search", "nav_search", "nav.search", () => new SearchScreen(), FirstY + 2 * Step);
            Add("favorites", "nav_heart", "nav.favorites", () => new FavoritesScreen(), FirstY + 3 * Step);
            Add("history", "nav_history", "nav.history", () => new HistoryScreen(), FirstY + 4 * Step);
            Add("live", "nav_tv", "nav.live", () => new LiveScreen(), FirstY + 5 * Step);
            Add("calendar", "nav_calendar", "nav.calendar", () => new CalendarScreen(), FirstY + 6 * Step);
            Add("settings", "nav_cog", "nav.settings", () => new SettingsScreen(), BottomY);
            Layout();

            tip = new View { Size = new Size(200, TipH), BackgroundColor = Theme.Panel }.Rounded(Theme.RadiusLarge);
            tipLabel = new TextLabel { Size = new Size(200, TipH), PointSize = Theme.SizeBody, TextColor = Color.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            tip.Add(tipLabel);
            tip.Hide();
            View.Add(tip);
        }

        // Créé à la première ouverture avec l'option activée. Le fond est opaque sous le
        // texte, puis s'estompe. Le volet ne déplace ni les icônes ni le contenu.
        void BuildPanel()
        {
            panel = Gradient.Make(new Position(0, 0), new Size(ShadeWidth, 1080), true, t =>
            {
                float u = Math.Max(0f, 2f * t - 1f);
                return 1f - u * u * (3f - 2f * u);
            });
            panel.Opacity = 0;
            View.Add(panel);
            panel.LowerToBottom();
            activePage = Pill(Theme.White(0.10f));
            highlight = Pill(Theme.Chosen);
            panel.Add(new View { Position = new Position(X + 12, 139), Size = new Size(OpenWidth - 24, 1), BackgroundColor = Theme.Marked });
            foreach (Entry e in entries)
            {
                e.Label = NameAt(e.Y);
                if (e.Hidden) e.Label.Hide();
            }
            ApplyTexts();
        }

        View Pill(Color color)
        {
            var pill = new View { PositionX = X, Size = new Size(OpenWidth, D), BackgroundColor = color }.Rounded(D / 2);
            panel.Add(pill);
            return pill;
        }

        TextLabel NameAt(int y)
        {
            var label = new TextLabel
            {
                Position = new Position(LabelX, y), Size = new Size(X + OpenWidth - LabelX - 20, D),
                VerticalAlignment = VerticalAlignment.Center, PointSize = Theme.SizeHeading,
                FontStyle = Theme.SemiBold(), TextColor = Theme.Grey, Ellipsis = true
            };
            panel.Add(label);
            return label;
        }

        void Add(string section, string icon, string textKey, Func<Screen> make, int y)
        {
            var e = new Entry { Section = section, TextKey = textKey, Make = make, Y = y };
            e.Box = new View { Position = new Position(X, y), Size = new Size(D, D) }.Rounded(D / 2);
            int o = (D - IconSize) / 2;
            e.Light = new ImageView { Position = new Position(o, o), Size = new Size(IconSize, IconSize), ResourceUrl = Theme.IconPath(icon) };
            e.Dark = new ImageView { Position = new Position(o, o), Size = new Size(IconSize, IconSize), ResourceUrl = Theme.IconPath(icon + "_dark") };
            e.Dark.Hide();
            e.Box.Add(e.Light);
            e.Box.Add(e.Dark);
            View.Add(e.Box);
            entries.Add(e);
        }

        // L'écran visible a changé : barre montrée ou cachée, section en cours marquée.
        public void Sync(Screen top)
        {
            string s = top?.SidebarSection;
            if (Focused) Leave();
            message = null;
            if (s == null) { View.Hide(); return; }
            current = s;
            View.Show();
            if (userShown != Session.UserId) { ShowUser(); CheckLive(); }
            else if (liveShown != LiveTv.Shown) Layout(); // réglage « TV en direct » changé
            ApplyTheme(); // thème changé dans les Paramètres
            Paint();
        }

        bool liveShown; // entrée « TV en direct » montrée à la dernière mise en place

        // TV en direct : entrée montrée une fois que le serveur dit avoir des chaînes, sauf si le
        // réglage « TV en direct » la masque.
        async void CheckLive()
        {
            Layout();
            try { if (!await LiveTv.Check()) return; }
            catch (Exception) { return; }
            if (Focused) Leave();
            Layout();
            Paint();
        }

        // Place des sections : les unes sous les autres, sans trou pour une section absente ;
        // Paramètres reste en bas.
        void Layout()
        {
            int y = FirstY;
            foreach (Entry e in entries)
            {
                if (e.Box == null) continue;
                if (e.Section == "live") e.Hidden = !(liveShown = LiveTv.Shown);
                if (e.Hidden) { e.Box.Hide(); e.Label?.Hide(); continue; }
                e.Box.Show();
                e.Label?.Show();
                if (e.Section == "settings") continue;
                e.Y = y;
                e.Box.Position = new Position(X, y);
                if (e.Label != null) e.Label.PositionY = y;
                y += Step;
            }
        }

        async void ShowUser()
        {
            userShown = Session.UserId;
            string name = Session.UserName ?? "";
            initial.Text = name.Length > 0 ? name.Substring(0, 1).ToUpperInvariant() : "?";
            if (photo != null) { photo.Unparent(); photo.Dispose(); photo = null; photoUrl = null; }
            string url = null;
            try { url = Accounts.Avatar(await Accounts.Users()); }
            catch (Exception) { }
            if (url == null || userShown != Session.UserId || url == photoUrl) return;
            photoUrl = url;
            // Comme « Qui regarde ? » : image distante sans DesiredWidth/Height (plante sinon).
            photo = new ImageView { Size = new Size(D, D), ResourceUrl = url }.Rounded(D / 2);
            avatar.Add(photo);
        }

        // Thème changé : rond du profil à l'accent, initiale claire ou sombre.
        public void ApplyTheme()
        {
            avatar.BackgroundColor = Theme.Accent;
            initial.TextColor = Theme.OnAccent;
        }

        public void ApplyTexts()
        {
            if (panel != null)
            {
                foreach (Entry e in entries)
                    if (e.TextKey != null) e.Label.Text = Lang.T(e.TextKey);
            }
            if (Focused) ShowTip();
        }

        void Expand(bool show)
        {
            if (expanded == show) return;
            expanded = show;
            fade?.Stop();
            if (show)
            {
                if (panel == null) BuildPanel();
                entries[0].Label.Text = string.IsNullOrWhiteSpace(Session.UserName)
                    ? Lang.T("home.switch_user") : Session.UserName;
                panel.Show();
            }
            var a = new Animation(Theme.Slide);
            a.AnimateTo(panel, "Opacity", show ? 1f : 0f, Theme.Ease());
            a.Finished += (o, e) =>
            {
                if (fade != a) return;
                fade = null;
                if (!expanded) panel.Hide();
            };
            fade = a;
            a.Play();
        }

        // Gauche depuis le bord gauche d'un écran : la barre prend le focus, sur la section en cours.
        public bool Enter()
        {
            Screen top = nav.Top;
            if (top?.SidebarSection == null || Focused) return false;
            focus = Math.Max(0, entries.FindIndex(e => !e.Hidden && e.Section == current));
            Focused = true;
            owner = top;
            message = null;
            Expand(Prefs.ExpandSidebar);
            Paint();
            ShowTip();
            top.OnSidebar(true);
            return true;
        }

        public void Leave()
        {
            Focused = false;
            tip.Hide();
            Expand(false);
            Paint();
            Screen o = owner;
            owner = null;
            if (o != null && !o.Closed) o.OnSidebar(false);
        }

        public bool OnKey(string key)
        {
            switch (key)
            {
                case "Up": return Move(-1);
                case "Down": return Move(1);
                case "Right": Leave(); return true;
                case "Return":
                case "KP_Enter": Run(entries[focus]); return true;
            }
            return false;
        }

        bool Move(int step)
        {
            int next = focus + step;
            while (next >= 0 && next < entries.Count && entries[next].Hidden) next += step;
            if (next < 0 || next >= entries.Count) return false;
            int previous = focus;
            focus = next;
            message = null;
            Paint(entries[previous]);
            Paint(entries[focus]);
            ShowTip();
            return true;
        }

        void Run(Entry e)
        {
            Screen top = nav.Top;
            if (e.Section == "profile")
            {
                Accounts.Switch(top, make => { message = make; if (Focused) ShowTip(); });
                return;
            }
            if (e.Section == current) { Leave(); return; }
            Leave();
            nav.Section(e.Make?.Invoke());
        }

        void Paint()
        {
            foreach (Entry e in entries) Paint(e);
        }

        void Paint(Entry e)
        {
            bool on = Focused && e == entries[focus];
            bool active = e.Section == current;
            if (expanded)
            {
                if (on) highlight.PositionY = e.Y;
                if (active)
                {
                    if (e.Hidden) activePage.Hide();
                    else { activePage.PositionY = e.Y; activePage.Show(); }
                }
                e.Label.TextColor = on || active || e.Box == null ? Color.White : Theme.Grey;
            }
            if (e.Box == null) { if (on) ring.Show(); else ring.Hide(); return; }
            e.Box.BackgroundColor = expanded ? Color.Transparent : on ? Color.White : active ? Theme.Chosen : Color.Transparent;
            e.Light.Opacity = expanded && !on && !active ? 0.68f : 1f;
            if (on && !expanded) { e.Light.Hide(); e.Dark.Show(); }
            else { e.Dark.Hide(); e.Light.Show(); }
        }

        // Messages du profil à droite de son nom ou de son icône.
        void ShowTip()
        {
            Entry e = entries[focus];
            string text = e.Box == null ? message?.Invoke() : null;
            if (string.IsNullOrEmpty(text)) { tip.Hide(); return; }
            int w = 40 + text.Length * 13;
            tipLabel.Text = text;
            tip.Size = new Size(w, TipH);
            tipLabel.Size = new Size(w, TipH);
            tip.Position = new Position(expanded ? X + OpenWidth + 16 : LabelX, e.Y + (D - TipH) / 2);
            tip.Show();
            tip.RaiseToTop();
        }
    }
}
