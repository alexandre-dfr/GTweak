using System;
using Microsoft.Win32;

namespace GamingTweaker.Core
{
    /// <summary>
    /// Stratégie d'exécution PowerShell imposée par une stratégie de groupe (MachinePolicy ou UserPolicy). Elle l'emporte sur le
    /// paramètre « -ExecutionPolicy Bypass » des scripts de l'outil : sous AllSigned, ou avec les scripts désactivés, chaque option
    /// échouerait avec une erreur peu parlante. L'interface et le rapport le disent clairement à la place.
    /// RemoteSigned, Unrestricted et Bypass ne gênent pas : les scripts de l'outil sont écrits localement, sans marque Internet.
    /// </summary>
    public static class StrategiePowerShell
    {
        private const string Cle = @"SOFTWARE\Policies\Microsoft\Windows\PowerShell";

        public const string MessageBandeau = "Une stratégie de groupe impose la stratégie d'exécution PowerShell « {0} » ({1}) : "
            + "elle bloque les scripts de GamingTweaker, et les options échoueront. Elle se règle dans l'éditeur de stratégie de groupe "
            + "(Configuration ordinateur ou utilisateur > Modèles d'administration > Composants Windows > Windows PowerShell > "
            + "« Activer l'exécution des scripts ») ; sur un PC professionnel, voyez avec votre service informatique.";

        /// <summary>
        /// Décision pure (testée) : nom de la stratégie qui bloque les scripts non signés, ou null si elle les laisse passer
        /// (ou si aucune stratégie n'est imposée). EnableScripts = 0 désactive tout script (Restricted).
        /// </summary>
        public static string Bloquante(object enableScripts, object strategie)
        {
            int active;
            if (enableScripts == null) return null;   // aucune stratégie de groupe : -ExecutionPolicy Bypass s'applique
            try { active = Convert.ToInt32(enableScripts); }
            catch (Exception) { return null; }
            if (active == 0) return "Restricted";
            var nom = (strategie as string ?? "").Trim();
            if (nom.Equals("AllSigned", StringComparison.OrdinalIgnoreCase)) return "AllSigned";
            if (nom.Equals("Restricted", StringComparison.OrdinalIgnoreCase)) return "Restricted";
            return null;
        }

        /// <summary>Texte du bandeau, ou chaîne vide si rien ne bloque.</summary>
        public static string Bandeau(string blocage)
        {
            if (string.IsNullOrEmpty(blocage)) return "";
            var i = blocage.IndexOf('|');
            return i < 0 ? string.Format(MessageBandeau, blocage, "stratégie de groupe")
                : string.Format(MessageBandeau, blocage.Substring(0, i), blocage.Substring(i + 1));
        }

        /// <summary>
        /// Lecture de la machine : « Stratégie|portée » si une stratégie de groupe bloque les scripts, sinon null.
        /// MachinePolicy (HKLM) l'emporte sur UserPolicy (HKCU), comme dans PowerShell. Toute lecture impossible compte comme « rien ne bloque ».
        /// </summary>
        public static string Detecter()
        {
            var machine = Lire(RegistryHive.LocalMachine, out bool definieMachine);
            if (definieMachine) return machine == null ? null : machine + "|stratégie de l'ordinateur";
            var utilisateur = Lire(RegistryHive.CurrentUser, out bool _);
            return utilisateur == null ? null : utilisateur + "|stratégie de l'utilisateur";
        }

        private static string Lire(RegistryHive ruche, out bool definie)
        {
            definie = false;
            try
            {
                using (var racine = RegistryKey.OpenBaseKey(ruche, RegistryView.Registry64))
                using (var k = racine.OpenSubKey(Cle, false))
                {
                    if (k == null) return null;
                    var enable = k.GetValue("EnableScripts", null);
                    definie = enable != null;
                    return Bloquante(enable, k.GetValue("ExecutionPolicy", null));
                }
            }
            catch (Exception ex) { TraceAppli.Erreur("stratégie d'exécution PowerShell", ex); return null; }
        }
    }
}
