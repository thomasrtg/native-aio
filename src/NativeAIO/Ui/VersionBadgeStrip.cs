using System;
using System.Collections.Generic;
using System.Linq;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using NativeAIO.Core;
using Size = Tizen.NUI.Size;

namespace NativeAIO.Ui
{
    // Une ligne à droite si le texte tient, sinon sous le texte (tiroir du lecteur).
    // Le libellé reste visible jusqu'au décodage. Une image lente ou manquante
    // ne déplace ni les autres badges ni la carte qui a le focus.
    sealed class VersionBadgeStrip
    {
        const int Gap = 6;
        readonly int height, font;
        readonly Dictionary<VersionBadge, int> widths = new Dictionary<VersionBadge, int>();

        // Une seule mesure par règle. Les groupes ont une largeur stable même
        // quand on passe d'un format audio ou vidéo à l'autre avec les filtres.
        public VersionBadgeStrip(IEnumerable<List<VersionBadge>> rows, bool narrow)
        {
            height = narrow ? 32 : 36;
            font = narrow ? 13 : 14;
            using (var probe = new TextLabel { PointSize = font, FontStyle = Theme.SemiBold() })
            {
                foreach (var group in rows.SelectMany(row => row).Distinct().GroupBy(b => b.Group))
                {
                    int widest = 0;
                    foreach (var badge in group)
                    {
                        probe.Text = badge.Label;
                        int art = badge.Image == null ? 0 : badge.Label.Length <= 5 ?
                            (narrow ? 46 : 56) : (narrow ? 76 : 88);
                        int w = Math.Max(art, (int)Math.Ceiling(probe.NaturalSize.X)) + (narrow ? 12 : 16);
                        widths[badge] = w;
                        widest = Math.Max(widest, w);
                    }
                    if (!string.IsNullOrEmpty(group.Key))
                        foreach (var badge in group) widths[badge] = widest;
                }
            }
        }

        static Color Tint(uint? rgba, Color fallback)
        {
            if (!rgba.HasValue) return fallback;
            uint v = rgba.Value;
            return new Color((v >> 24) / 255f, ((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f);
        }

        // Réserver la place des lignes hors champ sans créer de vues ni charger d'images.
        // Le même calcul place les badges quand la ligne devient visible.
        public int Layout(List<VersionBadge> badges, int width, int space, View strip = null, int textHeight = 0, Func<bool> alive = null)
        {
            int x = 0, y = 0;
            foreach (var badge in badges)
            {
                int w = Math.Min(width, Math.Max(32, widths[badge]));
                if (x + w > width) { x = 0; y += height + Gap; }
                int left = x;
                x += w + Gap;
                if (strip == null) continue;
                var label = new TextLabel {
                    Text = badge.Label, PointSize = font, FontStyle = Theme.SemiBold(),
                    TextColor = Tint(badge.Foreground, Color.White), Ellipsis = true,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                };
                var chip = new View {
                    Position = new Position(left, y), Size = new Size(w, height),
                    BackgroundColor = Tint(badge.Background, Color.Transparent)
                }.Rounded(7);
                if (badge.Border.HasValue ? badge.Border != badge.Background : badge.Image == null)
                {
                    var rim = new View {
                        Position = new Position(left, y), Size = new Size(w, height),
                        BackgroundColor = Tint(badge.Border, badge.Image == null ? Theme.White(0.6f) : Color.Transparent)
                    }.Rounded(7);
                    strip.Add(rim);
                    chip.Position = new Position(left + 1, y + 1);
                    chip.Size = new Size(w - 2, height - 2);
                    if (!badge.Background.HasValue) chip.BackgroundColor = Theme.Hex(0x1A1A1A);
                }
                strip.Add(chip);
                label.Size = chip.Size;
                chip.Add(label);
                if (badge.Image != null)
                    Load(badge.Image, chip, label, (int)chip.SizeWidth, (int)chip.SizeHeight, alive);
            }
            int used = x - Gap;
            bool inline = y == 0 && used + 24 <= space;
            if (strip != null)
            {
                strip.Position = inline ? new Position(width - used, (textHeight - height) / 2)
                    : new Position(0, textHeight + Gap);
                strip.Size = new Size(inline ? used : width, y + height);
            }
            return inline ? 0 : Gap + y + height;
        }

        static void Load(string url, View chip, TextLabel label, int w, int h, Func<bool> alive)
        {
            ImageCache.Request(url, () => alive() ? 1 : int.MaxValue, path =>
            {
                if (path == null || !alive()) return;
                Pictures.ImageSize(path, out int iw, out int ih);
                if (iw <= 0 || ih <= 0) return;
                float scale = Math.Min((w - 12f) / iw, (h - 6f) / ih);
                int dx = Math.Max(1, (int)Math.Round(iw * scale));
                int dy = Math.Max(1, (int)Math.Round(ih * scale));
                var logo = Pictures.Decoded(path, dx, dy);
                if (logo == null) return;
                logo.Position = new Position((w - dx) / 2, (h - dy) / 2);
                logo.ResourceReady += (sender, args) =>
                {
                    if (!alive()) return;
                    if (logo.LoadingStatus == ImageView.LoadingStatusType.Ready) label.Hide();
                    else logo.Hide();
                };
                chip.Add(logo);
            });
        }
    }
}
