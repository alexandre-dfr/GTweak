using System.Net;

namespace GamingTweaker.Core
{
    /// <summary>
    /// Protocoles TLS des connexions HTTPS. Une appli net48 part de SystemDefault (Windows choisit : TLS 1.2, et TLS 1.3 sur Windows 11) ;
    /// « |= Tls12 » sur SystemDefault (0) donnait TLS 1.2 seul. Tls12 n'est ajouté que si une autre valeur a été imposée.
    /// </summary>
    public static class Tls
    {
        public static void Activer()
        {
            var p = ServicePointManager.SecurityProtocol;
            if (p == SecurityProtocolType.SystemDefault) return;
            ServicePointManager.SecurityProtocol = p | SecurityProtocolType.Tls12;
        }
    }
}
