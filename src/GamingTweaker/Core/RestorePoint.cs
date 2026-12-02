using System;
using System.Management;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace GamingTweaker.Core
{
    public class RestorePointResult
    {
        public bool Created { get; set; }
        public string Message { get; set; } = "";
        /// <summary>Information jointe à un point créé (protection du système activée pour l'occasion, par exemple).</summary>
        public string Note { get; set; } = "";
    }

    public interface IRestorePoint
    {
        RestorePointResult TryCreate(string description);
    }

    /// <summary>
    /// Point de restauration créé directement par WMI (root\default:SystemRestore.CreateRestorePoint, ce qu'appelle Checkpoint-Computer),
    /// sans lancer powershell.exe. Le cliché VSS peut prendre plusieurs minutes (disque chargé, premier point, mise à jour en cours) :
    /// l'attente est longue et, si elle est dépassée, la création n'est pas annulée (le service la poursuit) ; le dernier numéro de point
    /// est relu avant et après pour ne jamais annoncer un point qui n'existe pas.
    /// La limite de fréquence de Windows (1 point / 24 h) est levée le temps de l'appel et la valeur d'origine est toujours rétablie
    /// (elle l'est par ce processus, plus par un script qui pouvait être tué avant son bloc finally).
    /// </summary>
    public class RestorePoint : IRestorePoint
    {
        /// <summary>Attente maximale de la création (le cliché VSS d'un gros disque dépasse couramment 3 min).</summary>
        public static TimeSpan Delai = TimeSpan.FromMinutes(10);

        private const string CleFrequence = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore";
        private const string NomFrequence = "SystemRestorePointCreationFrequency";
        private const int ModifySettings = 12;      // RestorePointType MODIFY_SETTINGS
        private const int BeginSystemChange = 100;  // EventType BEGIN_SYSTEM_CHANGE

        public RestorePointResult TryCreate(string description)
        {
            try
            {
                if (DesactiveParStrategie())
                    return new RestorePointResult { Message = "Point de restauration impossible : la protection du système est désactivée par une stratégie (DisableSR)." };

                // Windows 11 est souvent installé protection du système désactivée : CreateRestorePoint renvoie alors 0 sans rien créer
                // (ou 1058). Elle est activée sur le disque système (taille choisie par Windows), puis le point est créé.
                string note = "";
                char lettre = LettreSysteme();
                bool? active = ProtectionActive(LireClientsSpp(), lettre);
                TraceAppli.Ecrire("point de restauration : protection du système sur " + lettre + ": " + (active == null ? "inconnue" : active.Value ? "active" : "inactive"));
                if (active == false)
                {
                    uint e = Activer(lettre + @":\");
                    TraceAppli.Ecrire("point de restauration : activation de la protection du système sur " + lettre + ": (code " + e + ")");
                    if (e == 0) note = "La protection du système était désactivée sur " + lettre + ": : GamingTweaker l'a activée pour créer le point de restauration (réglable dans Panneau de configuration > Système > Protection du système).";
                }

                var r = Tenter(description);
                if (!r.Created && r.Reessayable && active != false)
                {
                    // Aucun point malgré la limite levée : la protection n'est peut-être pas active (état du registre inconnu ou trompeur).
                    uint e = Activer(lettre + @":\");
                    TraceAppli.Ecrire("point de restauration : aucun point créé, activation de la protection sur " + lettre + ": (code " + e + ") puis nouvel essai");
                    if (e == 0) r = Tenter(description);
                }
                if (r.Created && note.Length > 0) r.Resultat.Note = note;
                return r.Resultat;
            }
            catch (ManagementException ex)
            {
                TraceAppli.Erreur("point de restauration", ex);
                return new RestorePointResult { Message = "Point de restauration impossible (la protection du système est peut-être désactivée) : " + ex.Message };
            }
            catch (Exception ex)
            {
                TraceAppli.Erreur("point de restauration", ex);
                return new RestorePointResult { Message = "Point de restauration impossible : " + ex.Message };
            }
        }

        private sealed class Essai
        {
            public RestorePointResult Resultat;
            public bool Created { get { return Resultat.Created; } }
            /// <summary>Code 0 ou service désactivé, sans point : un nouvel essai après activation de la protection peut réussir.</summary>
            public bool Reessayable;
        }

        private static Essai Tenter(string description)
        {
            ThreadInterface.InterdireAttente("création du point de restauration");
            long avant = DernierNumero();
            uint code;
            bool fini;
            object ancienne = null; bool existait = false, leve = false;
            try
            {
                leve = LeverLimite(out existait, out ancienne);
                var creation = Task.Run(() => Creer(description ?? "GamingTweaker"));
                // WaitOne plutôt que Wait : l'exception d'origine (ManagementException) remonte sans AggregateException.
                fini = ((IAsyncResult)creation).AsyncWaitHandle.WaitOne(Delai);
                code = fini ? creation.GetAwaiter().GetResult() : 0;
                if (!fini) creation.ContinueWith(t => { var _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            }
            finally
            {
                // Windows lit la limite au début de la création : la rétablir ici ne gêne pas un cliché encore en cours.
                if (leve) RetablirLimite(existait, ancienne);
            }

            long apres = DernierNumero();
            // Le nouveau point peut n'apparaître dans la liste qu'un peu après le retour de la méthode.
            for (int i = 0; fini && code == 0 && apres <= avant && i < 10; i++) { System.Threading.Thread.Sleep(2000); apres = DernierNumero(); }
            TraceAppli.Ecrire("point de restauration : code " + code + ", dernier numéro " + avant + " -> " + apres + ", limite levée : " + (leve ? "oui" : "non"));
            if (!fini)
            {
                if (apres > avant) return new Essai { Resultat = new RestorePointResult { Created = true } };
                TraceAppli.Ecrire("point de restauration : délai de " + (int)Delai.TotalMinutes + " min dépassé, création poursuivie par Windows");
                return new Essai { Resultat = new RestorePointResult { Message = "La création du point de restauration dépasse " + (int)Delai.TotalMinutes + " minutes (disque très sollicité ou service de cliché instantané bloqué). Windows la poursuit en arrière-plan, mais elle n'est pas confirmée." } };
            }
            var r = Interpreter(code, avant, apres, leve);
            return new Essai { Resultat = r, Reessayable = !r.Created && (code == 0 || code == 1058 || code == 0x80070422) };
        }

        /// <summary>Décision pure (testée) : code de retour de CreateRestorePoint et numéros de point relus avant / après.</summary>
        public static RestorePointResult Interpreter(uint code, long avant, long apres, bool limiteLevee = false)
        {
            if (code == 0)
            {
                if (apres > avant) return new RestorePointResult { Created = true };
                if (limiteLevee)
                    return new RestorePointResult { Message = "Windows n'a créé aucun point de restauration (protection du système désactivée sur le disque système, ou espace réservé aux points nul) : Panneau de configuration > Système > Protection du système." };
                return new RestorePointResult { Message = "Windows limite les points de restauration (un par 24 h par défaut) : aucun nouveau point n'a été créé." };
            }
            // 1058 (ERROR_SERVICE_DISABLED) / 0x80070422 : protection du système ou service désactivé.
            if (code == 1058 || code == 0x80070422)
                return new RestorePointResult { Message = "Point de restauration impossible : la protection du système est désactivée (Panneau de configuration > Système > Protection du système)." };
            // 1460 (ERROR_TIMEOUT) / 0x800705B4 : délai interne du service de cliché instantané.
            if (code == 1460 || code == 0x800705B4)
                return new RestorePointResult { Message = "Point de restauration impossible : le service de cliché instantané (VSS) n'a pas répondu à temps." };
            return new RestorePointResult { Message = "Point de restauration impossible (code " + code + ", la protection du système est peut-être désactivée)." };
        }

        private static uint Creer(string description)
        {
            using (var classe = new ManagementClass(new ManagementScope(@"\\.\root\default"), new ManagementPath("SystemRestore"), null))
            using (var entree = classe.GetMethodParameters("CreateRestorePoint"))
            {
                entree["Description"] = description;
                entree["RestorePointType"] = ModifySettings;
                entree["EventType"] = BeginSystemChange;
                using (var sortie = classe.InvokeMethod("CreateRestorePoint", entree, null))
                    return sortie == null ? 0u : Convert.ToUInt32(sortie["ReturnValue"]);
            }
        }

        /// <summary>Numéro du dernier point existant (0 si aucun ou illisible).</summary>
        private static long DernierNumero()
        {
            try
            {
                long max = 0;
                using (var s = new ManagementObjectSearcher(@"root\default", "SELECT SequenceNumber FROM SystemRestore"))
                using (var res = s.Get())
                    foreach (ManagementBaseObject o in res)
                        using (o) { var n = Convert.ToInt64(o["SequenceNumber"]); if (n > max) max = n; }
                return max;
            }
            catch (Exception) { return 0; }
        }

        private const string CleSpp = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SPP\Clients";
        /// <summary>Client « Protection du système » : la valeur liste les volumes protégés (« \\?\Volume{…}\:(C%3A) »).</summary>
        private const string ClientProtection = "{09F7EDC5-294E-4180-AF6A-FB0E6A0E9513}";

        /// <summary>
        /// Décision pure (testée) : vrai si le volume de la lettre figure parmi les volumes protégés, faux sinon,
        /// null si la liste est illisible (clé SPP absente du registre).
        /// </summary>
        public static bool? ProtectionActive(string[] volumesProteges, char lettre)
        {
            if (volumesProteges == null) return null;
            var marque = "(" + char.ToUpperInvariant(lettre) + "%3A)";
            foreach (var v in volumesProteges)
                if (v != null && v.IndexOf(marque, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        /// <summary>Volumes protégés selon le registre ; tableau vide si la clé existe sans la valeur ; null si la clé manque ou est illisible.</summary>
        private static string[] LireClientsSpp()
        {
            try
            {
                using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var k = hklm.OpenSubKey(CleSpp, false))
                {
                    if (k == null) return null;
                    var v = k.GetValue(ClientProtection, null);
                    if (v == null) return new string[0];
                    return v as string[] ?? new[] { v.ToString() };
                }
            }
            catch (Exception ex) { TraceAppli.Erreur("point de restauration (volumes protégés)", ex); return null; }
        }

        private static bool DesactiveParStrategie()
        {
            try
            {
                using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var k = hklm.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows NT\SystemRestore", false))
                {
                    var v = k == null ? null : k.GetValue("DisableSR", null);
                    return v is int && (int)v == 1;
                }
            }
            catch (Exception) { return false; }
        }

        private static char LettreSysteme()
        {
            var d = Environment.GetEnvironmentVariable("SystemDrive");
            return string.IsNullOrEmpty(d) ? 'C' : char.ToUpperInvariant(d[0]);
        }

        /// <summary>SystemRestore.Enable (ce qu'appelle Enable-ComputerRestore) : active la protection du système sur le lecteur.</summary>
        private static uint Activer(string lecteur)
        {
            try
            {
                using (var classe = new ManagementClass(new ManagementScope(@"\\.\root\default"), new ManagementPath("SystemRestore"), null))
                using (var entree = classe.GetMethodParameters("Enable"))
                {
                    entree["Drive"] = lecteur;
                    using (var sortie = classe.InvokeMethod("Enable", entree, null))
                        return sortie == null ? 0u : Convert.ToUInt32(sortie["ReturnValue"]);
                }
            }
            catch (Exception ex) { TraceAppli.Erreur("point de restauration (activation de la protection)", ex); return uint.MaxValue; }
        }

        private static bool LeverLimite(out bool existait, out object ancienne)
        {
            existait = false; ancienne = null;
            try
            {
                using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                // CreateSubKey : la clé manque sur certaines installations, et la limite par défaut (24 h) s'appliquerait alors.
                using (var k = hklm.CreateSubKey(CleFrequence, true))
                {
                    if (k == null) return false;
                    ancienne = k.GetValue(NomFrequence, null);
                    existait = ancienne != null;
                    k.SetValue(NomFrequence, 0, RegistryValueKind.DWord);
                    return true;
                }
            }
            catch (Exception ex) { TraceAppli.Erreur("point de restauration (limite de fréquence)", ex); return false; }
        }

        private static void RetablirLimite(bool existait, object ancienne)
        {
            try
            {
                using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var k = hklm.OpenSubKey(CleFrequence, true))
                {
                    if (k == null) return;
                    if (existait) k.SetValue(NomFrequence, Convert.ToInt32(ancienne), RegistryValueKind.DWord);
                    else k.DeleteValue(NomFrequence, false);
                }
            }
            catch (Exception ex) { TraceAppli.Erreur("point de restauration (limite de fréquence)", ex); }
        }
    }
}
