using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GamingTweaker.Core;
using GamingTweaker.Ui;
using Newtonsoft.Json;
using Xunit;

namespace GamingTweaker.Tests
{
    /// <summary>
    /// Nettoyage et installation des mises à jour : actions ponctuelles, jamais « Déjà appliqué ».
    /// « Fait depuis le démarrage » seulement si elles ont réussi depuis le dernier démarrage du PC, sinon « À faire ».
    /// </summary>
    public class ActionsPonctuellesTests : IDisposable
    {
        private readonly string tmp = Path.Combine(Path.GetTempPath(), "gt-ponct-" + Guid.NewGuid().ToString("N"));
        private readonly Func<DateTime> demarrageOrigine = DerniersPassages.HeureDemarrage;
        private readonly DateTime demarrage = DateTime.Now.AddHours(-2);

        public ActionsPonctuellesTests() { DerniersPassages.HeureDemarrage = () => demarrage; }

        public void Dispose()
        {
            DerniersPassages.HeureDemarrage = demarrageOrigine;
            try { Directory.Delete(tmp, true); } catch { }
        }

        private string Machine { get { return Path.Combine(tmp, "M"); } }

        private static CatalogItem It(string id, string menu, bool reversible)
        {
            return new CatalogItem { Id = id, Menu = menu, Groupe = "G", Titre = "Titre " + id, Description = "Première phrase assez longue. Deuxième phrase.", Risque = RiskLevel.Sur, Reversible = reversible };
        }

        private MainViewModel Cree(IEnumerable<CatalogItem> items, Dictionary<string, DetectState> etats, string[] appliquees = null)
        {
            Directory.CreateDirectory(Machine);
            if (appliquees != null) File.WriteAllText(Path.Combine(Machine, MainViewModel.FichierDernieresApplications), JsonConvert.SerializeObject(appliquees));
            var paths = new DataPaths { ProfilsDir = Path.Combine(tmp, "Profils"), MachineDir = Machine, SessionsDir = Path.Combine(Machine, "Sessions"), QuarantineDir = Path.Combine(tmp, "Q") };
            return new MainViewModel(items.ToList(), new MachineFacts { WindowsMajor = "11", Edition = "Pro" }, paths,
                its => Task.FromResult(new Dictionary<string, DetectState>(etats)), null, o => true);
        }

        private string Etat(MainViewModel vm, string id) { return vm.Options.Single(o => o.Id == id).Etat; }

        [Fact]
        public void Nettoyage_et_installation_des_mises_a_jour_sont_ponctuels()
        {
            Assert.True(It("cln.a", "Nettoyage", false).Ponctuel);
            Assert.True(It("cln.b", "Nettoyage", true).Ponctuel);
            Assert.True(It("upd.windows", "Mises à jour", false).Ponctuel);
            Assert.False(It("upd.pause", "Mises à jour", true).Ponctuel);   // réglage permanent de Windows Update
            Assert.False(It("opt.a", "Optimisation", false).Ponctuel);
        }

        [Fact]
        public async Task Lance_avant_le_demarrage_redevient_A_faire_et_garde_la_date()
        {
            DerniersPassages.Noter(Machine, new[] { "cln.avant" }, demarrage.AddDays(-2));
            DerniersPassages.Noter(Machine, new[] { "cln.apres" }, demarrage.AddMinutes(30));
            var vm = Cree(new[] { It("cln.avant", "Nettoyage", false), It("cln.apres", "Nettoyage", false), It("cln.jamais", "Nettoyage", false) },
                new Dictionary<string, DetectState> { { "cln.avant", DetectState.NotApplied }, { "cln.apres", DetectState.NotApplied }, { "cln.jamais", DetectState.NotApplied } });
            await vm.DetectAsync();
            Assert.Equal(OptionViewModel.EtatAFaire, Etat(vm, "cln.avant"));
            Assert.StartsWith("Dernier passage : ", vm.Options.Single(o => o.Id == "cln.avant").DernierPassage);
            Assert.Equal(OptionViewModel.EtatFaitDepuisDemarrage, Etat(vm, "cln.apres"));
            Assert.Equal(OptionViewModel.EtatAFaire, Etat(vm, "cln.jamais"));
            Assert.Equal("", vm.Options.Single(o => o.Id == "cln.jamais").DernierPassage);
        }

        [Fact]
        public async Task Detection_sans_rien_a_nettoyer_donne_Rien_a_faire_jamais_Deja_applique()
        {
            var vm = Cree(new[] { It("cln.windows-old", "Nettoyage", false), It("upd.windows", "Mises à jour", false) },
                new Dictionary<string, DetectState> { { "cln.windows-old", DetectState.Applied }, { "upd.windows", DetectState.Unknown } });
            await vm.DetectAsync();
            Assert.Equal(OptionViewModel.EtatRienAFaire, Etat(vm, "cln.windows-old"));
            Assert.Equal(OptionViewModel.EtatAFaire, Etat(vm, "upd.windows"));
        }

        [Fact]
        public async Task Les_actions_ponctuelles_ne_comptent_pas_comme_reglages_en_place()
        {
            DerniersPassages.Noter(Machine, new[] { "cln.a" }, DateTime.Now);
            var vm = Cree(new[] { It("cln.a", "Nettoyage", false), It("cln.b", "Nettoyage", false), It("opt.a", "Optimisation", true) },
                new Dictionary<string, DetectState> { { "cln.a", DetectState.NotApplied }, { "cln.b", DetectState.NotApplied }, { "opt.a", DetectState.Applied } });
            await vm.DetectAsync();
            Assert.Equal("1 réglage sur 1 déjà en place sur ce PC.", vm.SyntheseAccueil);
            var ligne = vm.EtatMenus.Single(l => l.Menu == "Nettoyage");
            Assert.True(ligne.Ponctuel);
            Assert.Equal("1 / 2 faite depuis le démarrage", ligne.Texte);
            vm.MenuCourant = "Nettoyage";
            Assert.Equal("1 / 2 faite depuis le démarrage", vm.AvancementMenu);
            Assert.Equal(0.5, vm.ProportionMenu, 3);
        }

        [Fact]
        public async Task Une_action_ponctuelle_n_est_jamais_signalee_comme_reglage_retabli()
        {
            var vm = Cree(new[] { It("cln.a", "Nettoyage", false), It("opt.a", "Optimisation", true) },
                new Dictionary<string, DetectState> { { "cln.a", DetectState.NotApplied }, { "opt.a", DetectState.NotApplied } },
                new[] { "cln.a", "opt.a" });
            await vm.DetectAsync();
            Assert.Equal(new[] { "opt.a" }, vm.Derives.Select(o => o.Id));
        }

        [Fact]
        public async Task Masquer_les_options_deja_appliquees_masque_aussi_le_nettoyage_deja_fait()
        {
            DerniersPassages.Noter(Machine, new[] { "cln.fait" }, DateTime.Now);
            var vm = Cree(new[] { It("cln.fait", "Nettoyage", false), It("cln.afaire", "Nettoyage", false) },
                new Dictionary<string, DetectState> { { "cln.fait", DetectState.NotApplied }, { "cln.afaire", DetectState.NotApplied } });
            vm.MenuCourant = "Nettoyage";
            await vm.DetectAsync();
            vm.MasquerAppliquees = true;
            Assert.Equal(new[] { "cln.afaire" }, vm.Visibles.Select(o => o.Id).ToArray());
        }

        [Fact]
        public void Le_fichier_des_passages_se_relit_et_resiste_a_un_fichier_corrompu()
        {
            var t = new DateTime(2026, 11, 27, 21, 10, 0, DateTimeKind.Local);
            DerniersPassages.Noter(Machine, new[] { "a" }, t);
            DerniersPassages.Noter(Machine, new[] { "b" }, t.AddHours(1));
            var d = DerniersPassages.Lire(Machine);
            Assert.Equal(t, d["a"]); Assert.Equal(t.AddHours(1), d["b"]);
            File.WriteAllText(Path.Combine(Machine, DerniersPassages.Fichier), "{pas du json");
            Assert.Empty(DerniersPassages.Lire(Machine));
            Assert.Empty(DerniersPassages.Lire(Path.Combine(tmp, "absent")));
        }

        [Fact]
        public void La_date_est_lisible()
        {
            var maintenant = new DateTime(2026, 11, 29, 15, 0, 0);
            Assert.Equal("aujourd'hui à 09:05", DerniersPassages.Quand(new DateTime(2026, 11, 29, 9, 5, 0), maintenant));
            Assert.Equal("hier à 21:10", DerniersPassages.Quand(new DateTime(2026, 11, 28, 21, 10, 0), maintenant));
            Assert.Equal("le 27/11 à 08:00", DerniersPassages.Quand(new DateTime(2026, 11, 27, 8, 0, 0), maintenant));
            Assert.Equal("le 27/11/2025 à 08:00", DerniersPassages.Quand(new DateTime(2025, 11, 27, 8, 0, 0), maintenant));
        }

        [Fact]
        public void La_description_courte_garde_la_premiere_phrase()
        {
            Assert.Equal("Vide les dossiers temporaires du système.", OptionViewModel.PremierePhrase("Vide les dossiers temporaires du système. Les fichiers ouverts sont ignorés."));
            Assert.Equal("Courte. Suite", OptionViewModel.PremierePhrase("Courte. Suite"));   // phrase trop courte : pas de coupe
            Assert.Equal("Fichiers .pf de C:\\Windows\\Prefetch vidés.", OptionViewModel.PremierePhrase("Fichiers .pf de C:\\Windows\\Prefetch vidés."));
            Assert.Equal("", OptionViewModel.PremierePhrase(null));
            var o = new OptionViewModel(It("cln.a", "Nettoyage", false), null);
            Assert.True(o.ADetails);
            Assert.Equal("Première phrase assez longue.", o.DescriptionAffichee);
            o.BasculerDetailsCommand.Execute(null);
            Assert.Equal("Première phrase assez longue. Deuxième phrase.", o.DescriptionAffichee);
            Assert.Equal("Moins de détails", o.TexteDetails);
        }
    }
}
