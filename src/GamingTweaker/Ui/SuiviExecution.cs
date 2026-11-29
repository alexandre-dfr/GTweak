using System;
using System.Collections.Generic;

namespace GamingTweaker.Ui
{
    /// <summary>
    /// Progression d'une exécution, lue sur les événements du script (« ##GT|plan|id », « ##GT|start|id », « ##GT|ok|id »…) :
    /// options prévues, options terminées et option en cours. Une relance du script (délai dépassé) réémet « plan » pour les options
    /// restantes : les ensembles évitent de les compter deux fois.
    /// </summary>
    public class SuiviExecution
    {
        private readonly HashSet<string> prevues = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> terminees = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Nombre d'options que le script va exécuter (0 tant que le script n'a pas démarré).</summary>
        public int Total { get { return prevues.Count; } }
        /// <summary>Options terminées (appliquées, en échec ou ignorées).</summary>
        public int Terminees { get { return terminees.Count; } }
        /// <summary>Identifiant de l'option en cours ; null entre deux options.</summary>
        public string EnCours { get; private set; }
        /// <summary>Part terminée (0 à 1).</summary>
        public double Proportion { get { return Total == 0 ? 0 : Math.Min(1.0, (double)Terminees / Total); } }

        /// <summary>Prend en compte une ligne brute du script ; renvoie vrai si la progression a changé.</summary>
        public bool Lire(string ligne)
        {
            if (string.IsNullOrEmpty(ligne) || !ligne.StartsWith("##GT|", StringComparison.Ordinal)) return false;
            var p = ligne.Split(new[] { '|' }, 4);
            if (p.Length < 3 || string.IsNullOrEmpty(p[2])) return false;
            var id = p[2];
            switch (p[1])
            {
                case "plan":
                    return prevues.Add(id);
                case "start":
                    prevues.Add(id);
                    if (EnCours == id) return false;
                    EnCours = id;
                    return true;
                case "ok":
                case "fail":
                case "skip":
                    prevues.Add(id);
                    if (EnCours == id) EnCours = null;
                    return terminees.Add(id);
                default:
                    return false;
            }
        }

        /// <summary>« Option 3 sur 12 » (numéro de l'option en cours) ; « Préparation… » avant la première option.</summary>
        public string TexteEtape()
        {
            if (Total == 0) return "Préparation…";
            if (Terminees >= Total) return "Fin de l'exécution…";
            int numero = Math.Min(Total, Terminees + 1);
            return "Option " + numero + " sur " + Total;
        }

        /// <summary>« En cours : titre » d'après l'option en cours ; vide entre deux options.</summary>
        public string TexteEnCours(Func<string, string> titre)
        {
            if (EnCours == null) return "";
            var t = titre == null ? null : titre(EnCours);
            return "En cours : " + (string.IsNullOrWhiteSpace(t) ? EnCours : t);
        }
    }
}
