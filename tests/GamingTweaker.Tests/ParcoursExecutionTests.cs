using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GamingTweaker.Core;
using GamingTweaker.Ui;
using Xunit;

namespace GamingTweaker.Tests
{
    /// <summary>Parcours d'une exécution : progression, aperçu des options déjà en place, suite donnée après « LANCER », redémarrage.</summary>
    public class ParcoursExecutionTests : IDisposable
    {
        private readonly string tmp = Path.Combine(Path.GetTempPath(), "gt-parcours-" + Guid.NewGuid().ToString("N"));

        public ParcoursExecutionTests() { Directory.CreateDirectory(tmp); }
        public void Dispose() { try { Directory.Delete(tmp, true); } catch { } }

        private static CatalogItem It(string id, string titre, bool reversible = true, bool ponctuel = false)
        {
            return new CatalogItem { Id = id, Menu = ponctuel ? "Nettoyage" : "Optimisation", Groupe = "G", Titre = titre, Description = "d", Risque = RiskLevel.Sur, Reversible = reversible };
        }

        private MainViewModel Cree(Dictionary<string, DetectState> etats = null)
        {
            var items = new List<CatalogItem> { It("opt.a", "Réglage A"), It("opt.b", "Réglage B"), It("opt.c", "Réglage C"), It("cln.temp", "Fichiers temporaires", false, true) };
            var paths = new DataPaths { ProfilsDir = Path.Combine(tmp, "Profils"), MachineDir = Path.Combine(tmp, "M"), SessionsDir = Path.Combine(tmp, "M", "Sessions"), QuarantineDir = Path.Combine(tmp, "Q") };
            return new MainViewModel(items, new MachineFacts { WindowsMajor = "11" }, paths,
                its => Task.FromResult(its.ToDictionary(i => i.Id, i => etats != null && etats.ContainsKey(i.Id) ? etats[i.Id] : DetectState.NotApplied)),
                null, o => true);
        }

        private static void Cocher(MainViewModel vm, params string[] ids) { foreach (var id in ids) vm.Options.Single(o => o.Id == id).IsChecked = true; }
        private static bool Coche(MainViewModel vm, string id) { return vm.Options.Single(o => o.Id == id).IsChecked; }

        // ---------- Progression ----------

        [Fact]
        public void La_progression_compte_les_options_prevues_et_terminees()
        {
            var s = new SuiviExecution();
            Assert.Equal("Préparation…", s.TexteEtape());
            Assert.True(s.Lire("##GT|plan|opt.a")); Assert.True(s.Lire("##GT|plan|opt.b"));
            Assert.False(s.Lire("Détection préalable de 2 option(s)..."));
            Assert.True(s.Lire("##GT|start|opt.a"));
            Assert.Equal("Option 1 sur 2", s.TexteEtape());
            Assert.Equal("En cours : Titre A", s.TexteEnCours(id => id == "opt.a" ? "Titre A" : null));
            Assert.True(s.Lire("##GT|fail|opt.a|accès refusé"));
            Assert.Equal(0.5, s.Proportion);
            Assert.Equal("", s.TexteEnCours(id => id));
            Assert.Equal("Option 2 sur 2", s.TexteEtape());
            s.Lire("##GT|start|opt.b"); s.Lire("##GT|ok|opt.b");
            Assert.Equal(1.0, s.Proportion);
            Assert.Equal("Fin de l'exécution…", s.TexteEtape());
        }

        [Fact]
        public void Une_relance_du_script_ne_compte_pas_deux_fois_les_options()
        {
            var s = new SuiviExecution();
            s.Lire("##GT|plan|opt.a"); s.Lire("##GT|plan|opt.b"); s.Lire("##GT|start|opt.a"); s.Lire("##GT|ok|opt.a");
            // Relance après un délai dépassé : le script réémet « plan » pour l'option restante.
            Assert.False(s.Lire("##GT|plan|opt.b"));
            Assert.Equal(2, s.Total); Assert.Equal(1, s.Terminees);
            Assert.False(s.Lire("##GT|ok|opt.a"));
            Assert.False(s.Lire("##GT|detect|opt.a|Applied"));
            Assert.False(s.Lire("##GT|"));
        }

        [Fact]
        public void Le_titre_d_une_option_inconnue_est_son_identifiant()
        {
            var vm = Cree();
            Assert.Equal("Réglage A", vm.TitreOption("opt.a"));
            Assert.Equal("opt.inconnue", vm.TitreOption("opt.inconnue"));
            Assert.Equal("En cours : Réglage B", vm.FormaterLigne("##GT|start|opt.b"));
        }

        // ---------- Aperçu ----------

        [Fact]
        public async Task L_apercu_signale_les_options_deja_en_place()
        {
            var vm = Cree(new Dictionary<string, DetectState> { { "opt.a", DetectState.Applied }, { "cln.temp", DetectState.Applied } });
            await vm.DetectAsync();
            Cocher(vm, "opt.a", "opt.b", "cln.temp");
            var rows = vm.BuildPreview();
            var a = rows.Single(r => r.Id == "opt.a");
            Assert.True(a.DejaEnPlace);
            Assert.EndsWith(MainViewModel.NoteDejaEnPlace, a.Titre);
            Assert.False(rows.Single(r => r.Id == "opt.b").DejaEnPlace);
            // Une action ponctuelle (nettoyage) est toujours exécutée : jamais « déjà en place ».
            Assert.False(rows.Single(r => r.Id == "cln.temp").DejaEnPlace);
        }

        // ---------- Après l'exécution ----------

        private static SessionReport Rapport(bool redemarrage, params ItemOutcome[] items)
        {
            var r = new SessionReport { SessionDir = @"C:\sessions\s1", RedemarrageRequis = redemarrage };
            r.Items.AddRange(items);
            return r;
        }

        [Fact]
        public void Apres_l_execution_le_reussi_est_decoche_et_les_echecs_restent_coches()
        {
            var vm = Cree();
            Cocher(vm, "opt.a", "opt.b", "opt.c", "cln.temp");
            vm.ApresExecution(Rapport(true,
                new ItemOutcome { Id = "opt.a", Status = OutcomeStatus.Ok },
                new ItemOutcome { Id = "opt.b", Status = OutcomeStatus.AlreadyApplied },
                new ItemOutcome { Id = "opt.c", Status = OutcomeStatus.Failed, Message = "accès refusé" },
                new ItemOutcome { Id = "cln.temp", Status = OutcomeStatus.Ok }));
            Assert.False(Coche(vm, "opt.a")); Assert.False(Coche(vm, "opt.b")); Assert.False(Coche(vm, "cln.temp"));
            Assert.True(Coche(vm, "opt.c"));
            Assert.Equal(1, vm.SelectedCount);
            Assert.Contains("3 options appliquées décochées", vm.Message);
            Assert.Contains("en échec", vm.Message);
            Assert.Contains("Redémarrez le PC", vm.Message);
        }

        [Fact]
        public void Une_execution_annulee_garde_les_options_non_executees()
        {
            var vm = Cree();
            Cocher(vm, "opt.a", "opt.b");
            vm.ApresExecution(Rapport(false,
                new ItemOutcome { Id = "opt.a", Status = OutcomeStatus.Ok },
                new ItemOutcome { Id = "opt.b", Status = OutcomeStatus.Skipped, Message = "annulé" }));
            Assert.False(Coche(vm, "opt.a")); Assert.True(Coche(vm, "opt.b"));
            Assert.Contains("non exécutées restent cochées", vm.Message);
            Assert.DoesNotContain("Redémarrez", vm.Message);
        }

        [Fact]
        public void Sans_session_la_selection_est_intacte()
        {
            var vm = Cree();
            Cocher(vm, "opt.a");
            vm.ApresExecution(new SessionReport { ExitCode = 2 });
            vm.ApresExecution(null);
            Assert.True(Coche(vm, "opt.a"));
        }

        // ---------- Redémarrage ----------

        [Fact]
        public void Le_redemarrage_passe_par_shutdown_de_System32_sans_delai()
        {
            Assert.Equal(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), SystemExe.Chemin("shutdown.exe"));
            Assert.Contains("/r", SystemExe.ArgumentsRedemarrage);
            Assert.Contains("/t 0", SystemExe.ArgumentsRedemarrage);
        }
    }
}
