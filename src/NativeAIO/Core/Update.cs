// Nouvelle version publiée (demande de l'auteur, 2026-12-08) : au lancement, la dernière
// Release du dépôt public est demandée à GitHub ; si elle est plus récente que l'application,
// une fenêtre le dit à chaque ouverture (Screens/UpdateScreen.cs). Rien n'est installé par
// l'application : la personne passe par Apps2Samsung ou le dépôt.
// Demande sans jeton ni donnée personnelle ; échec ou délai dépassé : rien n'est montré.
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;

namespace NativeAIO.Core
{
    static class Update
    {
        const string Latest = "https://api.github.com/repos/thomasrtg/native-aio/releases/latest";
        public const string Repo = "github.com/thomasrtg/native-aio";

        static Task<string> check;

        // Compte rendu pour le journal de la sonde (la réponse arrive souvent avant que la sonde
        // soit prête : StartScreen le note au passage).
        public static string Status { get; private set; } = "pas encore de réponse";

        // Lancée au démarrage, hors du fil d'interface.
        public static void Start()
        {
            if (check == null) check = Task.Run(Fetch);
        }

        // Version plus récente que l'application (ex. « 1.2.2 »), si la réponse est déjà là ; sinon null.
        public static string Newer => check != null && check.Status == TaskStatus.RanToCompletion ? check.Result : null;

        static async Task<string> Fetch()
        {
            try
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("NativeAIO/" + App.AppVersion); // exigé par GitHub
                    http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
                    string body = await http.GetStringAsync(Latest);
                    var release = JsonTree.Parse(body) as IDictionary<string, object>;
                    string tag = release != null && release.TryGetValue("tag_name", out object t) ? t as string : null;
                    string latest = tag?.TrimStart('v', 'V');
                    bool newer = Parse(latest) is Version l && Parse(App.AppVersion) is Version mine && l > mine;
                    Status = $"dernière version publiée : {latest ?? "?"} ; application : {App.AppVersion}" + (newer ? " → fenêtre" : "");
                    Probe.Log("update", Status);
                    return newer ? latest : null;
                }
            }
            catch (Exception e)
            {
                Status = "vérification impossible : " + e.GetType().Name + " " + e.Message;
                Probe.Log("update", Status);
                return null;
            }
        }

        static Version Parse(string v) => v != null && Version.TryParse(v, out Version r) ? r : null;
    }
}
