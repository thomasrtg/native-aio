// Bandeau « Serveur déconnecté, tentative de reconnexion » : petite capsule en haut de
// l'écran, au centre, montrée tant que le serveur ne répond plus (Core/Link.cs). Fondus de
// 0,3 s (charte), au-dessus des écrans et de la barre latérale, sans jamais prendre les
// touches. Pas sur l'écran de démarrage, qui a déjà son message « Impossible de joindre
// le serveur ». Une roue tourne à droite du texte tant qu'il est montré (demande de l'auteur,
// 2026-11-29, comme l'icône « Rechercher à nouveau » : Theme.Spin).
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using NativeAIO.Core;
using NativeAIO.Screens;
using Size = Tizen.NUI.Size;

namespace NativeAIO.Ui
{
    class LinkBanner
    {
        const int H = 44, TopY = 24, Pad = 20, Gap = 12, Icon = 22;

        readonly View box;
        readonly TextLabel label;
        readonly ImageView wheel;
        Animation fade, spin;
        bool wanted;
        Screen top;

        public View View { get; } = new View { Size = new Size(1920, TopY + H) };

        public LinkBanner()
        {
            View.Sensitive = false;
            box = new View { Size = new Size(H, H), BackgroundColor = Theme.Panel, Opacity = 0f }.Rounded(H / 2);
            label = new TextLabel
            {
                Size = new Size(H, H),
                PointSize = Theme.SizeBody,
                TextColor = Color.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            box.Add(label);
            wheel = new ImageView { ResourceUrl = Theme.IconPath("loader"), Size = new Size(Icon, Icon) };
            box.Add(wheel);
            box.Hide();
            View.Add(box);
            ApplyTexts();
            Link.Changed += lost => { wanted = lost; Apply(); };
        }

        // Écran visible changé (Navigator.Changed).
        public void Sync(Screen screen)
        {
            top = screen;
            Apply();
        }

        // Largeur du texte mesurée (texte court : peu coûteux), sinon estimée (~9 px par
        // caractère à 18 pt, LECONS.md).
        public void ApplyTexts()
        {
            string text = Lang.T("link.lost");
            label.Text = text;
            int tw = (int)label.NaturalSize2D.Width;
            if (tw <= 0) tw = Lang.Len(text) * 9;
            int w = Pad + tw + Gap + Icon + Pad;
            label.Size = new Size(tw, H);
            label.Position = new Position(Pad, 0);
            wheel.Position = new Position(Pad + tw + Gap, (H - Icon) / 2);
            box.Size = new Size(w, H);
            box.Position = new Position((1920 - w) / 2, TopY);
        }

        // La roue ne tourne que bandeau montré ; à l'arrêt, elle finit son tour (Theme.Spin).
        void Spin(bool on)
        {
            if (on)
            {
                if (spin != null && spin.Looping) return;
                spin?.Stop();
                spin = Theme.Spin(wheel);
                spin.Play();
            }
            else if (spin != null) spin.Looping = false;
        }

        void Apply()
        {
            bool show = wanted && !(top is StartScreen);
            float to = show ? 1f : 0f;
            if (show) { box.Show(); Spin(true); }
            else if (!box.Visibility) return;
            if (box.Opacity == to && fade == null) { if (!show) { box.Hide(); Spin(false); } return; }
            // Repart de l'opacité affichée (un fondu en cours n'est pas laissé à mi-chemin).
            fade?.Stop();
            var a = new Animation(Theme.Fade);
            a.AnimateTo(box, "Opacity", to, Theme.Ease());
            a.Finished += (o, e) =>
            {
                if (fade != a) return;
                fade = null;
                if (!wanted || top is StartScreen) { box.Hide(); Spin(false); }
            };
            fade = a;
            a.Play();
        }
    }
}
