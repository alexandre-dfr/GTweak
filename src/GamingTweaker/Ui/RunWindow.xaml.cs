using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using GamingTweaker.Core;

namespace GamingTweaker.Ui
{
    public partial class RunWindow : Window
    {
        private readonly MainViewModel vm;
        private readonly CancellationTokenSource cts = new CancellationTokenSource();
        private readonly SuiviExecution suivi = new SuiviExecution();
        private readonly DateTime debut = DateTime.UtcNow;
        private readonly System.Windows.Threading.DispatcherTimer chrono;
        private bool termine;
        private string sessionDir;

        /// <summary>Bilan de l'exécution (null tant qu'elle n'est pas terminée) : lu par la fenêtre principale à la fermeture.</summary>
        public SessionReport Rapport { get; private set; }

        public RunWindow(MainViewModel vm)
        {
            this.vm = vm;
            InitializeComponent();
            // Temps écoulé, rafraîchi chaque seconde : une installation ou Windows Update peut durer de longues minutes sans nouvelle ligne.
            chrono = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            chrono.Tick += (s, e) => MajDuree();
            Loaded += async (s, e) => { chrono.Start(); MajDuree(); await DemarrerAsync(); };
            Closed += (s, e) => chrono.Stop();
            Closing += (s, e) =>
            {
                if (termine) return; // exécution finie : fermeture normale
                e.Cancel = true; // pas de fermeture en plein milieu : on demande l'arrêt proprement
                Annuler_Click(null, null);
            };
        }

        private async System.Threading.Tasks.Task DemarrerAsync()
        {
            var log = new Progress<string>(l =>
            {
                if (!termine && suivi.Lire(l)) MajProgression();
                var txt = vm.FormaterLigne(l);
                if (txt == null) return;
                Journal.AppendText(txt + "\r\n"); Journal.ScrollToEnd();
            });
            SessionReport rapport;
            try { rapport = await vm.LancerAsync(log, cts.Token); }
            catch (Exception ex)
            {
                rapport = new SessionReport { ExitCode = 2 };
                rapport.Avertissements.Add("L'exécution s'est arrêtée sur une erreur : " + ex.Message);
            }
            termine = true;
            Rapport = rapport;
            chrono.Stop();
            Barre.IsIndeterminate = false; Barre.Value = Barre.Maximum;
            Etat.Text = ResumeExecution.Titre(rapport);
            EnCours.Text = "";
            Duree.Text = "Durée : " + RunPipeline.DureeTexte(DateTime.UtcNow - debut);
            if (rapport.RedemarrageRequis) Redemarrer.Visibility = Visibility.Visible;
            // Les lignes du journal déjà postées sur ce thread passent avant ce code : le rapport vient après le journal.
            Journal.AppendText((Journal.Text.Length > 0 ? "\r\n---\r\n" : "") + MainViewModel.RapportTexte(rapport, vm.Catalogue));
            Journal.ScrollToEnd();
            // Résumé lisible à la place du journal brut (toujours accessible par « Journal détaillé »).
            LignesResume.ItemsSource = ResumeExecution.Construire(rapport, vm.Catalogue);
            AfficherResume(true);
            BasculerJournal.Visibility = Visibility.Visible;
            Annuler.Visibility = Visibility.Collapsed;
            Fermer.Visibility = Visibility.Visible;
            if (rapport.SessionDir != null) { sessionDir = rapport.SessionDir; Dossier.Visibility = Visibility.Visible; }
        }

        /// <summary>Barre et textes d'après les options prévues et terminées.</summary>
        private void MajProgression()
        {
            if (suivi.Total > 0)
            {
                Barre.IsIndeterminate = false;
                Barre.Value = suivi.Proportion;
            }
            if (!cts.IsCancellationRequested) Etat.Text = "Exécution en cours · " + suivi.TexteEtape();
            EnCours.Text = suivi.TexteEnCours(vm.TitreOption);
        }

        private void MajDuree()
        {
            if (!termine) Duree.Text = "Temps écoulé : " + RunPipeline.DureeTexte(DateTime.UtcNow - debut);
        }

        /// <summary>Redémarrage demandé par l'utilisateur, après confirmation (jamais automatique).</summary>
        private void Redemarrer_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(this, "Le PC va redémarrer maintenant pour terminer l'application des réglages.\r\n\r\n"
                    + "Enregistrez d'abord votre travail dans les autres programmes ouverts.", "Redémarrer",
                    MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
            try { Core.SystemExe.Redemarrer(); }
            catch (Exception ex)
            {
                TraceAppli.Erreur("redémarrage demandé après l'exécution", ex);
                MessageBox.Show(this, "Le redémarrage n'a pas pu être lancé (" + ex.Message + "). Redémarrez depuis le menu Démarrer.",
                    "Redémarrer", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void Annuler_Click(object sender, RoutedEventArgs e)
        {
            if (termine) return;
            Etat.Text = "Arrêt en cours…"; Annuler.IsEnabled = false;
            cts.Cancel();
        }

        private void Fermer_Click(object sender, RoutedEventArgs e) { Close(); }

        private void AfficherResume(bool resume)
        {
            Resume.Visibility = resume ? Visibility.Visible : Visibility.Collapsed;
            Journal.Visibility = resume ? Visibility.Collapsed : Visibility.Visible;
            BasculerJournal.Content = resume ? "Journal détaillé" : "Résumé";
        }

        private void BasculerJournal_Click(object sender, RoutedEventArgs e) { AfficherResume(Resume.Visibility != Visibility.Visible); }

        private void Dossier_Click(object sender, RoutedEventArgs e)
        {
            try { if (sessionDir != null && Directory.Exists(sessionDir)) Core.SystemExe.OuvrirAvecExplorateur(sessionDir); }
            catch (Exception ex) { GamingTweaker.Core.TraceAppli.Erreur("Ouverture du dossier de session", ex); }
        }
    }
}
