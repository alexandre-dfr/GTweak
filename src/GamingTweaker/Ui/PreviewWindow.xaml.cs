using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using Microsoft.Win32;

namespace GamingTweaker.Ui
{
    public partial class PreviewWindow : Window
    {
        private readonly MainViewModel vm;
        public PreviewWindow(MainViewModel vm)
        {
            InitializeComponent();
            var rows = vm.BuildPreview();
            // Regroupement par menu (Mises à jour, Télémétrie, …), dans l'ordre des menus.
            var vue = System.Windows.Data.CollectionViewSource.GetDefaultView(rows);
            vue.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription("Menu"));
            Lignes.ItemsSource = vue;
            Titre.Text = "Aperçu";
            Synthese.Text = MainViewModel.ResumeApercu(rows);
            Sous.Text = rows.Count + (rows.Count > 1 ? " options sélectionnées. " : " option sélectionnée. ") + Sous.Text;
            var dejaEnPlace = rows.Count(r => r.DejaEnPlace);
            if (dejaEnPlace > 0)
                Sous.Text += " " + (dejaEnPlace == rows.Count ? (rows.Count > 1 ? "Toutes sont" : "Elle est") + " déjà en place : rien ne sera modifié."
                    : dejaEnPlace + (dejaEnPlace > 1 ? " sont" : " est") + " déjà en place et ne " + (dejaEnPlace > 1 ? "seront" : "sera") + " pas réexécutée" + (dejaEnPlace > 1 ? "s." : "."));
            if (rows.Any(r => r.Reversibilite == "définitif"))
                Sous.Text += " Les options marquées « définitif » ne pourront pas être annulées.";
            this.vm = vm;
            Script.Text = "Génération du script…";
            Exporter.IsEnabled = false;
            Loaded += async (s, e) => { await ScriptAsync(); await EstimerAsync(rows); };
        }

        private string script;

        // Le script est construit hors du thread de l'interface : la fenêtre s'ouvre tout de suite, même si winget doit encore être résolu.
        private async System.Threading.Tasks.Task ScriptAsync()
        {
            try
            {
                script = await vm.BuildPreviewScriptAsync();
                Script.Text = script;
                Exporter.IsEnabled = true;
            }
            catch (Exception ex) { Script.Text = "Le script n'a pas pu être généré : " + ex.Message; Lancer.IsEnabled = false; }
        }

        // Les estimations (scripts en lecture seule) tournent après l'ouverture : la fenêtre reste utilisable, les tailles apparaissent toutes ensemble à la fin des estimations.
        private async System.Threading.Tasks.Task EstimerAsync(System.Collections.Generic.IReadOnlyList<PreviewRow> rows)
        {
            try
            {
                if (!rows.Any()) return;
                Total.Text = "Estimation des tailles…";
                Total.Text = await vm.EstimerAsync(rows);
            }
            catch (Exception) { Total.Text = ""; }
        }

        private void Exporter_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog { Title = "Exporter le script", Filter = "Script PowerShell (*.ps1)|*.ps1", FileName = "GamingTweaker.ps1", DefaultExt = ".ps1" };
            if (dlg.ShowDialog(this) != true) return;
            try { File.WriteAllText(dlg.FileName, MainViewModel.EnTeteExport(script), new UTF8Encoding(true)); }
            catch (Exception ex) { MessageBox.Show(this, "Écriture impossible : " + ex.Message, "Exporter", MessageBoxButton.OK, MessageBoxImage.Warning); }
        }

        private void Lancer_Click(object sender, RoutedEventArgs e) { DialogResult = true; }
    }
}
