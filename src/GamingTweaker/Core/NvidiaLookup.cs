using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.Win32;
using Newtonsoft.Json.Linq;

namespace GamingTweaker.Core
{
    public class NvidiaDriverInfo
    {
        public string Version { get; set; }
        public string Url { get; set; }
    }

    /// <summary>Un produit NVIDIA de la recherche manuelle : série (psid) et produit (pfid).</summary>
    public class NvidiaProduct
    {
        public string Psid { get; set; }
        public string Pfid { get; set; }
    }

    /// <summary>Raison d'un échec de la recherche du pilote NVIDIA.</summary>
    public enum EchecNvidia
    {
        Aucun,
        /// <summary>Site NVIDIA injoignable (hors ligne, délai, erreur HTTP).</summary>
        Reseau,
        /// <summary>Réponse inattendue : le service NVIDIA a probablement changé.</summary>
        ReponseIllisible,
        /// <summary>Le nom du GPU n'est pas dans la liste des produits NVIDIA.</summary>
        GpuInconnu,
        /// <summary>GPU connu, mais aucun pilote de cette branche (Studio absent sur certains GPU, par exemple).</summary>
        PiloteIntrouvable,
    }

    /// <summary>Résultat de la recherche : <see cref="Info"/> en cas de succès, sinon <see cref="Echec"/> et éventuellement le message d'erreur.</summary>
    public class RechercheNvidia
    {
        public NvidiaDriverInfo Info { get; set; }
        public EchecNvidia Echec { get; set; }
        public string Detail { get; set; }
    }

    /// <summary>
    /// Recherche de la dernière version du pilote GeForce par l'accès NVIDIA non documenté (lookupValueSearch.aspx puis
    /// AjaxDriverService.php). Toute erreur renvoie null (ou la raison de l'échec, avec RechercherAsync) : l'interface propose alors la page officielle.
    /// </summary>
    public static class NvidiaLookup
    {
        public const string PageOfficielle = "https://www.nvidia.com/fr-fr/drivers/";
        public const string UrlProduits = "https://www.nvidia.com/Download/API/lookupValueSearch.aspx?TypeID=3";
        private static readonly Regex UrlValide = new Regex(@"^https://([a-z0-9\-]+\.)*nvidia\.com/\S+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static bool UrlAcceptee(string url) { return url != null && UrlValide.IsMatch(url); }

        /// <summary>Réponse JSON de DriverManualLookup → version et adresse ; null si la réponse est inconnue, en échec ou si l'adresse n'est pas en https sur nvidia.com.</summary>
        public static NvidiaDriverInfo Parse(string json)
        {
            AssemblyLoader.Register();
            return ParseCore(json);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static NvidiaDriverInfo ParseCore(string json)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(json)) return null;
                var o = JObject.Parse(json);
                if ((string)o["Success"] != "1") return null;
                var ids = o["IDS"] as JArray;
                if (ids == null || ids.Count == 0) return null;
                var d = ids[0]["downloadInfo"];
                if (d == null || (string)d["Success"] != "1") return null;
                var version = ((string)d["Version"] ?? "").Trim();
                var url = ((string)d["DownloadURL"] ?? "").Trim();
                if (version.Length == 0 || !UrlAcceptee(url)) return null;
                return new NvidiaDriverInfo { Version = version, Url = url };
            }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// Produits dont le nom est celui du GPU (« NVIDIA GeForce RTX 2050 » devient « GeForce RTX 2050 »), dans l'ordre de la réponse XML
        /// de lookupValueSearch. Si aucun nom ne correspond exactement, le nom sans suffixe de portable (« Laptop GPU », « with Max-Q Design »,
        /// « Max-Q ») est essayé : la liste NVIDIA ne reprend pas toujours le nom renvoyé par le pilote.
        /// </summary>
        public static List<NvidiaProduct> ParseProduits(string xml, string gpuName)
        {
            try { return ProduitsOuErreur(xml, gpuName); }
            catch (Exception) { return new List<NvidiaProduct>(); /* XML illisible : aucun produit */ }
        }

        /// <summary>Comme <see cref="ParseProduits"/>, mais lève l'exception si le XML est illisible.</summary>
        private static List<NvidiaProduct> ProduitsOuErreur(string xml, string gpuName)
        {
            var res = new List<NvidiaProduct>();
            var nom = Regex.Replace(gpuName ?? "", @"^\s*NVIDIA\s+", "", RegexOptions.IgnoreCase).Trim();
            if (nom.Length == 0) return res;
            var valeurs = XDocument.Parse(xml).Descendants("LookupValue").ToList();
            foreach (var candidat in NomsCandidats(nom))
            {
                foreach (var v in valeurs)
                {
                    var n = (string)v.Element("Name");
                    var pfid = (string)v.Element("Value");
                    var psid = (string)v.Attribute("ParentID");
                    if (!string.Equals(n == null ? null : n.Trim(), candidat, StringComparison.OrdinalIgnoreCase)) continue;
                    if (psid == null || pfid == null || !Regex.IsMatch(psid, @"^\d+$") || !Regex.IsMatch(pfid, @"^\d+$")) continue;
                    res.Add(new NvidiaProduct { Psid = psid, Pfid = pfid });
                }
                if (res.Count > 0) break;
            }
            return res;
        }

        private static readonly Regex SuffixePortable = new Regex(@"\s+(Laptop\s+GPU|with\s+Max-Q\s+Design|Max-Q)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Nom exact, puis nom sans suffixe de portable s'il en a un.</summary>
        internal static IEnumerable<string> NomsCandidats(string nom)
        {
            yield return nom;
            var court = nom;
            while (SuffixePortable.IsMatch(court)) court = SuffixePortable.Replace(court, "").Trim();
            if (court.Length > 0 && !string.Equals(court, nom, StringComparison.OrdinalIgnoreCase)) yield return court;
        }

        /// <summary>« 32.0.16.2101 » (version Windows du pilote) devient « 621.01 » (numérotation NVIDIA) ; null si le format est inattendu.</summary>
        public static string VersionNvidiaDepuisWindows(string windowsVersion)
        {
            var m = Regex.Match(windowsVersion ?? "", @"^\d+\.\d+\.(\d+)\.(\d+)$");
            if (!m.Success) return null;
            var chiffres = m.Groups[1].Value + m.Groups[2].Value.PadLeft(4, '0');
            if (chiffres.Length < 5) return null;
            chiffres = chiffres.Substring(chiffres.Length - 5);
            return chiffres.Substring(0, 3) + "." + chiffres.Substring(3);
        }

        /// <summary>branche : « GameReady » ou « Studio ». Renvoie null en cas d'échec (jamais d'exception).</summary>
        public static Task<NvidiaDriverInfo> FindLatestAsync(string gpuName, string branche)
        {
            return FindLatestAsync(gpuName, branche, HttpGetAsync, SystemeEstWindows11() ? 135 : 57);
        }

        /// <summary>osId : 135 = Windows 11, 57 = Windows 10 64 bits.</summary>
        public static async Task<NvidiaDriverInfo> FindLatestAsync(string gpuName, string branche, Func<string, Task<string>> get, int osId)
        {
            return (await RechercherAsync(gpuName, branche, get, osId)).Info;
        }

        /// <summary>Comme <see cref="FindLatestAsync(string, string)"/>, avec la raison d'un échec (jamais d'exception).</summary>
        public static Task<RechercheNvidia> RechercherAsync(string gpuName, string branche)
        {
            return RechercherAsync(gpuName, branche, HttpGetAsync, SystemeEstWindows11() ? 135 : 57);
        }

        /// <summary>osId : 135 = Windows 11, 57 = Windows 10 64 bits. Chaque échec est écrit dans la trace de l'application.</summary>
        public static async Task<RechercheNvidia> RechercherAsync(string gpuName, string branche, Func<string, Task<string>> get, int osId)
        {
            var crd = branche == "Studio" ? 1 : 0;
            string xml;
            try { xml = await get(UrlProduits); }
            catch (Exception ex) { return Echec(EchecNvidia.Reseau, "liste des produits", ex); }
            List<NvidiaProduct> produits;
            try { produits = ProduitsOuErreur(xml, gpuName); }
            catch (Exception ex) { return Echec(EchecNvidia.ReponseIllisible, "liste des produits", ex); }
            if (produits.Count == 0) return Echec(EchecNvidia.GpuInconnu, "« " + gpuName + " » absent de la liste des produits", null);

            var illisible = false;
            foreach (var p in produits)
            {
                string json;
                try
                {
                    json = await get("https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php?func=DriverManualLookup&psid="
                        + p.Psid + "&pfid=" + p.Pfid + "&osID=" + osId + "&languageCode=1033&beta=0&isWHQL=1&dltype=-1&dch=1&upCRD=" + crd + "&qnf=0&sort1=1&numberOfResults=1");
                }
                catch (Exception ex) { return Echec(EchecNvidia.Reseau, "recherche du pilote " + branche, ex); }
                var info = Parse(json);
                if (info != null) return new RechercheNvidia { Info = info };
                if (!EstJson(json)) illisible = true;
            }
            return illisible
                ? Echec(EchecNvidia.ReponseIllisible, "recherche du pilote " + branche + " : réponse inattendue", null)
                : Echec(EchecNvidia.PiloteIntrouvable, "aucun pilote " + branche + " pour « " + gpuName + " »", null);
        }

        private static bool EstJson(string texte)
        {
            try { JObject.Parse(texte ?? ""); return true; }
            catch (Exception) { return false; }
        }

        private static RechercheNvidia Echec(EchecNvidia raison, string contexte, Exception ex)
        {
            TraceAppli.Erreur("Recherche du pilote NVIDIA (" + contexte + ")", ex);
            return new RechercheNvidia { Echec = raison, Detail = ex == null ? null : ex.Message };
        }

        private static bool SystemeEstWindows11()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    int build;
                    return k != null && int.TryParse(Convert.ToString(k.GetValue("CurrentBuildNumber")), out build) && build >= 22000;
                }
            }
            catch (Exception) { return false; }
        }

        /// <summary>Taille maximale d'une réponse du site de NVIDIA (la liste des produits fait quelques centaines de Ko).</summary>
        public const int TailleMaxReponse = 32 * 1024 * 1024;

        /// <summary>Sans User-Agent, comme avant le client partagé : le site de NVIDIA reçoit la même requête.</summary>
        private static Task<string> HttpGetAsync(string url)
        {
            return Reseau.LireTexteAsync(url, TimeSpan.FromSeconds(30), TailleMaxReponse, null, false);
        }
    }
}
