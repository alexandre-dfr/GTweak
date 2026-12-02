using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using GamingTweaker.Core;
using GamingTweaker.Lists;

namespace GamingTweaker.Ui
{
    public partial class MainViewModel
    {
        // ---------- Aperçu et exécution ----------

        public IReadOnlyList<PreviewRow> BuildPreview()
        {
            return Options.Where(o => o.IsChecked).OrderBy(o => Core.Catalogue.RangMenu(o.Menu)).ThenBy(o => o.Item.Ordre).Select(o => new PreviewRow
            {
                Id = o.Id, Menu = o.Menu,
                Titre = o.Titre + (o.Liste == null ? "" : o.Liste.EstVide ? " : aucun élément choisi, non exécutée" : " (" + o.Liste.ResumeCourt + ")")
                      + (SeraSautee(o) ? " : " + NoteDejaEnPlace : ""),
                DejaEnPlace = SeraSautee(o), Risque = o.Risque,
                Reversibilite = o.Reversible ? (string.IsNullOrWhiteSpace(o.Item.AnnulationPartielle) ? "Annulable" : "Annulable en partie : " + o.Item.AnnulationPartielle) : "définitif",
                Redemarrage = o.Redemarrage ? "Redémarrage requis" : "",
                Taille = "—",
            }).ToList();
        }

        public const string NoteDejaEnPlace = "déjà en place, ne sera pas réexécutée";

        /// <summary>
        /// Option que l'exécution ne relancera pas : réversible et donnée « Déjà appliqué » par la détection (même règle que la détection
        /// préalable du pipeline, qui la note « déjà appliquée » sans rien modifier).
        /// </summary>
        private static bool SeraSautee(OptionViewModel o) { return o.Reversible && o.Liste == null && o.Etat == EtatDejaApplique; }

        /// <summary>Synthèse de l'aperçu : options annulables, définitives, et celles qui demandent un redémarrage.</summary>
        public static string ResumeApercu(IReadOnlyList<PreviewRow> lignes)
        {
            int annulables = lignes.Count(l => l.Reversibilite != "définitif");
            int definitives = lignes.Count(l => l.Reversibilite == "définitif");
            int redemarrage = lignes.Count(l => !string.IsNullOrEmpty(l.Redemarrage));
            return annulables + " annulable" + (annulables > 1 ? "s" : "") + " · " + definitives + " définitive" + (definitives > 1 ? "s" : "")
                 + " · " + redemarrage + " nécessit" + (redemarrage > 1 ? "ent" : "e") + " un redémarrage";
        }

        /// <summary>
        /// Lance les estimations de taille des options de l'aperçu (scripts en lecture seule) et renseigne la colonne Taille.
        /// Renvoie le texte du total (« Total estimé : 1,2 Go »), ou une chaîne vide si aucune estimation n'est disponible.
        /// </summary>
        public async Task<string> EstimerAsync(IReadOnlyList<PreviewRow> lignes)
        {
            var parId = items.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
            var concernes = lignes.Where(l => l.Id != null && parId.ContainsKey(l.Id) && !string.IsNullOrWhiteSpace(parId[l.Id].Estimate))
                                  .Select(l => parId[l.Id]).ToList();
            if (concernes.Count == 0) return "";
            Dictionary<string, long?> res;
            try { res = await estimate(concernes); }
            catch (Exception) { return ""; }
            if (res == null) return "";
            long total = 0; int connues = 0;
            foreach (var l in lignes)
            {
                long? v;
                if (l.Id == null || !res.TryGetValue(l.Id, out v) || v == null) continue;
                l.Taille = Estimation.FormatTaille(v.Value);
                total += v.Value; connues++;
            }
            if (connues == 0) return "";
            return "Total estimé : " + Estimation.FormatTaille(total) + (connues < lignes.Count ? " (options sans estimation exclues)" : "");
        }

        /// <summary>Le script exact qui sera exécuté (le dossier de session réel n'existe qu'au lancement).</summary>
        public string BuildPreviewScript()
        {
            return ScriptBuilder.Build(items, BuildSelection(), @"<dossier de la session>\journal.jsonl", paths == null ? null : paths.QuarantineDir);
        }

        /// <summary>
        /// Comme <see cref="BuildPreviewScript"/>, hors du thread de l'interface : la sélection est lue ici, le script est construit sur un autre
        /// thread (la première résolution de winget lance PowerShell, jusqu'à 30 s).
        /// </summary>
        public Task<string> BuildPreviewScriptAsync()
        {
            var selection = BuildSelection();
            var quarantaine = paths == null ? null : paths.QuarantineDir;
            var catalogue = items;
            return Task.Run(() => ScriptBuilder.Build(catalogue, selection, @"<dossier de la session>\journal.jsonl", quarantaine));
        }

        /// <summary>Script de l'aperçu précédé de l'en-tête d'export.</summary>
        public static string EnTeteExport(string script)
        {
            return "# GamingTweaker : script exporté depuis l'aperçu.\r\n# " + NoteApercu + "\r\n\r\n" + script;
        }

        public const string NoteApercu = "Le dossier de session est créé au lancement ; les options déjà appliquées ou ignorées ne seront pas exécutées.";

        /// <summary>Script à exporter : le script de l'aperçu précédé d'un en-tête explicatif.</summary>
        public string BuildExportScript()
        {
            return EnTeteExport(BuildPreviewScript());
        }

        public Task<SessionReport> LancerAsync(IProgress<string> log, CancellationToken ct)
        {
            var req = new RunRequest
            {
                Selection = BuildSelection(), CatalogItems = items, Facts = facts, Paths = paths,
                ConfirmSansPointDeRestauration = ConfirmSansPointDeRestauration,
            };
            if (run == null) throw new InvalidOperationException("Aucun exécuteur configuré.");
            // Le pipeline prend le verrou et crée le point de restauration avant son premier await : hors du thread de l'interface.
            return Task.Run(() => run(req, log, ct));
        }

        /// <summary>Titre lisible d'une option (son identifiant si elle n'est pas au catalogue de ce PC).</summary>
        public string TitreOption(string id)
        {
            var o = Options.FirstOrDefault(x => x.Id == id);
            if (o != null) return o.Titre;
            var it = items.FirstOrDefault(x => x.Id == id);
            return it != null && !string.IsNullOrWhiteSpace(it.Titre) ? it.Titre : id;
        }

        /// <summary>Ligne lisible pour le journal en direct ; null pour les lignes techniques à masquer.</summary>
        public string FormaterLigne(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return null;
            if (!line.StartsWith("##GT|", StringComparison.Ordinal)) return line;
            var p = line.Split(new[] { '|' }, 4);
            if (p.Length < 3) return null;
            var t = TitreOption(p[2]);
            var msg = p.Length > 3 && !string.IsNullOrWhiteSpace(p[3]) ? " (" + p[3].Trim() + ")" : "";
            switch (p[1])
            {
                case "start": return "En cours : " + t;
                case "ok": return "Appliqué : " + t + msg;
                case "fail": return "Échec : " + t + msg;
                case "skip": return "Ignoré : " + t + msg;
                default: return null;
            }
        }

        /// <summary>
        /// Suite d'une exécution, dans la fenêtre principale : les options appliquées (ou déjà en place) sont décochées, pour qu'un
        /// second « LANCER » ne relance pas un nettoyage ou des mises à jour déjà faits ; celles en échec ou non exécutées restent
        /// cochées, prêtes à être relancées. Le message résume la suite (relance, redémarrage).
        /// </summary>
        public void ApresExecution(SessionReport r)
        {
            if (r == null || r.SessionDir == null) return;   // rien n'a été exécuté : la sélection est intacte
            var faites = new HashSet<string>(r.Items.Where(i => i.Status == OutcomeStatus.Ok || i.Status == OutcomeStatus.AlreadyApplied).Select(i => i.Id), StringComparer.Ordinal);
            int decochees = 0;
            foreach (var o in Options.Where(o => o.IsChecked && faites.Contains(o.Id))) { o.IsChecked = false; decochees++; }
            int restantes = SelectedCount;
            int echecs = r.Items.Count(i => i.Status == OutcomeStatus.Failed);
            var phrases = new List<string>();
            if (decochees > 0)
                phrases.Add(decochees + " option" + (decochees > 1 ? "s" : "") + " appliquée" + (decochees > 1 ? "s" : "") + " décochée" + (decochees > 1 ? "s" : "") + ".");
            if (restantes > 0)
                phrases.Add((echecs > 0 ? "Les options en échec ou non exécutées restent cochées" : "Les options non exécutées restent cochées")
                          + " : corrigez la cause indiquée dans le résumé, puis relancez.");
            if (r.RedemarrageRequis) phrases.Add("Redémarrez le PC pour terminer.");
            if (!string.IsNullOrEmpty(profilSelectionne) && decochees > 0) phrases.Add("« Recharger » recoche le profil.");
            if (r.Items.Any(i => i.Status == OutcomeStatus.Ok && items.Any(c => c.Id == i.Id && c.Menu == "Optimisation")) && PartieMesureeAvant())
                phrases.Add("Une partie a été mesurée avant : mesurez la même scène maintenant (Historique > Mesures) pour voir l'effet sur les FPS.");
            Message = string.Join(" ", phrases);
        }

        private bool PartieMesureeAvant()
        {
            try { return paths != null && !string.IsNullOrEmpty(paths.MachineDir) && MesuresJeu.List(paths.MachineDir).Any(m => m.FpsMoyen.HasValue); }
            catch (Exception) { return false; }
        }

        public static string RapportTexte(SessionReport r, IReadOnlyList<CatalogItem> catalogue)
        {
            var titres = catalogue.ToDictionary(c => c.Id, c => c.Titre);
            var sb = new StringBuilder();
            if (r.SessionDir == null)
            {
                sb.AppendLine("Rien n'a été exécuté.");
            }
            else
            {
                foreach (var it in r.Items)
                {
                    string t; if (!titres.TryGetValue(it.Id, out t)) t = it.Id;
                    var st = it.Status == OutcomeStatus.Ok ? "Appliqué" : it.Status == OutcomeStatus.AlreadyApplied ? "Déjà appliqué"
                           : it.Status == OutcomeStatus.Skipped ? "Ignoré" : "Échec";
                    sb.Append(st).Append(" : ").Append(t);
                    if (!string.IsNullOrWhiteSpace(it.Message)) sb.Append(" (").Append(it.Message.Trim()).Append(')');
                    sb.AppendLine();
                }
                if (r.Retablies.Count > 0) sb.AppendLine().AppendLine("Rétablies automatiquement : " + string.Join(", ", r.Retablies));
            }
            if (r.Avertissements.Count > 0)
            {
                sb.AppendLine().AppendLine("Avertissements :");
                foreach (var w in r.Avertissements) sb.AppendLine("- " + w);
            }
            if (r.RedemarrageRequis) sb.AppendLine().AppendLine("Un redémarrage est nécessaire pour terminer. Il n'est jamais lancé automatiquement.");
            return sb.ToString().TrimEnd();
        }
    }
}
