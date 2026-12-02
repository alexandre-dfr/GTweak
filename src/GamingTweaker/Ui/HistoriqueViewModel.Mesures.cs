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
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace GamingTweaker.Ui
{
    /// <summary>Historique : relevés système avant / après et mesures en jeu (FPS).</summary>
    public partial class HistoriqueViewModel
    {
        // ---------- Mesures ----------

        public async Task ReleverAsync()
        {
            if (enReleve) return;
            EnReleve = true; Progression = 0;
            Message = "Relevé en cours (" + DureeReleveTexte + ") : ne lancez rien d'autre pour une mesure représentative.";
            try
            {
                var p = new Progress<double>(v => Progression = v);
                var s = await prendre(DureeReleve, p, CancellationToken.None);
                Mesures.Save(s, paths.MachineDir);
                Message = "Relevé enregistré." + (string.IsNullOrEmpty(s.Note) ? "" : " " + s.Note);
                Charger();
            }
            catch (Exception ex) { Message = "Relevé impossible : " + ex.Message; }
            finally { EnReleve = false; }
        }

        public void Comparer()
        {
            var deux = Releves.Where(r => r.IsChecked).Select(r => r.Mesure).OrderBy(m => m.Date, StringComparer.Ordinal).ToList();
            if (deux.Count != 2) { Comparaison = "Cochez exactement deux relevés."; return; }
            Comparaison = FormaterComparaison(deux[0], deux[1]);
        }

        public static string FormaterComparaison(MesureSnapshot a, MesureSnapshot b)
        {
            var d = Mesures.Compare(a, b);
            Func<double?, string> ec = v => v.HasValue ? (v.Value > 0 ? "+" : "") + v.Value.ToString("0.00", CultureInfo.CurrentCulture) + " point(s)" : "n/d";
            int mieux = 0, moins = 0;
            // Verdict d'une ligne : « moinsEstMieux » vrai si une baisse est un progrès ; en dessous du seuil, stable.
            Func<double?, double, bool, string> verdict = (delta, seuil, moinsEstMieux) =>
            {
                if (!delta.HasValue || Math.Abs(delta.Value) < seuil) return "stable";
                bool progres = moinsEstMieux ? delta.Value < 0 : delta.Value > 0;
                if (progres) mieux++; else moins++;
                return progres ? "mieux" : "moins bien";
            };
            var sb = new StringBuilder();
            sb.AppendLine("Du relevé du " + a.Date + " à celui du " + b.Date + " :");
            sb.AppendLine("Temps DPC : " + ReleveLigne.Pct(a.DpcTime) + " → " + ReleveLigne.Pct(b.DpcTime) + " (" + ec(d.DpcTime) + ") : " + verdict(d.DpcTime, 0.05, true));
            sb.AppendLine("Temps d'interruptions : " + ReleveLigne.Pct(a.InterruptTime) + " → " + ReleveLigne.Pct(b.InterruptTime) + " (" + ec(d.InterruptTime) + ") : " + verdict(d.InterruptTime, 0.05, true));
            if (a.Cpu.HasValue || b.Cpu.HasValue)
                sb.AppendLine("Processeur au repos : " + ReleveLigne.Pct(a.Cpu) + " → " + ReleveLigne.Pct(b.Cpu) + " (" + ec(d.Cpu) + ") : " + verdict(d.Cpu, 0.5, true));
            sb.AppendLine("Services en cours : " + a.Services + " → " + b.Services + " (" + Signe(d.Services) + ") : " + verdict(d.Services, 1, true));
            sb.AppendLine("Processus : " + a.Processus + " → " + b.Processus + " (" + Signe(d.Processus) + ") : " + verdict(d.Processus, 3, true));
            if (a.Demarrage.HasValue || b.Demarrage.HasValue)
                sb.AppendLine("Programmes au démarrage : " + (a.Demarrage.HasValue ? a.Demarrage.ToString() : "n/d") + " → " + (b.Demarrage.HasValue ? b.Demarrage.ToString() : "n/d") + " : " + verdict(d.Demarrage, 1, true));
            sb.AppendLine("Mémoire disponible : " + a.RamDisponibleMo + " Mo → " + b.RamDisponibleMo + " Mo (" + Signe(d.RamDisponibleMo) + " Mo) : " + verdict(d.RamDisponibleMo, 200, false));
            sb.Append("Bilan : " + mieux + " mesure(s) en progrès, " + moins + " en recul. Relevés à faire dans les mêmes conditions (même programmes ouverts, PC au repos).");
            return sb.ToString();
        }

        /// <summary>« Avant / après » : les deux relevés cochés s'il y en a exactement deux, sinon les deux plus récents.</summary>
        public void AvantApres()
        {
            if (Releves.Count(r => r.IsChecked) == 2) Comparer();
            else ComparerDerniers();
        }

        /// <summary>Compare les deux relevés les plus récents (avant / après une optimisation), sans avoir à les cocher.</summary>
        public void ComparerDerniers()
        {
            var deux = Releves.Select(r => r.Mesure).OrderByDescending(m => m.Date, StringComparer.Ordinal).Take(2).OrderBy(m => m.Date, StringComparer.Ordinal).ToList();
            if (deux.Count < 2) { Comparaison = "Faites un relevé avant d'optimiser, puis un autre après : la comparaison montre ce qui a changé."; return; }
            Comparaison = FormaterComparaison(deux[0], deux[1]);
        }

        // ---------- Mesures en jeu (FPS avant / après) ----------

        /// <summary>Source du compteur en jeu, partagée avec la surimpression ; null : mesure en jeu indisponible.</summary>
        public ISourceCompteur SourceJeu { get; set; }
        /// <summary>Enregistrement d'une partie ; remplaçable dans les tests.</summary>
        public Func<ISourceCompteur, TimeSpan, TimeSpan, IProgress<int>, CancellationToken, Task<MesureJeu>> EnregistrerPartie { get; set; } = MesuresJeu.EnregistrerAsync;
        public TimeSpan AttentePartie { get; set; } = MesuresJeu.Attente;
        public TimeSpan DureePartie { get; set; } = MesuresJeu.Duree;

        public ObservableCollection<MesureJeu> Parties { get; } = new ObservableCollection<MesureJeu>();
        public ICommand MesurerPartieCommand { get; private set; }
        public ICommand AnnulerPartieCommand { get; private set; }
        public ICommand ComparerPartiesCommand { get; private set; }

        private bool enPartie;
        private CancellationTokenSource annulationPartie;
        public bool EnPartie { get { return enPartie; } private set { if (Set(ref enPartie, value)) CommandManager.InvalidateRequerySuggested(); } }

        private string etatPartie = "";
        /// <summary>« Revenez dans le jeu : début dans 8 s », puis « Mesure en cours : 42 s ».</summary>
        public string EtatPartie { get { return etatPartie; } private set { Set(ref etatPartie, value ?? ""); } }

        public const string AidePartie =
            "Lancez votre jeu, cliquez sur « Mesurer une partie », puis revenez dans le jeu : la mesure commence 10 s plus tard et dure 60 s "
            + "(FPS et 1 % bas de la fenêtre au premier plan, rien n'est injecté dans le jeu). Faites-en une avant d'optimiser et une après, "
            + "sur la même scène et avec les mêmes réglages graphiques, puis « Comparer les parties ».";
        public string TexteAidePartie { get { return AidePartie; } }

        public async Task MesurerPartieAsync()
        {
            if (enPartie || SourceJeu == null) return;
            EnPartie = true;
            var cts = new CancellationTokenSource();
            annulationPartie = cts;
            EtatPartie = "Revenez dans le jeu…";
            try
            {
                var p = new Progress<int>(s => EtatPartie = s < 0 ? "Revenez dans le jeu : la mesure commence dans " + (-s) + " s." : "Mesure en cours : encore " + s + " s.");
                var m = await EnregistrerPartie(SourceJeu, AttentePartie, DureePartie, p, cts.Token);
                MesuresJeu.Save(m, paths.MachineDir);
                Message = m.FpsMoyen.HasValue
                    ? "Partie mesurée : " + m.Libelle + "." + (string.IsNullOrEmpty(m.Note) ? "" : " Attention : " + m.Note + ".")
                    : "Aucune image mesurée : " + (m.Note ?? "le jeu n'était pas au premier plan") + ". Le jeu doit être en plein écran sans bordure ou en fenêtre.";
                Charger();
            }
            catch (OperationCanceledException) { Message = "Mesure de la partie annulée."; }
            catch (Exception ex) { Message = "Mesure de la partie impossible : " + ex.Message; }
            finally { EnPartie = false; EtatPartie = ""; annulationPartie = null; cts.Dispose(); }
        }

        /// <summary>Compare la partie la plus récente à la précédente du même jeu.</summary>
        public void ComparerParties()
        {
            var b = Parties.FirstOrDefault(m => m.FpsMoyen.HasValue);
            var a = b == null ? null : Parties.Where(m => m != b && m.FpsMoyen.HasValue && string.Equals(m.Jeu, b.Jeu, StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
            if (a == null) { Comparaison = "Mesurez deux parties du même jeu (une avant d'optimiser, une après) : la comparaison montre ce qui a changé."; return; }
            Comparaison = MesuresJeu.Comparer(a, b);
        }

        // ---------- Export de la comparaison ----------

        private ICommand exporterComparaisonCommand;
        /// <summary>Choix du fichier (nom proposé → chemin choisi, null : abandon) ; remplaçable dans les tests.</summary>
        public Func<string, string> ChoisirDestinationComparaison { get; set; }
        /// <summary>Après l'export : ouvre la page (navigateur par défaut).</summary>
        public Action<string> ApresExportComparaison { get; set; }

        public ICommand ExporterComparaisonCommand
        {
            get
            {
                return exporterComparaisonCommand ?? (exporterComparaisonCommand =
                    new RelayCommand(_ => ExporterComparaison(), _ => PeutExporterComparaison));
            }
        }

        /// <summary>Vrai quand la zone contient une vraie comparaison (pas un simple conseil « Faites un relevé… »).</summary>
        public bool PeutExporterComparaison { get { return Comparaison.IndexOf("Bilan :", StringComparison.Ordinal) >= 0; } }

        /// <summary>Enregistre la comparaison affichée en page HTML (sur le Bureau par défaut). Renvoie le chemin écrit, ou null.</summary>
        public string ExporterComparaison()
        {
            if (!PeutExporterComparaison) { Message = "Lancez d'abord une comparaison (« Avant / après » ou « Comparer les parties »)."; return null; }
            var maintenant = DateTime.Now;
            var nom = ExportComparaison.NomFichier(maintenant);
            var destination = ChoisirDestinationComparaison == null
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), nom)
                : ChoisirDestinationComparaison(nom);
            if (string.IsNullOrEmpty(destination)) return null;
            try
            {
                File.WriteAllText(destination, ExportComparaison.Html(Comparaison, VersionAppli.Texte, maintenant), new UTF8Encoding(false));
                Message = "Comparaison exportée : " + destination;
                var apres = ApresExportComparaison;
                if (apres != null) apres(destination);
                return destination;
            }
            catch (Exception ex)
            {
                TraceAppli.Erreur("export de la comparaison", ex);
                Message = "Export de la comparaison impossible : " + ex.Message;
                return null;
            }
        }

        private static string Signe(long v) { return (v > 0 ? "+" : "") + v.ToString(CultureInfo.CurrentCulture); }
    }
}
