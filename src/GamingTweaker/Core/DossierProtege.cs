using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace GamingTweaker.Core
{
    /// <summary>Aucune : rien à changer ; Appliquer : réécrire la DACL protégée ; Refuser : élément douteux, l'application s'arrête (jamais repris ni supprimé).</summary>
    public enum ActionProtection { Aucune, Appliquer, Refuser }

    /// <summary>Ce qui a été lu sur un élément du dossier (par poignée, sans suivre les liens).</summary>
    public class EntreeProtection
    {
        public bool EstRacine { get; set; }
        public bool EstDossier { get; set; }
        /// <summary>Point d'analyse (jonction, lien symbolique…) : jamais suivi.</summary>
        public bool EstLien { get; set; }
        /// <summary>Nombre de liens physiques du fichier.</summary>
        public int NombreLiens { get; set; }
        /// <summary>L'élément est sur un autre volume que la racine (redirection possible).</summary>
        public bool EstVolumeInattendu { get; set; }
        public string ProprietaireSid { get; set; }
        public bool DaclSure { get; set; }
        /// <summary>La DACL contient une entrée OWNER RIGHTS (S-1-3-4) effective : le propriétaire n'a pas de droits implicites (WRITE_DAC).</summary>
        public bool ProprietaireNeutralise { get; set; }
        /// <summary>Élément du dossier Run (TEMP des scripts) : des outils lancés par les options (winget) y créent des dossiers à leur nom.</summary>
        public bool EstTemporaire { get; set; }
    }

    public class DecisionProtection
    {
        public ActionProtection Action { get; set; }
        /// <summary>Raison en français d'un refus.</summary>
        public string Raison { get; set; }
    }

    public class AceInfo
    {
        public string Sid { get; set; }
        public int Masque { get; set; }
        public bool Autorise { get; set; }
        /// <summary>Entrée seulement héritable (INHERIT_ONLY) : sans effet sur l'élément lui-même.</summary>
        public bool HeriteSeulement { get; set; }
    }

    public class ResultatProtection
    {
        /// <summary>Non null : le dossier n'est pas sûr ; l'appli élevée s'arrête (code 2 en routine).</summary>
        public string Erreur { get; set; }
    }

    /// <summary>
    /// Dossier des données écrites avec des droits élevés et de la copie de la routine : %ProgramFiles%\GamingTweaker, où un utilisateur
    /// standard ne peut rien créer (ni pré-créer le dossier, ni y garder une poignée ouverte). Il est créé de façon atomique avec sa DACL protégée
    /// (SYSTEM et Administrateurs contrôle total, Utilisateurs lecture et exécution, propriétaire Administrateurs). S'il existe déjà, il doit
    /// appartenir à SYSTEM, aux Administrateurs ou à TrustedInstaller et ne pas être un point d'analyse ; sinon l'application refuse de continuer :
    /// rien n'est jamais repris ni supprimé. Le contenu est parcouru par poignée (liens non suivis, partage en lecture seule) et sa DACL réappliquée
    /// si elle accorde plus que la lecture à un autre compte ; un lien, un lien physique, un élément d'un autre volume ou (en mode élevé) un
    /// propriétaire non fiable dans le contenu provoquent aussi un refus. Exception : dans Run (TEMP des scripts), winget crée ses dossiers au nom
    /// de l'utilisateur même lancé élevé ; ils reçoivent la DACL protégée, dont l'entrée OWNER RIGHTS en lecture seule retire au propriétaire
    /// ses droits implicites (WRITE_DAC) : l'utilisateur ne peut ni en changer les droits ni y écrire.
    /// </summary>
    public static class DossierProtege
    {
        public const string SidSysteme = "S-1-5-18";
        public const string SidAdministrateurs = "S-1-5-32-544";
        public const string SidUtilisateurs = "S-1-5-32-545";
        public const string SidTrustedInstaller = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";
        /// <summary>OWNER RIGHTS : remplace les droits implicites du propriétaire (lecture du descripteur et WRITE_DAC) par ceux de l'entrée.</summary>
        public const string SidDroitsProprietaire = "S-1-3-4";
        /// <summary>Sous-dossier de la racine utilisé comme TEMP des scripts (PowerShellLanceur).</summary>
        public const string NomDossierRun = "Run";

        private const int LectureExecution = 0x1200A9;          // FileSystemRights.ReadAndExecute (Synchronize inclus)
        private const int ControleTotal = 0x1F01FF;             // FileSystemRights.FullControl
        private const int LectureGenerique = unchecked((int)0x80000000) | 0x20000000; // GENERIC_READ | GENERIC_EXECUTE

        // ---------- Décision pure ----------

        public static bool ProprietaireDeConfiance(string sid)
        {
            return sid == SidSysteme || sid == SidAdministrateurs || sid == SidTrustedInstaller;
        }

        /// <summary>Vrai si aucune entrée « autoriser » ne donne plus que lecture/exécution à un autre compte que SYSTEM, Administrateurs ou TrustedInstaller. DACL nulle : faux.</summary>
        public static bool DaclSure(IEnumerable<AceInfo> aces)
        {
            if (aces == null) return false;
            foreach (var a in aces)
            {
                if (!a.Autorise || ProprietaireDeConfiance(a.Sid)) continue;
                if ((a.Masque & ~(LectureExecution | LectureGenerique)) != 0) return false;
            }
            return true;
        }

        /// <summary>Vrai si une entrée « autoriser » OWNER RIGHTS s'applique à l'élément lui-même : son propriétaire n'a alors aucun droit implicite.</summary>
        public static bool ProprietaireNeutralise(IEnumerable<AceInfo> aces)
        {
            return aces != null && aces.Any(a => a.Autorise && !a.HeriteSeulement && a.Sid == SidDroitsProprietaire);
        }

        /// <param name="verifierProprietaire">Vrai quand l'appli est élevée. Hors élévation (tests), tout est créé par l'utilisateur courant : seuls liens et redirections sont refusés.</param>
        public static DecisionProtection Decider(EntreeProtection e, bool verifierProprietaire, string chemin)
        {
            if (e.EstLien)
                return Refus("lien ou jonction à la place d'un élément du dossier de données : " + chemin);
            if (e.EstRacine && !e.EstDossier)
                return Refus("le dossier de données est un fichier : " + chemin);
            if (!e.EstDossier && e.NombreLiens > 1)
                return Refus("lien physique dans le dossier de données : " + chemin);
            if (e.EstVolumeInattendu)
                return Refus("élément situé sur un autre volume (redirection) : " + chemin);
            if (verifierProprietaire && !ProprietaireDeConfiance(e.ProprietaireSid))
            {
                // Dans Run (TEMP des scripts), winget crée ses dossiers au nom de l'utilisateur, même lancé élevé : la DACL protégée,
                // avec OWNER RIGHTS en lecture seule, lui retire tout droit implicite de propriétaire. Partout ailleurs : refus.
                if (e.EstRacine || !e.EstTemporaire)
                    return Refus("propriétaire non fiable (" + (e.ProprietaireSid ?? "inconnu") + ") : " + chemin);
                return new DecisionProtection { Action = ActionProtection.Appliquer };
            }
            // Élevé : DACL sans OWNER RIGHTS (dossier créé par une version précédente) réécrite une fois.
            if (e.EstRacine || !e.DaclSure || (verifierProprietaire && !e.ProprietaireNeutralise)) return new DecisionProtection { Action = ActionProtection.Appliquer };
            return new DecisionProtection { Action = ActionProtection.Aucune };
        }

        private static DecisionProtection Refus(string raison) { return new DecisionProtection { Action = ActionProtection.Refuser, Raison = raison }; }

        /// <summary>
        /// DACL appliquée : SYSTEM et Administrateurs contrôle total, Utilisateurs lecture et exécution (héritables pour un dossier) et, en mode
        /// élevé, OWNER RIGHTS lecture et exécution : un élément créé au nom de l'utilisateur (winget) ne lui donne aucun droit de plus.
        /// </summary>
        public static RawAcl DaclAttendue(bool dossier, bool neutraliserProprietaire = false)
        {
            var flags = dossier ? AceFlags.ContainerInherit | AceFlags.ObjectInherit : AceFlags.None;
            var acl = new RawAcl(GenericAcl.AclRevision, 3);
            acl.InsertAce(acl.Count, new CommonAce(flags, AceQualifier.AccessAllowed, ControleTotal, new SecurityIdentifier(SidSysteme), false, null));
            acl.InsertAce(acl.Count, new CommonAce(flags, AceQualifier.AccessAllowed, ControleTotal, new SecurityIdentifier(SidAdministrateurs), false, null));
            acl.InsertAce(acl.Count, new CommonAce(flags, AceQualifier.AccessAllowed, LectureExecution, new SecurityIdentifier(SidUtilisateurs), false, null));
            if (neutraliserProprietaire)
                acl.InsertAce(acl.Count, new CommonAce(flags, AceQualifier.AccessAllowed, LectureExecution, new SecurityIdentifier(SidDroitsProprietaire), false, null));
            return acl;
        }

        /// <summary>Sécurité de création : DACL protégée attendue et, en mode élevé, propriétaire Administrateurs.</summary>
        public static DirectorySecurity SecuriteDeCreation(bool definirProprietaire)
        {
            var s = new DirectorySecurity();
            s.SetAccessRuleProtection(true, false);
            var heritage = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            s.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(SidSysteme), FileSystemRights.FullControl, heritage, PropagationFlags.None, AccessControlType.Allow));
            s.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(SidAdministrateurs), FileSystemRights.FullControl, heritage, PropagationFlags.None, AccessControlType.Allow));
            s.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(SidUtilisateurs), FileSystemRights.ReadAndExecute, heritage, PropagationFlags.None, AccessControlType.Allow));
            if (definirProprietaire)
            {
                s.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(SidDroitsProprietaire), FileSystemRights.ReadAndExecute, heritage, PropagationFlags.None, AccessControlType.Allow));
                s.SetOwner(new SecurityIdentifier(SidAdministrateurs));
            }
            return s;
        }

        // ---------- Application ----------

        /// <summary>Au démarrage élevé, avant toute lecture ou écriture du dossier. Non élevé : rien.</summary>
        public static ResultatProtection SecuriserAuDemarrage(string racine, Func<bool> estAdministrateur, bool definirProprietaire = true)
        {
            var r = new ResultatProtection();
            bool admin;
            try { admin = estAdministrateur(); } catch (Exception) { admin = false; }
            if (!admin) return r;
            try { Securiser(racine, definirProprietaire); }
            catch (Exception ex) { r.Erreur = "Le dossier de données " + racine + " n'est pas sûr : " + ex.Message; }
            return r;
        }

        /// <summary>Crée un sous-dossier de façon atomique avec la DACL protégée (aucun instant sans protection).</summary>
        public static void CreerDossier(string chemin, bool definirProprietaire = true)
        {
            Directory.CreateDirectory(chemin, SecuriteDeCreation(definirProprietaire));
        }

        /// <summary>Crée le dossier (DACL protégée, atomique) ou vérifie celui qui existe, puis contrôle tout son contenu. Lève une exception (refus) si un élément n'est pas sûr.</summary>
        public static void Securiser(string racine)
        {
            Securiser(racine, true);
        }

        internal static void Securiser(string racine, bool definirProprietaire)
        {
            if (string.IsNullOrWhiteSpace(racine)) throw new ArgumentException("Dossier à sécuriser non précisé.");
            racine = Path.GetFullPath(racine).TrimEnd('\\');
            if (!Existe(racine)) CreerDossier(racine, definirProprietaire);
            Traiter(racine, true, definirProprietaire, 0, false);
        }

        /// <summary>
        /// Traite un élément par sa poignée, ouverte sans suivre les liens et en partage lecture seule. Pour un dossier, la poignée est tenue
        /// pendant le traitement de ses enfants. Lève une exception (texte en français) au premier élément refusé.
        /// </summary>
        private static void Traiter(string chemin, bool estRacine, bool verifierProprietaire, uint volumeRacine, bool estTemporaire)
        {
            using (var h = Ouvrir(chemin))
            {
                BY_HANDLE_FILE_INFORMATION info;
                if (!GetFileInformationByHandle(h, out info)) throw new Win32Exception(Marshal.GetLastWin32Error(), "Lecture des attributs impossible : " + chemin);
                bool estDossier = (info.FileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0;
                if (estRacine) volumeRacine = info.VolumeSerialNumber;

                string proprio; List<AceInfo> aces;
                LireSecurite(h, chemin, out proprio, out aces);
                var d = Decider(new EntreeProtection
                {
                    EstRacine = estRacine, EstDossier = estDossier, EstLien = (info.FileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0,
                    NombreLiens = (int)info.NumberOfLinks, EstVolumeInattendu = !estRacine && info.VolumeSerialNumber != volumeRacine,
                    ProprietaireSid = proprio, DaclSure = DaclSure(aces), ProprietaireNeutralise = ProprietaireNeutralise(aces), EstTemporaire = estTemporaire,
                }, verifierProprietaire, chemin);

                if (d.Action == ActionProtection.Refuser) throw new IOException("Refus de sécurité, " + d.Raison);
                if (d.Action == ActionProtection.Appliquer) Appliquer(h, chemin, estDossier, verifierProprietaire);
                if (d.Action == ActionProtection.Appliquer && verifierProprietaire && !ProprietaireDeConfiance(proprio))
                    TraceAppli.Ecrire("dossier protégé : élément de Run au nom d'un utilisateur (" + proprio + "), droits du propriétaire retirés : " + chemin);
                if (estDossier)
                    foreach (var enfant in Directory.GetFileSystemEntries(chemin))
                        Traiter(enfant, false, verifierProprietaire, volumeRacine,
                            estTemporaire || (estRacine && string.Equals(Path.GetFileName(enfant), NomDossierRun, StringComparison.OrdinalIgnoreCase)));
            }
        }

        private static SafeFileHandle Ouvrir(string chemin)
        {
            // FILE_READ_DATA (liste pour un dossier) fait jouer le contrôle de partage : une poignée concurrente en écriture ou suppression
            // (partage incompatible avec FILE_SHARE_READ) fait échouer l'ouverture.
            uint acces = READ_CONTROL | WRITE_DAC | FILE_READ_ATTRIBUTES | FILE_READ_DATA;
            var h = CreateFile(@"\\?\" + chemin, acces, FILE_SHARE_READ, IntPtr.Zero, 3 /* OPEN_EXISTING */,
                FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
            if (h.IsInvalid)
            {
                int e = Marshal.GetLastWin32Error();
                h.Dispose();
                if (e == ERROR_SHARING_VIOLATION || e == ERROR_LOCK_VIOLATION)
                    throw new IOException("élément ouvert par un autre programme (partage refusé) : " + chemin);
                throw new Win32Exception(e, "Ouverture impossible : " + chemin);
            }
            return h;
        }

        private static void LireSecurite(SafeFileHandle h, string chemin, out string proprio, out List<AceInfo> aces)
        {
            IntPtr pOwner, pGroup, pDacl, pSacl, pSd;
            int err = GetSecurityInfo(h, SE_FILE_OBJECT, OWNER_SECURITY_INFORMATION | DACL_SECURITY_INFORMATION, out pOwner, out pGroup, out pDacl, out pSacl, out pSd);
            if (err != 0) throw new Win32Exception(err, "Lecture des droits impossible : " + chemin);
            try
            {
                proprio = pOwner == IntPtr.Zero ? null : new SecurityIdentifier(pOwner).Value;
                aces = null;
                if (pDacl != IntPtr.Zero)
                {
                    int taille = Marshal.ReadInt16(pDacl, 2) & 0xFFFF;
                    var octets = new byte[taille];
                    Marshal.Copy(pDacl, octets, 0, taille);
                    aces = new List<AceInfo>();
                    foreach (GenericAce a in new RawAcl(octets, 0))
                    {
                        var k = a as KnownAce;
                        if (k == null) { aces.Add(new AceInfo { Sid = "?", Masque = -1, Autorise = true }); continue; } // inconnu : considéré dangereux
                        bool autorise = k.AceType == AceType.AccessAllowed || k.AceType == AceType.AccessAllowedObject || k.AceType == AceType.AccessAllowedCallback || k.AceType == AceType.AccessAllowedCallbackObject;
                        aces.Add(new AceInfo { Sid = k.SecurityIdentifier.Value, Masque = k.AccessMask, Autorise = autorise, HeriteSeulement = (k.AceFlags & AceFlags.InheritOnly) != 0 });
                    }
                }
            }
            finally { LocalFree(pSd); }
        }

        /// <summary>
        /// Écrit la DACL (jamais le propriétaire) sur la poignée par SetKernelObjectSecurity : aucune propagation automatique vers le contenu.
        /// </summary>
        private static void Appliquer(SafeFileHandle h, string chemin, bool estDossier, bool neutraliserProprietaire)
        {
            var sd = new RawSecurityDescriptor(
                ControlFlags.DiscretionaryAclPresent | ControlFlags.DiscretionaryAclProtected | ControlFlags.SelfRelative,
                null, null, null, DaclAttendue(estDossier, neutraliserProprietaire));
            var octets = new byte[sd.BinaryLength]; sd.GetBinaryForm(octets, 0);
            if (!SetKernelObjectSecurity(h, DACL_SECURITY_INFORMATION, octets))
            {
                int e = Marshal.GetLastWin32Error();
                throw new Win32Exception(e, "Application des droits impossible (" + new Win32Exception(e).Message + ") : " + chemin);
            }
        }

        private static bool Existe(string chemin)
        {
            return GetFileAttributes(@"\\?\" + chemin) != INVALID_FILE_ATTRIBUTES;
        }

        // ---------- Win32 ----------

        private const uint FILE_READ_DATA = 0x0001, READ_CONTROL = 0x00020000, WRITE_DAC = 0x00040000, FILE_READ_ATTRIBUTES = 0x0080;
        private const uint FILE_SHARE_READ = 0x1;
        private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000, FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
        private const uint FILE_ATTRIBUTE_DIRECTORY = 0x10, FILE_ATTRIBUTE_REPARSE_POINT = 0x400, INVALID_FILE_ATTRIBUTES = 0xFFFFFFFF;
        private const int SE_FILE_OBJECT = 1;
        private const int ERROR_SHARING_VIOLATION = 32, ERROR_LOCK_VIOLATION = 33;
        private const uint OWNER_SECURITY_INFORMATION = 0x1, DACL_SECURITY_INFORMATION = 0x4;

        [StructLayout(LayoutKind.Sequential)]
        private struct BY_HANDLE_FILE_INFORMATION
        {
            public uint FileAttributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime, LastAccessTime, LastWriteTime;
            public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string nom, uint acces, uint partage, IntPtr sec, uint disposition, uint flags, IntPtr modele);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle h, out BY_HANDLE_FILE_INFORMATION info);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFileAttributes(string nom);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr p);
        [DllImport("advapi32.dll")]
        private static extern int GetSecurityInfo(SafeFileHandle h, int type, uint quoi, out IntPtr owner, out IntPtr group, out IntPtr dacl, out IntPtr sacl, out IntPtr sd);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool SetKernelObjectSecurity(SafeFileHandle h, uint quoi, byte[] sd);
    }
}
