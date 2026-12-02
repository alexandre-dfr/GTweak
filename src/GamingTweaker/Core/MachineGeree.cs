using System;
using System.Collections.Generic;
using System.Management;
using Microsoft.Win32;

namespace GamingTweaker.Core
{
    /// <summary>
    /// Machine gérée par une organisation : jointe à un domaine Active Directory, à Microsoft Entra ID (Azure AD) ou inscrite à une
    /// gestion des appareils (MDM, Intune). Ses stratégies peuvent rétablir les réglages au prochain rafraîchissement et l'organisation
    /// peut interdire ce type d'outil : l'interface le signale et la routine demande une confirmation.
    /// </summary>
    public static class MachineGeree
    {
        public const string MessageBandeau = "PC géré par une organisation détecté ({0}) : ses stratégies peuvent annuler certains réglages, "
            + "et votre service informatique peut interdire ce type d'outil. Sur un PC professionnel, demandez-lui avant d'appliquer des options.";

        /// <summary>Décision pure : liste lisible des gestions détectées (vide : machine non gérée).</summary>
        public static List<string> Raisons(bool domaine, bool entraId, int inscriptionsMdm)
        {
            var r = new List<string>();
            if (domaine) r.Add("domaine Active Directory");
            if (entraId) r.Add("Microsoft Entra ID");
            if (inscriptionsMdm > 0) r.Add("gestion des appareils (MDM)");
            return r;
        }

        /// <summary>Texte du bandeau, ou chaîne vide si la machine n'est pas gérée.</summary>
        public static string Bandeau(IList<string> raisons)
        {
            if (raisons == null || raisons.Count == 0) return "";
            return string.Format(MessageBandeau, string.Join(", ", raisons));
        }

        /// <summary>
        /// Une inscription MDM réelle est une sous-clé de HKLM\SOFTWARE\Microsoft\Enrollments portant un ProviderID non vide et
        /// dans l'état inscrit (EnrollmentState = 1). Les sous-clés techniques (Context, Ownership, Status…) n'ont pas de ProviderID.
        /// </summary>
        public static bool InscriptionMdmActive(string providerId, object enrollmentState)
        {
            if (string.IsNullOrWhiteSpace(providerId)) return false;
            if (enrollmentState == null) return true;   // ancien format sans état : la présence d'un fournisseur suffit
            try { return Convert.ToInt32(enrollmentState) == 1; }
            catch (Exception) { return false; }
        }

        /// <summary>Lecture de la machine ; toute source illisible compte comme « non géré » (tracé dans app.log).</summary>
        public static List<string> Detecter()
        {
            return Raisons(Domaine(), EntraId(), InscriptionsMdm());
        }

        private static bool Domaine()
        {
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT PartOfDomain FROM Win32_ComputerSystem"))
                using (var items = searcher.Get())
                {
                    foreach (ManagementBaseObject o in items)
                    {
                        using (o) if (o["PartOfDomain"] is bool b && b) return true;
                    }
                }
            }
            catch (Exception ex) { TraceAppli.Erreur("Infos système : appartenance à un domaine (WMI)", ex); }
            return false;
        }

        private static bool EntraId()
        {
            try
            {
                using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var k = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\CloudDomainJoin\JoinInfo"))
                    return k != null && k.SubKeyCount > 0;
            }
            catch (Exception ex) { TraceAppli.Erreur("Infos système : jonction Microsoft Entra ID (registre)", ex); return false; }
        }

        private static int InscriptionsMdm()
        {
            int n = 0;
            try
            {
                using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var racine = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Enrollments"))
                {
                    if (racine == null) return 0;
                    foreach (var nom in racine.GetSubKeyNames())
                    {
                        using (var k = racine.OpenSubKey(nom))
                            if (k != null && InscriptionMdmActive(k.GetValue("ProviderID") as string, k.GetValue("EnrollmentState"))) n++;
                    }
                }
            }
            catch (Exception ex) { TraceAppli.Erreur("Infos système : inscriptions MDM (registre)", ex); }
            return n;
        }
    }
}
