using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GamingTweaker.Core
{
    /// <summary>
    /// Client HTTP unique de l'appli (mise à jour intégrée, recherche du pilote NVIDIA) : connexions réutilisées, TLS réglé une fois.
    /// Le client n'a pas de délai global : chaque requête a le sien (attente des en-têtes, lecture complète) et sa taille maximale,
    /// vérifiée pendant la lecture (un en-tête Content-Length peut manquer ou mentir).
    /// </summary>
    public static class Reseau
    {
        private static readonly Lazy<HttpClient> client = new Lazy<HttpClient>(() =>
        {
            Tls.Activer();
            return new HttpClient { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        });

        /// <summary>« GamingTweaker/0.9.3 » : aucun identifiant de la machine ni de l'utilisateur.</summary>
        public static string AgentUtilisateur { get { return "GamingTweaker/" + MiseAJour.VersionCourante; } }

        /// <summary>
        /// Requête GET ; rend la main dès les en-têtes reçus (le corps se lit ensuite, borné par l'appelant). Au-delà de
        /// <paramref name="delaiEntetes"/> : <see cref="TaskCanceledException"/>, comme le délai d'un HttpClient.
        /// </summary>
        public static async Task<HttpResponseMessage> GetAsync(string url, TimeSpan delaiEntetes, string accept = null, bool agent = true)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (agent) req.Headers.UserAgent.ParseAdd(AgentUtilisateur);
            if (!string.IsNullOrEmpty(accept)) req.Headers.Accept.ParseAdd(accept);
            using (var cts = new CancellationTokenSource(delaiEntetes))
            {
                try { return await client.Value.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false); }
                finally { req.Dispose(); }
            }
        }

        /// <summary>
        /// Texte de la réponse, lu en entier dans le délai <paramref name="delai"/> (en-têtes et corps) et limité à <paramref name="max"/> octets
        /// (<see cref="InvalidDataException"/> au-delà). Code HTTP d'échec : <see cref="HttpRequestException"/>, ou null si
        /// <paramref name="nullSiEchec"/>.
        /// </summary>
        public static async Task<string> LireTexteAsync(string url, TimeSpan delai, long max, string accept = null, bool agent = true, bool nullSiEchec = false)
        {
            var debut = DateTime.UtcNow;
            using (var r = await GetAsync(url, delai, accept, agent).ConfigureAwait(false))
            {
                if (!r.IsSuccessStatusCode)
                {
                    if (nullSiEchec) return null;
                    r.EnsureSuccessStatusCode();
                }
                var annonce = r.Content.Headers.ContentLength;
                if (annonce.HasValue && annonce.Value > max) throw new InvalidDataException("Réponse trop grande (" + annonce.Value + " octets, " + max + " au plus).");
                var reste = delai - (DateTime.UtcNow - debut);
                if (reste <= TimeSpan.Zero) throw new TaskCanceledException("Délai dépassé pendant la lecture de la réponse.");
                using (var src = await r.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var dst = new MemoryStream())
                {
                    // Le délai restant borne la lecture : sans données pendant ce temps, le flux est fermé (TimeoutException).
                    await MiseAJour.CopierBorneAsync(src, dst, max, null, annonce, reste).ConfigureAwait(false);
                    return Decoder(dst.ToArray(), r.Content.Headers.ContentType == null ? null : r.Content.Headers.ContentType.CharSet);
                }
            }
        }

        /// <summary>UTF-8 par défaut (API GitHub, NVIDIA), ou le jeu de caractères annoncé s'il est reconnu ; marque d'ordre des octets retirée.</summary>
        internal static string Decoder(byte[] octets, string charset)
        {
            Encoding enc = new UTF8Encoding(false);
            if (!string.IsNullOrEmpty(charset))
            {
                try { enc = Encoding.GetEncoding(charset.Trim('"')); } catch (ArgumentException) { }
            }
            using (var r = new StreamReader(new MemoryStream(octets), enc, true)) return r.ReadToEnd();
        }
    }
}
