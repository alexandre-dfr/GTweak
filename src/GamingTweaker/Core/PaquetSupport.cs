using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace GamingTweaker.Core
{
    /// <summary>Fichiers à rassembler dans un paquet de support (chemins absolus ; un fichier absent est ignoré).</summary>
    public class SourcesSupport
    {
        public string ErreursLog { get; set; }
        public string DemarrageLog { get; set; }
        public string AppLog { get; set; }
        /// <summary>Dossiers de session, du plus récent au plus ancien (seuls les premiers sont repris).</summary>
        public List<string> Sessions { get; set; } = new List<string>();
        /// <summary>Résumé lisible de la machine et de la version (écrit tel quel, après anonymisation).</summary>
        public string Resume { get; set; } = "";
        /// <summary>Remplacements d'anonymisation (texte trouvé → texte écrit), appliqués à chaque fichier.</summary>
        public List<KeyValuePair<string, string>> Anonymisation { get; set; } = new List<KeyValuePair<string, string>>();
    }

    /// <summary>
    /// « Créer un rapport pour le support » : un .zip qui rassemble les journaux utiles à une demande d'aide (erreurs.log, demarrage.log,
    /// app.log, rapports et journaux des dernières sessions) et un résumé de la machine. Rien n'est envoyé : l'utilisateur joint le fichier
    /// lui-même. Le nom d'utilisateur, le nom du PC et le dossier du profil sont remplacés par des repères neutres.
    /// </summary>
    public static class PaquetSupport
    {
        /// <summary>Taille maximale reprise par fichier : la fin du fichier (les événements récents) est gardée.</summary>
        public const int TailleMaxFichier = 512 * 1024;
        /// <summary>Nombre de sessions reprises (les plus récentes).</summary>
        public const int SessionsMax = 3;
        /// <summary>Fichiers repris dans chaque dossier de session (le journal d'annulation, volumineux et inutile au diagnostic, est exclu).</summary>
        public static readonly string[] FichiersSession = { "report.txt", "log.txt", "state.json" };

        public static readonly string AdresseIssue = "https://github.com/" + MiseAJour.Depot + "/issues/new?template=bug.md";

        public static string NomFichier(DateTime quand)
        {
            return "GamingTweaker-support-" + quand.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".zip";
        }

        /// <summary>
        /// Décision pure (testée) : remplace chaque texte sensible, sans tenir compte de la casse ; les plus longs d'abord, pour que
        /// « C:\Users\alex » soit remplacé en entier avant « alex ». Un texte de moins de 3 caractères est ignoré (trop de faux positifs).
        /// </summary>
        public static string Anonymiser(string texte, IEnumerable<KeyValuePair<string, string>> remplacements)
        {
            if (string.IsNullOrEmpty(texte) || remplacements == null) return texte ?? "";
            foreach (var r in remplacements.Where(r => !string.IsNullOrEmpty(r.Key) && r.Key.Length >= 3).OrderByDescending(r => r.Key.Length))
                texte = Remplacer(texte, r.Key, r.Value ?? "");
            return texte;
        }

        private static string Remplacer(string texte, string ancien, string nouveau)
        {
            var sb = new StringBuilder(texte.Length);
            int debut = 0, i;
            while ((i = texte.IndexOf(ancien, debut, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                sb.Append(texte, debut, i - debut).Append(nouveau);
                debut = i + ancien.Length;
            }
            return sb.Append(texte, debut, texte.Length - debut).ToString();
        }

        /// <summary>Remplacements pour ce PC : dossier du profil, nom d'utilisateur, nom du PC.</summary>
        public static List<KeyValuePair<string, string>> AnonymisationParDefaut()
        {
            var l = new List<KeyValuePair<string, string>>();
            Action<string, string> ajouter = (k, v) => { if (!string.IsNullOrEmpty(k)) l.Add(new KeyValuePair<string, string>(k, v)); };
            try { ajouter(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "%USERPROFILE%"); } catch (Exception) { }
            ajouter(PowerShellLanceur.ProfilDuBureau(), "%USERPROFILE%");
            ajouter(Environment.UserName, "<utilisateur>");
            var profil = PowerShellLanceur.ProfilDuBureau();   // l'utilisateur du bureau peut différer du compte administrateur
            if (!string.IsNullOrEmpty(profil)) ajouter(Path.GetFileName(profil.TrimEnd('\\')), "<utilisateur>");
            ajouter(Environment.MachineName, "<PC>");
            return l;
        }

        /// <summary>Écrit le .zip ; renvoie la liste des noms d'entrées écrites. Un fichier illisible est noté dans « absents.txt ».</summary>
        public static List<string> Creer(string destination, SourcesSupport s)
        {
            var entrees = new List<string>();
            var notes = new List<string>();
            var dossier = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(dossier)) Directory.CreateDirectory(dossier);
            var tmp = destination + ".tmp";
            if (File.Exists(tmp)) File.Delete(tmp);
            using (var flux = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(flux, ZipArchiveMode.Create))
            {
                Ecrire(zip, "resume.txt", s.Resume ?? "", s, entrees);
                Ajouter(zip, "erreurs.log", s.ErreursLog, s, entrees, notes);
                Ajouter(zip, "demarrage.log", s.DemarrageLog, s, entrees, notes);
                Ajouter(zip, "app.log", s.AppLog, s, entrees, notes);
                foreach (var d in (s.Sessions ?? new List<string>()).Where(x => !string.IsNullOrEmpty(x)).Take(SessionsMax))
                {
                    var nom = Path.GetFileName(d.TrimEnd('\\', '/'));
                    foreach (var f in FichiersSession)
                        Ajouter(zip, "sessions/" + nom + "/" + f, Path.Combine(d, f), s, entrees, notes);
                }
                if (notes.Count > 0) Ecrire(zip, "absents.txt", string.Join("\r\n", notes) + "\r\n", s, entrees);
            }
            if (File.Exists(destination)) File.Delete(destination);
            File.Move(tmp, destination);
            return entrees;
        }

        private static void Ajouter(ZipArchive zip, string nom, string chemin, SourcesSupport s, List<string> entrees, List<string> notes)
        {
            if (string.IsNullOrEmpty(chemin) || !File.Exists(chemin)) return;
            string texte;
            try { texte = LireFin(chemin, TailleMaxFichier); }
            catch (Exception ex) { notes.Add(nom + " : illisible (" + ex.Message + ")"); return; }
            Ecrire(zip, nom, texte, s, entrees);
        }

        private static void Ecrire(ZipArchive zip, string nom, string texte, SourcesSupport s, List<string> entrees)
        {
            var e = zip.CreateEntry(nom, CompressionLevel.Optimal);
            using (var w = new StreamWriter(e.Open(), new UTF8Encoding(true)))
                w.Write(Anonymiser(texte, s.Anonymisation));
            entrees.Add(nom);
        }

        /// <summary>Lit le fichier en partage (il peut être ouvert en écriture par l'appli) ; au-delà de <paramref name="max"/> octets, seule la fin est gardée.</summary>
        public static string LireFin(string chemin, int max)
        {
            using (var f = new FileStream(chemin, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                bool tronque = f.Length > max;
                if (tronque) f.Seek(-max, SeekOrigin.End);
                using (var r = new StreamReader(f, Encoding.UTF8, true))
                {
                    var t = r.ReadToEnd();
                    if (!tronque) return t;
                    var nl = t.IndexOf('\n');   // première ligne probablement coupée : retirée
                    return "[début du fichier omis : seuls les " + (max / 1024) + " derniers Ko sont repris]\r\n" + (nl >= 0 ? t.Substring(nl + 1) : t);
                }
            }
        }

        /// <summary>Résumé de la machine (aucune donnée personnelle : pas de nom, pas de numéro de série).</summary>
        public static string ResumeMachine(MachineFacts f, string version, string buildWindows)
        {
            var sb = new StringBuilder();
            sb.AppendLine("GamingTweaker - rapport pour le support");
            sb.AppendLine("Créé le " + DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture));
            sb.AppendLine("Version : " + (version ?? "?"));
            sb.AppendLine("Windows : " + (f == null ? "?" : f.WindowsMajor + " " + f.Edition) + " (build " + (buildWindows ?? "?") + ")");
            if (f != null)
            {
                sb.AppendLine("Processeur : " + (string.IsNullOrEmpty(f.CpuVendor) ? "?" : f.CpuVendor));
                sb.AppendLine("Carte graphique : " + (f.GpuVendors == null || f.GpuVendors.Count == 0 ? "?" : string.Join(", ", f.GpuVendors)));
                sb.AppendLine("Mémoire vive : " + (f.RamGo > 0 ? f.RamGo + " Go" : "?"));
                sb.AppendLine("Portable : " + (f.EstPortable ? "oui" : "non"));
                sb.AppendLine("Géré par une organisation : " + (f.EstGeree ? string.Join(", ", f.Gestion) : "non"));
                sb.AppendLine("Stratégie PowerShell bloquante : " + (string.IsNullOrEmpty(f.BlocageScripts) ? "non" : f.BlocageScripts.Replace('|', ' ')));
            }
            sb.AppendLine();
            sb.AppendLine("Le nom d'utilisateur, le nom du PC et le dossier du profil ont été remplacés par <utilisateur>, <PC> et %USERPROFILE%.");
            sb.AppendLine("Relisez les fichiers avant de les joindre si vous le souhaitez : rien n'est envoyé automatiquement.");
            return sb.ToString();
        }

        /// <summary>« 26100.2314 » lu dans le registre, ou « ? ».</summary>
        public static string BuildWindows()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (k == null) return "?";
                    var build = Convert.ToString(k.GetValue("CurrentBuildNumber"), CultureInfo.InvariantCulture); var ubr = k.GetValue("UBR");
                    return string.IsNullOrEmpty(build) ? "?" : build + (ubr == null ? "" : "." + Convert.ToString(ubr, CultureInfo.InvariantCulture));
                }
            }
            catch (Exception) { return "?"; }
        }
    }
}
