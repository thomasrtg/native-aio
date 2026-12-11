// Rappels de la TV en direct (étape 3c, comme live-reminders.tsx du web) : toutes les 15 s,
// le premier rappel dont le programme commence dans moins d'une minute (et a commencé il y a
// moins de 10 minutes) est retiré de la liste et montré dans une fenêtre posée au-dessus de
// tout : titre du programme, « 20:00 sur TF1 », boutons « Ignorer » et « Regarder » (regardé
// d'emblée). Rien n'est montré si la chaîne passe déjà en plein écran. La fenêtre ne ferme pas
// l'écran dessous (la vidéo continue) ; elle prend les touches tant qu'elle est ouverte.
using System;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using NativeAIO.Core;
using NativeAIO.Screens;
using Size = Tizen.NUI.Size;

namespace NativeAIO.Ui
{
    class ReminderBox
    {
        const int CheckMs = 15000, W = 640, Pad = 48, BtnH = Theme.ButtonHeight, BtnGap = 16,
            BtnPad = 28, IconPad = 24, Icon = 26, IconGap = 10, MinBtn = 160;
        const int KindY = Pad, TitleY = KindY + 28, LineY = TitleY + 52, BtnY = LineY + 62, H = BtnY + BtnH + Pad;
        static readonly Color Fill = new Color(0f, 0f, 0f, 1f); // dans le contour blanc (opaque)

        readonly Navigator nav;
        readonly Action<LiveTv.Reminder> watch;
        readonly View card, dismissBtn, dismissIn, watchBtn, watchIn;
        readonly TextLabel kind, title, line, dismissText, watchText;
        readonly ImageView play;
        readonly Timer timer;
        Animation fade;
        LiveTv.Reminder due;
        int focus; // 0 : Ignorer, 1 : Regarder
        bool paused;

        public View View { get; } = new View { Size = new Size(1920, 1080) };
        public bool IsOpen => due != null;

        // watch : lance la chaîne du rappel (App).
        public ReminderBox(Navigator nav, Action<LiveTv.Reminder> watch)
        {
            this.nav = nav;
            this.watch = watch;
            View.Add(new View { Size = new Size(1920, 1080), BackgroundColor = Theme.Veil });
            card = new View { Position = new Position((1920 - W) / 2, (1080 - H) / 2), Size = new Size(W, H), BackgroundColor = Theme.Panel }.Rounded(Theme.RadiusLarge);
            View.Add(card);
            kind = new TextLabel { Position = new Position(Pad, KindY), Size = new Size(W - 2 * Pad, 22), PointSize = Theme.SizeSmall, TextColor = Theme.Grey };
            card.Add(kind);
            title = new TextLabel { Position = new Position(Pad, TitleY), Size = new Size(W - 2 * Pad, 48), PointSize = Theme.SizeTitle, TextColor = Color.White, Ellipsis = true, VerticalAlignment = VerticalAlignment.Center };
            card.Add(title);
            line = new TextLabel { Position = new Position(Pad, LineY), Size = new Size(W - 2 * Pad, 30), PointSize = Theme.SizeBody, TextColor = Theme.Grey, Ellipsis = true };
            card.Add(line);
            dismissBtn = Button(out dismissIn, out dismissText);
            card.Add(dismissBtn);
            watchBtn = Button(out watchIn, out watchText);
            play = new ImageView(Theme.IconPath("play_small")) { Size = new Size(Icon, Icon), Position = new Position(IconPad, (BtnH - Icon) / 2) };
            watchBtn.Add(play);
            card.Add(watchBtn);
            View.Opacity = 0f;
            View.Hide();
            ApplyTexts();

            timer = new Timer(CheckMs);
            timer.Tick += (s, e) => { Check(); return true; };
            timer.Start();
        }

        // Bouton d'action du lecteur (contour blanc de 2 px, regardé : blanc plein).
        static View Button(out View inner, out TextLabel label)
        {
            var outer = new View { Size = new Size(MinBtn, BtnH), BackgroundColor = Color.White }.Rounded(BtnH / 2f);
            inner = new View { Position = new Position(2, 2), Size = new Size(MinBtn - 4, BtnH - 4), BackgroundColor = Fill }.Rounded((BtnH - 4) / 2f);
            label = new TextLabel { Size = new Size(MinBtn, BtnH), PointSize = Theme.SizeBody, TextColor = Color.White, VerticalAlignment = VerticalAlignment.Center };
            outer.Add(inner);
            outer.Add(label);
            return outer;
        }

        static int TextWidth(TextLabel l, string text)
        {
            l.Text = text;
            int w = (int)l.NaturalSize2D.Width;
            return w > 0 ? w : Lang.Len(text) * 9; // ~9 px par caractère à 18 pt (LECONS.md)
        }

        public void ApplyTexts()
        {
            kind.Text = Lang.T("live.reminder_kind");
            int dw = TextWidth(dismissText, Lang.T("live.reminder_dismiss"));
            int ww = TextWidth(watchText, Lang.T("live.reminder_watch"));
            int dW = Math.Max(MinBtn, BtnPad + dw + BtnPad);
            int wW = Math.Max(MinBtn, IconPad + Icon + IconGap + ww + BtnPad);
            Size(dismissBtn, dismissIn, dW);
            dismissText.Position = new Position((dW - dw) / 2, 0);
            dismissText.Size = new Size(dw, BtnH);
            Size(watchBtn, watchIn, wW);
            watchText.Position = new Position(IconPad + Icon + IconGap, 0);
            watchText.Size = new Size(ww, BtnH);
            watchBtn.Position = new Position(W - Pad - wW, BtnY);
            dismissBtn.Position = new Position(W - Pad - wW - BtnGap - dW, BtnY);
            if (due != null) line.Text = Line(due);
        }

        static void Size(View outer, View inner, int w)
        {
            outer.Size = new Size(w, BtnH);
            inner.Size = new Size(w - 4, BtnH - 4);
        }

        static string Line(LiveTv.Reminder r) => Lang.T("live.reminder_at", r.Start.ToLocalTime().ToString("HH:mm"), r.ChannelName ?? "");

        // Application en arrière-plan : rien n'est montré (le rappel serait perdu sans être vu).
        public void Pause(bool on)
        {
            paused = on;
            if (!on) Check();
        }

        // Pas avant d'être connecté, ni sur les écrans de démarrage et de connexion.
        public void Check()
        {
            if (paused || due != null || Session.Token == null || Session.UserId == null) return;
            Screen top = nav.Top;
            if (top == null || top is StartScreen || top is ServerScreen || top is SignInScreen
                || top is QuickConnectScreen || top is WhoScreen || top is ReportScreen) return;
            LiveTv.Reminder r = LiveTv.TakeDueReminder();
            if (r == null) return;
            LiveScreen live = top as LiveScreen;
            live?.ReminderGone(r.ChannelId);
            // Déjà sur cette chaîne, en plein écran : rien à demander (comme le web).
            if (live != null && live.Watching(r.ChannelId))
            {
                Probe.Log("live", "rappel sans fenêtre (chaîne regardée) : " + r.Title);
                return;
            }
            Probe.Log("live", "rappel montré : " + r.Title + " à " + r.Start.ToLocalTime().ToString("HH:mm") + " sur " + r.ChannelName);
            due = r;
            title.Text = r.Title ?? "";
            line.Text = Line(r);
            focus = 1;
            Paint();
            Fade(true);
        }

        void Paint()
        {
            PaintButton(dismissIn, dismissText, null, focus == 0);
            PaintButton(watchIn, watchText, play, focus == 1);
        }

        static void PaintButton(View inner, TextLabel label, ImageView icon, bool on)
        {
            inner.BackgroundColor = on ? Color.White : Fill;
            label.TextColor = on ? Theme.Ink : Color.White;
            if (icon != null) icon.Color = on ? Theme.Ink : Color.White;
        }

        // Touche reçue pendant que la fenêtre est ouverte ; faux si elle est sans effet.
        public bool OnKey(string key)
        {
            switch (key)
            {
                case "Left":
                    if (focus == 0) return false;
                    focus = 0; Paint(); return true;
                case "Right":
                    if (focus == 1) return false;
                    focus = 1; Paint(); return true;
                case "Return":
                case "Enter":
                    Close(focus == 1);
                    return true;
                case "XF86Back":
                case "Escape":
                    Close(false);
                    return true;
            }
            return false;
        }

        void Close(bool watching)
        {
            LiveTv.Reminder r = due;
            due = null;
            Fade(false);
            Probe.Log("live", (watching ? "rappel : regarder " : "rappel ignoré : ") + r.Title);
            if (watching) watch(r);
        }

        // Fondu de 0,3 s, reparti de l'opacité affichée.
        void Fade(bool show)
        {
            fade?.Stop();
            if (show) View.Show();
            var a = new Animation(Theme.Fade);
            a.AnimateTo(View, "Opacity", show ? 1f : 0f, Theme.Ease());
            a.Finished += (o, e) =>
            {
                if (fade != a) return;
                fade = null;
                if (due == null) View.Hide();
            };
            fade = a;
            a.Play();
        }
    }
}
