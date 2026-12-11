// Textes de l'interface. Un fichier par langue dans res/lang (fr.txt, en.txt, de.txt…),
// une ligne « cle = texte ». Les langues autres que le français et l'anglais sont fabriquées
// à partir des traductions de la version web d'AIOStreams (langues qu'elle propose). Aucun texte n'est écrit dans les écrans : ils
// demandent Lang.T("cle"). Une clé absente s'affiche telle quelle, pour que
// l'oubli se voie à l'écran.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Tizen.Applications;

namespace NativeAIO.Core
{
    static class Lang
    {
        // Codes de langue (ceux des catalogues du web) et nom de chaque langue dans sa langue,
        // dans l'ordre de la liste des Paramètres.
        public static readonly string[] Available = { "ms", "de", "en", "es", "fr", "it", "pl", "pt", "pt-BR", "zh-Hans" };
        public static readonly string[] Names = { "Bahasa Melayu", "Deutsch", "English", "Español", "Français", "Italiano", "Polski", "Português", "Português (Brasil)", "简体中文" };
        static readonly string[] Cultures = { "ms-MY", "de-DE", "en-US", "es-ES", "fr-FR", "it-IT", "pl-PL", "pt-PT", "pt-BR", "zh-CN" };
        const string PrefKey = "lang";

        static Dictionary<string, string> texts = new Dictionary<string, string>();

        public static string Current { get; private set; } = "en";

        // Culture de la langue de l'interface, pour écrire les nombres (« 1,5 » ou « 1.5 »).
        public static CultureInfo Culture { get; private set; } = CultureInfo.InvariantCulture;

        // Langue mémorisée, sinon celle de la TV si elle est proposée, sinon l'anglais.
        public static void Init()
        {
            string code = null;
            try { if (Preference.Contains(PrefKey)) code = Preference.Get<string>(PrefKey); }
            catch (Exception) { }
            if (Array.IndexOf(Available, code) < 0) code = TvLanguage();
            Load(code);
        }

        // Change de langue et la mémorise. Les écrans relisent ensuite leurs textes.
        public static void Set(string code)
        {
            Load(code);
            Store.Set(PrefKey, Current); // hors du fil d'interface
        }

        public static string T(string key)
        {
            return texts.TryGetValue(key, out string s) ? s : key;
        }

        public static string T(string key, params object[] args)
        {
            if (!texts.TryGetValue(key, out string s)) return key;
            try { return string.Format(CultureInfo.InvariantCulture, s, args); }
            catch (FormatException) { return key; }
        }

        // Largeur d'un texte comptée en caractères latins, pour les tailles estimées avant affichage :
        // un idéogramme chinois (ou une ponctuation pleine largeur) en occupe environ 2,2 (15 px contre
        // 6,8 px en moyenne à 15 pt, mesuré sur la TV en chinois le 2026-12-11).
        public static int Len(string t)
        {
            if (string.IsNullOrEmpty(t)) return 0;
            double n = 0;
            foreach (char c in t) n += c >= '\u2E80' && c <= '\uFFEF' ? 2.2 : 1;
            return (int)Math.Ceiling(n);
        }

        static string TvLanguage()
        {
            string locale = null;
            try { locale = Tizen.System.SystemSettings.LocaleLanguage; } // ex. « fr_FR »
            catch (Exception) { }
            if (string.IsNullOrEmpty(locale)) locale = CultureInfo.CurrentUICulture.Name;
            // Même règle que le web : la langue exacte (« pt_BR »), sinon une de la même langue.
            string tag = locale.Replace('_', '-').Split('.')[0].ToLowerInvariant();
            string two = tag.Split('-')[0];
            if (tag == "pt-br") return "pt-BR";
            if (two == "zh") return "zh-Hans";
            return Array.IndexOf(Available, two) >= 0 ? two : "en";
        }

        static void Load(string code)
        {
            if (Array.IndexOf(Available, code) < 0) code = "en";
            var map = new Dictionary<string, string>();
            string path = Path.Combine(Application.Current.DirectoryInfo.Resource, "lang", code + ".txt");
            try
            {
                foreach (string raw in File.ReadAllLines(path))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line[0] == '#') continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    map[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim().Replace("\\n", "\n");
                }
            }
            catch (Exception) { } // fichier absent : les clés s'afficheront telles quelles
            texts = map;
            Current = code;
            try { Culture = CultureInfo.GetCultureInfo(Cultures[Array.IndexOf(Available, code)]); }
            catch (Exception) { Culture = CultureInfo.InvariantCulture; }
        }
    }
}
