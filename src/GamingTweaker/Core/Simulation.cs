using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace GamingTweaker.Core
{
    /// <summary>
    /// « --profile &lt;fichier&gt; --dry-run » : ce que ferait la routine, sans rien modifier. Les options sont listées dans l'ordre
    /// d'exécution, avec leur état détecté sur ce PC (déjà en place : ignorée ; à appliquer ; état inconnu).
    /// </summary>
    public static class Simulation
    {
        public static string Niveau(RiskLevel? r)
        {
            switch (r)
            {
                case RiskLevel.Sur: return "Sûr";
                case RiskLevel.Avance: return "Avancé";
                default: return "Risqué";
            }
        }

        /// <summary>Décision pure (testée) : une option réversible déjà en place n'est pas réexécutée (comme dans RunPipeline).</summary>
        public static string Action(CatalogItem it, DetectState etat)
        {
            if (it.Reversible && etat == DetectState.Applied) return "déjà en place, ignorée";
            if (etat == DetectState.NotApplied) return "à appliquer";
            if (!it.Reversible) return "exécutée (action ponctuelle)";
            return "à appliquer (état actuel inconnu)";
        }

        /// <summary>Texte de la simulation (testé). <paramref name="etats"/> : détection préalable ; une option absente est « inconnue ».</summary>
        public static string Decrire(IEnumerable<CatalogItem> catalogue, Selection s, IDictionary<string, DetectState> etats,
            IEnumerable<string> avertissements, bool memeUtilisateur)
        {
            etats = etats ?? new Dictionary<string, DetectState>();
            var choisies = (catalogue ?? Enumerable.Empty<CatalogItem>()).Where(i => s != null && s.OptionIds.Contains(i.Id))
                .OrderBy(i => Catalogue.RangMenu(i.Menu)).ThenBy(i => i.Ordre).ToList();
            var sb = new StringBuilder();
            sb.AppendLine("Simulation (--dry-run) : rien n'est modifié.");
            sb.AppendLine();
            if (choisies.Count == 0) sb.AppendLine("Aucune option de ce profil ne s'applique à ce PC.");
            int n = 0, aFaire = 0;
            string menu = null;
            foreach (var it in choisies)
            {
                if (it.Menu != menu) { menu = it.Menu; sb.AppendLine("[" + menu + "]"); }
                DetectState st;
                if (!etats.TryGetValue(it.Id, out st)) st = DetectState.Unknown;
                string action = !memeUtilisateur && it.Hkcu ? "ignorée (exécution sous un autre compte que celui du bureau)" : Action(it, st);
                if (!action.StartsWith("déjà", StringComparison.Ordinal) && !action.StartsWith("ignorée", StringComparison.Ordinal)) aFaire++;
                n++;
                sb.Append("  ").Append(n).Append(". ").Append(it.Titre ?? it.Id).Append(" (").Append(it.Id).Append(", ").Append(Niveau(it.Risque)).Append(") : ").AppendLine(action);
                List<string> elements;
                if (!string.IsNullOrEmpty(it.Liste) && s.Listes != null && s.Listes.TryGetValue(it.Liste, out elements) && elements != null && elements.Count > 0)
                    sb.Append("     éléments : ").AppendLine(string.Join(", ", elements));
            }
            sb.AppendLine();
            sb.AppendLine(aFaire + " option(s) seraient exécutées sur " + choisies.Count + ".");
            if (choisies.Any(i => i.Reversible || i.PointRestauration))
                sb.AppendLine("Un point de restauration serait créé avant.");
            if (choisies.Any(i => i.Redemarrage))
                sb.AppendLine("Certaines options demandent un redémarrage pour prendre effet.");
            var av = (avertissements ?? Enumerable.Empty<string>()).Where(a => !string.IsNullOrEmpty(a)).ToList();
            if (av.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Avertissements :");
                foreach (var a in av) sb.AppendLine("  - " + a);
            }
            return sb.ToString();
        }
    }
}
