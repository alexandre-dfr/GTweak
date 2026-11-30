using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Newtonsoft.Json;

namespace GamingTweaker.Core
{
    /// <summary>
    /// Date du dernier passage réussi de chaque action ponctuelle (nettoyage, mises à jour), dans last-run.json du dossier machine.
    /// Sert à afficher « Fait depuis le démarrage » ou « À faire » : l'état repart à « À faire » à chaque démarrage du PC.
    /// </summary>
    public static class DerniersPassages
    {
        public const string Fichier = "last-run.json";

        [DllImport("kernel32.dll")] private static extern ulong GetTickCount64();

        /// <summary>Heure locale du dernier démarrage de Windows (remplaçable par les tests).</summary>
        public static Func<DateTime> HeureDemarrage = () =>
        {
            try { return DateTime.Now - TimeSpan.FromMilliseconds(GetTickCount64()); }
            catch (Exception) { return DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount & int.MaxValue); }
        };

        /// <summary>Identifiant → heure locale du dernier passage réussi ; vide si absent ou illisible.</summary>
        public static Dictionary<string, DateTime> Lire(string machineDir)
        {
            var res = new Dictionary<string, DateTime>(StringComparer.Ordinal);
            try
            {
                if (string.IsNullOrEmpty(machineDir)) return res;
                var f = Path.Combine(machineDir, Fichier);
                if (!File.Exists(f)) return res;
                var d = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(f, Encoding.UTF8));
                if (d == null) return res;
                foreach (var kv in d)
                {
                    DateTime t;
                    if (!string.IsNullOrEmpty(kv.Key) && DateTime.TryParse(kv.Value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out t))
                        res[kv.Key] = t.ToLocalTime();
                }
            }
            catch (Exception ex) { TraceAppli.Erreur("Derniers passages : fichier illisible", ex); /* fichier corrompu : aucun passage connu */ }
            return res;
        }

        /// <summary>Note ces actions comme passées maintenant (les autres dates sont gardées). Non bloquant.</summary>
        public static void Noter(string machineDir, IEnumerable<string> ids, DateTime quand)
        {
            try
            {
                var liste = (ids ?? Enumerable.Empty<string>()).Where(i => !string.IsNullOrEmpty(i)).ToList();
                if (liste.Count == 0 || string.IsNullOrEmpty(machineDir)) return;
                var d = Lire(machineDir);
                foreach (var id in liste) d[id] = quand;
                Directory.CreateDirectory(machineDir);
                var sortie = d.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                              .ToDictionary(kv => kv.Key, kv => kv.Value.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
                var f = Path.Combine(machineDir, Fichier);
                var tmp = f + ".tmp";
                File.WriteAllText(tmp, JsonConvert.SerializeObject(sortie, Formatting.Indented), new UTF8Encoding(false));
                if (File.Exists(f)) File.Replace(tmp, f, null); else File.Move(tmp, f);
            }
            catch (Exception ex) { TraceAppli.Erreur("Derniers passages : enregistrement", ex); /* non bloquant */ }
        }

        /// <summary>« aujourd'hui à 14:05 », « hier à 21:10 », « le 27/11 à 09:30 ».</summary>
        public static string Quand(DateTime t, DateTime maintenant)
        {
            var h = t.ToString("HH:mm", CultureInfo.GetCultureInfo("fr-FR"));
            if (t.Date == maintenant.Date) return "aujourd'hui à " + h;
            if (t.Date == maintenant.Date.AddDays(-1)) return "hier à " + h;
            return "le " + t.ToString(t.Year == maintenant.Year ? "dd/MM" : "dd/MM/yyyy", CultureInfo.GetCultureInfo("fr-FR")) + " à " + h;
        }
    }
}
