// Liaison avec le serveur : remarque qu'il ne répond plus, réessaie régulièrement et
// repart à neuf quand il revient, sans relancer l'application.
// Une demande sans réponse (ou une erreur de passerelle 502/503/504) déclenche une
// vérification sur une connexion neuve ; si elle échoue, le serveur est dit perdu
// (bandeau Ui/LinkBanner.cs) et la vérification reprend toutes les 5 s. À son retour :
// nouveaux clients HTTP (aucune connexion gardée d'avant la coupure), liste des versions
// préchargée et fonctions du serveur oubliées.
using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace NativeAIO.Core
{
    static class Link
    {
        const int RetryMs = 5000, CheckTimeoutS = 5;

        static SynchronizationContext ui;
        static int checking; // 1 pendant une vérification (ou la boucle d'essais)

        // Vrai tant que le serveur ne répond plus. Lu et changé sur le fil d'interface.
        public static bool Lost { get; private set; }

        // Serveur perdu (vrai) ou revenu (faux), sur le fil d'interface.
        public static event Action<bool> Changed;

        // Coupure simulée par la sonde (/link?down=S) : demandes et vérifications échouent.
        static long fakeUntil;
        public static bool Faked => Environment.TickCount64 < Interlocked.Read(ref fakeUntil);
        public static void Fake(int seconds)
        {
            Interlocked.Exchange(ref fakeUntil, Environment.TickCount64 + seconds * 1000L);
            Probe.Log("link", $"coupure simulée pendant {seconds} s");
            Failed();
        }

        public static void Init() { ui = SynchronizationContext.Current; }

        // Client HTTP qui ne garde pas indéfiniment ses connexions : une connexion inutilisée
        // depuis 30 s est fermée, aucune n'est réutilisée plus de 5 min.
        public static HttpClient NewClient(int timeoutS) =>
            new HttpClient(new SocketsHttpHandler
            {
                PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            })
            { Timeout = TimeSpan.FromSeconds(timeoutS) };

        // Une demande au serveur est restée sans réponse : vérifier (une seule fois à la fois).
        // Appelable depuis n'importe quel fil.
        public static void Failed()
        {
            if (Session.Base == null || Interlocked.CompareExchange(ref checking, 1, 0) != 0) return;
            Task.Run(Watch);
        }

        static async Task Watch()
        {
            try
            {
                if (await Answers()) return; // simple raté : le serveur répond
                Post(() =>
                {
                    if (Lost) return;
                    Lost = true;
                    Probe.Log("link", "serveur perdu");
                    Changed?.Invoke(true);
                });
                do await Task.Delay(RetryMs).ConfigureAwait(false);
                while (!await Answers());
                Api.Renew();
                Post(() =>
                {
                    Library.Forget();
                    Lost = false;
                    Probe.Log("link", "serveur revenu : clients HTTP neufs, listes gardées oubliées");
                    Changed?.Invoke(false);
                });
            }
            catch (Exception e) { Probe.Log("link", "vérification : " + e.GetType().Name); }
            finally { Interlocked.Exchange(ref checking, 0); }
        }

        // Le serveur répond-il ? Connexion neuve à chaque essai (client jeté après).
        static async Task<bool> Answers()
        {
            string b = Session.Base;
            if (b == null) return true;
            if (Faked) return false;
            try
            {
                using (HttpClient c = NewClient(CheckTimeoutS))
                using (HttpResponseMessage res = await c.GetAsync(b + "/System/Info/Public").ConfigureAwait(false))
                    return res.IsSuccessStatusCode;
            }
            catch (Exception) { return false; }
        }

        static void Post(Action a)
        {
            if (ui == null) { a(); return; }
            ui.Post(_ =>
            {
                try { a(); }
                catch (Exception e) { Probe.Log("link", "erreur " + e.GetType().Name); }
            }, null);
        }
    }
}
