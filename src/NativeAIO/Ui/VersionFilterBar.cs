using System;
using System.Collections.Generic;
using NativeAIO.Core;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using Size = Tizen.NUI.Size;

namespace NativeAIO.Ui
{
    // La sélection suit le focus (tab(..., 0) de la version web). Sur ces TV ClipChildren
    // ne coupe pas les vues : on décale la fenêtre par pastilles entières.
    sealed class VersionFilterBar
    {
        const int H = Theme.PillHeight, Gap = 16, Pad = 20;
        public const int Height = H + 24;
        readonly View root;
        readonly int width;
        readonly List<VersionFilter> filters;
        readonly List<(View box, View ring, TextLabel name, TextLabel count, int w)> pills =
            new List<(View, View, TextLabel, TextLabel, int)>();
        int first, selected;
        bool focused;

        public VersionFilter Selected => selected == 0 ? null : filters[selected - 1];

        public VersionFilterBar(View parent, int left, int top, int width, List<VersionFilter> filters, string keep)
        {
            this.width = width;
            this.filters = filters;
            // Cache aussi les cartes qui glissent sous la rangée au défilement.
            root = new View { Position = new Position(left - 14, top - 14),
                Size = new Size(width + 28, Height), BackgroundColor = Theme.Background };
            parent.Add(root);
            Add(Lang.T("discover.all"), null);
            foreach (var filter in filters) Add(filter.Name, filter.Matches.Length);
            selected = filters.FindIndex(f => f.Name == keep && f.Matches.Length > 0) + 1;
            Paint();
        }

        void Add(string name, int? count)
        {
            var label = new TextLabel { Text = name, PointSize = Theme.SizeInfo,
                VerticalAlignment = VerticalAlignment.Center, Ellipsis = true };
            var number = new TextLabel { Text = count?.ToString() ?? "", PointSize = Theme.SizeInfo,
                VerticalAlignment = VerticalAlignment.Center, Opacity = 0.6f };
            int n = count.HasValue ? 8 + Math.Max(12, (int)Math.Ceiling(number.NaturalSize.X)) : 0;
            int measured = (int)Math.Ceiling(label.NaturalSize.X);
            if (measured <= 0) measured = Lang.Len(name) * 10;
            int w = Math.Min(width, Math.Max(72, measured + 2 * Pad + n));
            var ring = Theme.FocusRing(w, H, H / 2);
            var box = new View { Size = new Size(w, H), Opacity = count == 0 ? 0.4f : 1f }.Rounded(H / 2);
            label.PositionX = Pad;
            label.Size = new Size(w - 2 * Pad - n, H);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            number.PositionX = w - Pad - n + 8;
            number.Size = new Size(Math.Max(0, n - 8), H);
            box.Add(label);
            box.Add(number);
            root.Add(ring);
            root.Add(box);
            pills.Add((box, ring, label, number, w));
        }

        public void Focus(bool on) { focused = on; Paint(); }

        public bool Move(int step)
        {
            int next = VersionFilter.Next(filters, selected, step);
            if (next == selected) return false;
            selected = next;
            Paint();
            return true;
        }

        void Paint()
        {
            first = Math.Min(first, selected);
            int used = 0;
            for (int i = first; i <= selected; i++) used += pills[i].w + (i == first ? 0 : Gap);
            while (used > width) used -= pills[first++].w + Gap;
            int x = 0;
            for (int i = 0; i < pills.Count; i++)
            {
                var p = pills[i];
                p.ring.Hide();
                if (i < first || x + p.w > width)
                {
                    p.box.Hide();
                    if (i >= first) x = width;
                    continue;
                }
                bool chosen = i == selected;
                p.box.Position = new Position(14 + x, 12);
                p.box.BackgroundColor = chosen ? Color.White : Theme.Surface;
                p.name.TextColor = p.count.TextColor = chosen ? Theme.Ink : Color.White;
                p.box.Show();
                if (chosen && focused)
                {
                    p.ring.Position = new Position(14 + x - Theme.RingOut, 12 - Theme.RingOut);
                    p.ring.Show();
                }
                x += p.w + Gap;
            }
        }

        public void Remove() { root.Unparent(); root.Dispose(); }
    }
}
