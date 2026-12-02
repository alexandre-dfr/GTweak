using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using GamingTweaker.Core;

namespace GamingTweaker.Ui
{
    /// <summary>Historique : « Créer un rapport pour le support » (journaux et dernières sessions dans un .zip anonymisé).</summary>
    public partial class HistoriqueViewModel
    {
        private ICommand creerRapportSupportCommand;
        private bool enSupport;

        /// <summary>Faits de la machine, repris dans le résumé du rapport de support.</summary>
        public MachineFacts Facts { get; set; }
        /// <summary>Choix du fichier (nom proposé → chemin choisi, null : abandon) ; remplaçable dans les tests.</summary>
        public Func<string, string> ChoisirDestinationSupport { get; set; }
        /// <summary>Après la création : montre le fichier dans l'explorateur et propose la page « signaler un problème ».</summary>
        public Action<string> ApresRapportSupport { get; set; }
        /// <summary>Sources par défaut ; remplaçable dans les tests.</summary>
        public Func<SourcesSupport> FournirSources { get; set; }

        public ICommand CreerRapportSupportCommand
        {
            get
            {
                return creerRapportSupportCommand ?? (creerRapportSupportCommand =
                    new RelayCommand(_ => { var t = CreerRapportSupportAsync(); }, _ => !enSupport));
            }
        }

        public async Task CreerRapportSupportAsync()
        {
            if (enSupport) return;
            var nom = PaquetSupport.NomFichier(DateTime.Now);
            var destination = ChoisirDestinationSupport == null
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), nom)
                : ChoisirDestinationSupport(nom);
            if (string.IsNullOrEmpty(destination)) return;
            enSupport = true;
            CommandManager.InvalidateRequerySuggested();
            try
            {
                var sources = (FournirSources ?? SourcesParDefaut)();
                var entrees = await Task.Run(() => PaquetSupport.Creer(destination, sources));
                Message = "Rapport pour le support créé (" + entrees.Count + " fichier(s)) : " + destination
                    + ". Joignez-le à votre demande d'aide ; rien n'est envoyé automatiquement.";
                TraceAppli.Ecrire("rapport pour le support créé : " + entrees.Count + " fichier(s)");
                var apres = ApresRapportSupport;
                if (apres != null) apres(destination);
            }
            catch (Exception ex)
            {
                TraceAppli.Erreur("rapport pour le support", ex);
                Message = "Rapport pour le support impossible : " + ex.Message;
            }
            finally
            {
                enSupport = false;
                CommandManager.InvalidateRequerySuggested();
            }
        }

        private SourcesSupport SourcesParDefaut()
        {
            return new SourcesSupport
            {
                ErreursLog = Path.Combine(RapportErreur.Dossier, RapportErreur.NomFichier),
                DemarrageLog = Path.Combine(RapportErreur.Dossier, RapportErreur.NomJournalDemarrage),
                AppLog = TraceAppli.Chemin,
                Sessions = Sessions.Select(s => s.Dossier).Where(d => !string.IsNullOrEmpty(d)).ToList(),
                Resume = PaquetSupport.ResumeMachine(Facts, VersionAppli.Texte, PaquetSupport.BuildWindows()),
                Anonymisation = PaquetSupport.AnonymisationParDefaut(),
            };
        }
    }
}
