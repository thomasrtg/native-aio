// Fenêtre « Nouvelle version disponible » (Core/Update.cs), posée au lancement par-dessus
// l'accueil ou « Qui regarde ? », à chaque ouverture tant que la version n'est pas installée.
// Carte des écrans de connexion sur leur fond (l'écran de dessous, vu à travers un voile,
// brouillait la carte : vu sur la TV le 2026-12-08) ; OK ou Retour la ferment.
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using NativeAIO.Core;
using NativeAIO.Ui;
using Size = Tizen.NUI.Size;

namespace NativeAIO.Screens
{
    class UpdateScreen : Screen
    {
        readonly string version;
        AuthPage page;

        public UpdateScreen(string version) { this.version = version; }

        public override bool FadeOut => true;

        protected override View Build()
        {
            View root = AuthPage.Backdrop();
            page = new AuthPage();
            page.AddTitle(() => Lang.T("update.title"));
            page.AddHelp(() => Lang.T("update.help", version, App.AppVersion, Update.Repo));
            AuthPage.Item ok = page.AddButton(() => Lang.T("update.ok"), Close);
            page.Focus(ok);
            root.Add(page.View);
            return root;
        }

        public override void ApplyTexts() => page?.ApplyTexts();

        public override bool OnKey(string key)
        {
            page.OnKey(key);
            return true; // l'écran de dessous ne reçoit rien
        }

        public override bool OnBack() { Close(); return true; }

        void Close()
        {
            if (!Closed) Nav.Back();
        }
    }
}
