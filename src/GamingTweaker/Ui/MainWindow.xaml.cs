using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using GamingTweaker.Core;

namespace GamingTweaker.Ui
{
    public partial class MainWindow : Window
    {
        private readonly MainViewModel vm;

        public MainWindow(MainViewModel vm)
        {
            this.vm = vm;
            InitializeComponent();
            AdapterALEcran();
            DataContext = vm;
            PreviewKeyDown += Raccourcis;
            vm.OuvrirAssistant = OuvrirAssistant;
            MajIconeTheme();
            ThemeApplication.Change += MajIconeTheme;
            Closed += (s, e) => ThemeApplication.Change -= MajIconeTheme;
        }

        /// <summary>
        /// Taille de départ et taille minimale ramenées à la zone de travail (écran moins la barre des tâches) : sur un portable
        /// 1366×768 à 125 %, elle ne fait qu'environ 1093×576 unités WPF, moins que le minimum de 1000×640 du XAML.
        /// </summary>
        private void AdapterALEcran()
        {
            var t = TailleFenetre.Adapter(Width, Height, MinWidth, MinHeight, SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height);
            MinWidth = t.MinLargeur; MinHeight = t.MinHauteur; Width = t.Largeur; Height = t.Hauteur;
        }

        /// <summary>Icône du bouton de thème : soleil en clair, lune en sombre (thème réellement affiché, même en « Comme Windows »).</summary>
        private void MajIconeTheme()
        {
            var sombre = ThemeApplication.Sombre;
            IconeTheme.Text = sombre ? "\uE708" : "\uE706";
            var c = ThemeApplication.Choix;
            BoutonTheme.ToolTip = "Thème " + (sombre ? "sombre" : "clair") + (c == ChoixTheme.Systeme ? " (comme Windows)" : "")
                                + " : cliquer pour passer au thème " + (sombre ? "clair" : "sombre");
        }

        /// <summary>Bascule clair / sombre ; le choix « Comme Windows » se fait dans Paramètres.</summary>
        private void BoutonTheme_Click(object sender, RoutedEventArgs e)
        {
            ThemeApplication.Definir(ThemeApplication.Sombre ? ChoixTheme.Clair : ChoixTheme.Sombre);
        }

        /// <summary>Affiche ou masque le compteur ; ses réglages sont dans le menu Paramètres.</summary>
        private void BoutonCompteur_Click(object sender, RoutedEventArgs e)
        {
            if (vm.Compteur == null) return;
            vm.Compteur.Basculer();
        }

        /// <summary>
        /// Ctrl+F : recherche ; Échap dans la recherche : l'efface ; Ctrl+Entrée : Aperçu (puis LANCER depuis l'aperçu) ;
        /// Ctrl+S : enregistrer la sélection en profil ; Ctrl+O : importer un profil. Rien n'est exécuté sans passer par l'aperçu.
        /// </summary>
        private void Raccourcis(object sender, System.Windows.Input.KeyEventArgs e)
        {
            var mods = System.Windows.Input.Keyboard.Modifiers;
            bool ctrl = mods == System.Windows.Input.ModifierKeys.Control;
            if (e.Key == System.Windows.Input.Key.F && (mods & System.Windows.Input.ModifierKeys.Control) != 0)
            {
                Recherche.Focus(); Recherche.SelectAll(); e.Handled = true;
            }
            else if (e.Key == System.Windows.Input.Key.Escape && Recherche.IsKeyboardFocusWithin && !string.IsNullOrEmpty(vm.Recherche))
            {
                vm.Recherche = ""; e.Handled = true;
            }
            else if (ctrl && e.Key == System.Windows.Input.Key.Enter)
            {
                e.Handled = true;
                if (vm.AUneSelection) ApercuPuisExecuter();
            }
            else if (ctrl && e.Key == System.Windows.Input.Key.S)
            {
                e.Handled = true;
                if (vm.AUneSelection) Sauver_Click(this, new RoutedEventArgs());
            }
            else if (ctrl && e.Key == System.Windows.Input.Key.O)
            {
                e.Handled = true;
                ImporterProfil_Click(this, new RoutedEventArgs());
            }
        }

        private void FermerMessage_Click(object sender, RoutedEventArgs e) { vm.Message = ""; }

        /// <summary>Dialogue de confirmation d'une option Risqué.</summary>
        public static bool ConfirmerRisque(Window owner, OptionViewModel o)
        {
            return MessageBox.Show(owner, o.TexteConfirmation, "Option risquée", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
        }

        private void Sauver_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new TexteWindow("Enregistrer le profil", "Nom du profil", vm.NomPourEnregistrer) { Owner = this };
            if (dlg.ShowDialog() != true) return;
            var err = vm.SauverProfil(dlg.Valeur);
            if (err != null) MessageBox.Show(this, err, "Profil", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        // « Aperçu » et « LANCER » ouvrent le même aperçu ; son bouton LANCER démarre l'exécution.
        private void Apercu_Click(object sender, RoutedEventArgs e) { ApercuPuisExecuter(); }
        private void Lancer_Click(object sender, RoutedEventArgs e) { ApercuPuisExecuter(); }

        private void ApercuPuisExecuter() { if (OuvrirApercu()) Executer(); }

        /// <summary>Assistant après installation : ses réponses cochent les options ; « Voir l'aperçu » enchaîne sur l'aperçu puis LANCER.</summary>
        private void OuvrirAssistant()
        {
            if (new AssistantWindow(vm) { Owner = this }.ShowDialog() == true) ApercuPuisExecuter();
        }

        /// <summary>La liste d'éléments défile seule tant qu'elle peut ; au bout, la molette fait défiler la page.</summary>
        private void ListeScroll_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            var sv = (System.Windows.Controls.ScrollViewer)sender;
            var versHaut = e.Delta > 0;
            if ((versHaut && sv.VerticalOffset <= 0) || (!versHaut && sv.VerticalOffset >= sv.ScrollableHeight))
            {
                e.Handled = true;
                var parent = sv.Parent as UIElement;
                if (parent != null)
                    parent.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = sender });
            }
        }

        private void Recharger_Click(object sender, RoutedEventArgs e) { vm.RechargerProfil(); }

        // ---------- Partage de profil (fichier .json) ----------

        private const string FiltreProfil = "Profil GamingTweaker (*.json)|*.json";

        private void BoutonProfil_Click(object sender, RoutedEventArgs e)
        {
            MenuProfil.PlacementTarget = BoutonProfil;
            // Le menu contextuel n'hérite pas du DataContext de la fenêtre quand il est ouvert par un clic gauche.
            MenuProfil.DataContext = vm;
            MenuProfil.IsOpen = true;
        }

        private void ExporterProfil_Click(object sender, RoutedEventArgs e)
        {
            var nom = MainViewModel.NettoyerNom(vm.NomPourEnregistrer);
            var d = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Exporter la sélection", Filter = FiltreProfil, DefaultExt = ".json", AddExtension = true, OverwritePrompt = true,
                FileName = nom.Length > 0 ? nom : "Mon profil",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            };
            if (d.ShowDialog(this) != true) return;
            var err = vm.ExporterProfil(d.FileName);
            if (err != null) MessageBox.Show(this, err, "Exporter un profil", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void ImporterProfil_Click(object sender, RoutedEventArgs e)
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Importer un profil", Filter = FiltreProfil, CheckFileExists = true };
            if (d.ShowDialog(this) != true) return;
            var err = vm.ImporterProfil(d.FileName, nom => MessageBox.Show(this,
                "Un profil « " + nom + " » existe déjà. Le remplacer par le profil importé ?", "Importer un profil",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes,
                texte => MessageBox.Show(this, texte, "Importer un profil", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) == MessageBoxResult.Yes);
            if (err != null) MessageBox.Show(this, err, "Importer un profil", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        // ---------- Nouvelle version ----------

        private void VoirNouvelleVersion_Click(object sender, RoutedEventArgs e)
        {
            var url = vm.NouvelleVersion == null ? null : vm.NouvelleVersion.Url;
            if (!Core.SystemExe.UrlAcceptee(url)) return;
            try { Core.SystemExe.OuvrirUrl(url); }
            catch (Exception ex) { vm.Message = "Impossible d'ouvrir le navigateur (" + ex.Message + "). Adresse : " + url; }
        }

        private void MasquerNouvelleVersion_Click(object sender, RoutedEventArgs e) { vm.NouvelleVersionMasquee = true; }

        /// <summary>Mise à jour intégrée : téléchargement, vérification SHA-256, remplacement de l'exe, redémarrage. Sans exe vérifiable : page de la version.</summary>
        private async void MettreAJour_Click(object sender, RoutedEventArgs e)
        {
            // Gestionnaire « async void » : aucune exception ne doit en sortir (elle irait jusqu'au gestionnaire global).
            try { await MettreAJourAsync(sender, e); }
            catch (Exception ex)
            {
                TraceAppli.Erreur("mise à jour intégrée (fin)", ex);
                vm.MiseAJourEnCours = false;
                vm.Message = "Mise à jour interrompue : " + ex.Message;
            }
        }

        private async Task MettreAJourAsync(object sender, RoutedEventArgs e)
        {
            var v = vm.NouvelleVersion;
            if (v == null || vm.MiseAJourEnCours) return;
            if (!v.PeutInstaller) { VoirNouvelleVersion_Click(sender, e); return; }
            if (MessageBox.Show(this, "GamingTweaker va télécharger la version " + v.Version + ", vérifier sa signature, la mettre à la place de celle-ci puis redémarrer."
                    + "\r\n\r\nVos réglages, profils et l'historique sont conservés.", "Mettre à jour", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.OK) != MessageBoxResult.OK) return;
            string exe = null;
            vm.AvancementMiseAJour = "";
            vm.MiseAJourEnCours = true;
            MiseAJourPrete prete;
            try
            {
                using (var p = Process.GetCurrentProcess()) exe = p.MainModule.FileName;
                // Progress<T> est créé sur le thread de l'interface : chaque avancement y est rapporté.
                var progression = new Progress<Avancement>(a => vm.AvancementMiseAJour = MiseAJour.DecrireAvancement(a));
                prete = await MiseAJour.InstallerAsync(v, exe, progression: progression);
            }
            catch (Exception ex)
            {
                vm.MiseAJourEnCours = false;
                vm.AvancementMiseAJour = "";
                TraceAppli.Erreur("mise à jour intégrée", ex);
                vm.Message = "Mise à jour impossible : " + ex.Message + " La version actuelle reste en place ; « Nouveautés » ouvre la page de téléchargement.";
                return;
            }
            // Le nouvel exe reste verrouillé (ni écriture ni renommage) jusqu'à ce qu'il soit lancé.
            using (prete)
            {
                try { MiseAJour.Relancer(exe); }
                catch (Exception ex)
                {
                    TraceAppli.Erreur("relance après mise à jour", ex);
                    MessageBox.Show(this, "La version " + v.Version + " est installée, mais n'a pas pu être relancée (" + ex.Message + "). Rouvrez GamingTweaker.",
                        "Mettre à jour", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            if (vm.Quitter != null) vm.Quitter(); else Application.Current.Shutdown(0);
        }

        private void Planifier_Click(object sender, RoutedEventArgs e)
        {
            if (vm.Routine == null) return;
            new PlanifierWindow(vm.Routine, vm.ProfilSelectionne) { Owner = this }.ShowDialog();
        }

        private async void ToutRestaurer_Click(object sender, RoutedEventArgs e)
        {
            var ok = MessageBox.Show(this,
                "Toutes les options appliquées par GamingTweaker, dans tous les menus, vont être annulées : par le journal de leurs exécutions, sinon par un retour aux valeurs par défaut de Windows. "
                + "Les nettoyages (définitifs) et les mises à jour installées ne sont pas concernés.\r\n\r\nContinuer ?",
                "Tout restaurer", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (ok != MessageBoxResult.Yes) return;
            try { await vm.ToutRestaurerAsync(); }
            catch (Exception ex) { TraceAppli.Erreur("tout restaurer", ex); vm.Message = "Tout restaurer a échoué : " + ex.Message; }
        }

        /// <summary>Ouvre la page officielle proposée par un fournisseur de liste (https uniquement).</summary>
        private void OuvrirLien_Click(object sender, RoutedEventArgs e)
        {
            var url = (sender as System.Windows.Controls.Button)?.Tag as string;
            if (!Core.SystemExe.UrlAcceptee(url)) return;
            try { Core.SystemExe.OuvrirUrl(url); }
            catch (Exception ex) { vm.Message = "Impossible d'ouvrir le navigateur (" + ex.Message + "). Adresse : " + url; }
        }

        private bool OuvrirApercu()
        {
            if (vm.SelectedCount == 0) return false;
            return new PreviewWindow(vm) { Owner = this }.ShowDialog() == true;
        }

        private void Executer()
        {
            vm.ConfirmSansPointDeRestauration = msg => (bool)Dispatcher.Invoke(new Func<bool>(() =>
                MessageBox.Show(this, msg + "\r\n\r\nContinuer sans point de restauration ?", "Point de restauration", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes));
            var fenetre = new RunWindow(vm) { Owner = this };
            fenetre.ShowDialog();
            vm.ApresExecution(fenetre.Rapport);
            var _ = vm.DetectAsync();
        }

        /// <summary>Contrôles de démarrage (appelés par l'application, pas par les tests).</summary>
        public const string BandeauPortable = "PC portable détecté : les options d'alimentation (plans Performances, ASPM, veille des périphériques, veille prolongée) augmentent la consommation sur batterie. Appliquez-les branché sur secteur, ou laissez-les décochées.";

        /// <summary>Bandeau initial : scripts bloqués par une stratégie de groupe, machine gérée par une organisation, puis portable (plusieurs peuvent s'afficher).</summary>
        public static string BandeauDemarrage(MachineFacts facts)
        {
            if (facts == null) return "";
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(facts.BlocageScripts)) parts.Add(StrategiePowerShell.Bandeau(facts.BlocageScripts));
            if (facts.EstGeree) parts.Add(MachineGeree.Bandeau(facts.Gestion));
            if (facts.EstPortable) parts.Add(BandeauPortable);
            return string.Join(" ", parts);
        }

        public void LancerControlesDemarrage(DataPaths paths, MachineFacts facts = null)
        {
            vm.Bandeau = BandeauDemarrage(facts);
            Task.Run(() => ElevationCheck.SameUserAsDesktop()).ContinueWith(t =>
            {
                if (t.Status == TaskStatus.RanToCompletion && !t.Result)
                    vm.Bandeau = ("Les options du profil utilisateur seront ignorées : l'application est exécutée sous un autre compte administrateur. " + vm.Bandeau).Trim();
            }, TaskScheduler.FromCurrentSynchronizationContext());

            MiseAJour.VerifierAsync().ContinueWith(t =>
            {
                if (t.Status == TaskStatus.RanToCompletion && t.Result != null) vm.NouvelleVersion = t.Result;
            }, TaskScheduler.FromCurrentSynchronizationContext());

            // Routine planifiée en échec depuis la dernière ouverture : signalée une fois dans le bandeau de l'accueil.
            RoutineEnEchec routine = null;
            try { routine = RunPipeline.DerniereRoutineEnEchec(paths.MachineDir); } catch (Exception exc) { TraceAppli.Erreur("recherche d'une routine en échec", exc); }
            if (routine != null)
            {
                vm.Bandeau = (RunPipeline.TexteRoutineEnEchec(routine) + " " + vm.Bandeau).Trim();
                RunPipeline.MarquerRoutineSignalee(paths.MachineDir, routine.SessionDir);
            }

            SessionInterrompue s = null;
            try { s = RunPipeline.FindInterrupted(paths.MachineDir); } catch (Exception exc) { TraceAppli.Erreur("recherche d'une session interrompue", exc); }
            if (s != null)
                MessageBox.Show(this, "Une session précédente (" + s.Debut.ToString("dd/MM/yyyy HH:mm") + ") s'est arrêtée avant la fin. "
                    + "Ses modifications restent annulables depuis l'historique.\r\n\r\nDossier : " + s.SessionDir,
                    "Session interrompue", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
