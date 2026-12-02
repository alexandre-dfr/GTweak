using System.Collections.Generic;
using GamingTweaker.Core;
using Xunit;

namespace GamingTweaker.Tests
{
    public class SimulationTests
    {
        private static CatalogItem It(string id, string menu, int ordre = 100, bool reversible = true, bool hkcu = false) => new CatalogItem
        {
            Id = id, Menu = menu, Titre = "Titre " + id, Ordre = ordre, Risque = RiskLevel.Sur, Reversible = reversible, Hkcu = hkcu,
        };

        [Fact]
        public void Action_suit_la_regle_du_pipeline()
        {
            Assert.Equal("déjà en place, ignorée", Simulation.Action(It("a", "Optimisation"), DetectState.Applied));
            Assert.Equal("à appliquer", Simulation.Action(It("a", "Optimisation"), DetectState.NotApplied));
            Assert.Equal("à appliquer (état actuel inconnu)", Simulation.Action(It("a", "Optimisation"), DetectState.Unknown));
            Assert.Equal("exécutée (action ponctuelle)", Simulation.Action(It("n", "Nettoyage", reversible: false), DetectState.Applied));
        }

        [Fact]
        public void Les_options_sont_listees_dans_l_ordre_d_execution_avec_leur_etat()
        {
            var cat = new List<CatalogItem> { It("cln.x", "Nettoyage", reversible: false), It("opt.b", "Optimisation", 20), It("opt.a", "Optimisation", 10), It("upd.x", "Mises à jour", reversible: false), It("hors", "Optimisation") };
            var sel = new Selection { OptionIds = new HashSet<string> { "cln.x", "opt.a", "opt.b", "upd.x" } };
            var etats = new Dictionary<string, DetectState> { { "opt.a", DetectState.Applied }, { "opt.b", DetectState.NotApplied } };
            var t = Simulation.Decrire(cat, sel, etats, new[] { "Option inconnue ignorée : zz" }, true);
            int upd = t.IndexOf("upd.x"), a = t.IndexOf("opt.a"), b = t.IndexOf("opt.b"), c = t.IndexOf("cln.x");
            Assert.True(upd < a && a < b && b < c, t);
            Assert.DoesNotContain("hors", t);
            Assert.Contains("Titre opt.a (opt.a, Sûr) : déjà en place, ignorée", t);
            Assert.Contains("3 option(s) seraient exécutées sur 4.", t);
            Assert.Contains("Un point de restauration serait créé avant.", t);
            Assert.Contains("Option inconnue ignorée : zz", t);
            Assert.StartsWith("Simulation (--dry-run) : rien n'est modifié.", t);
        }

        [Fact]
        public void Les_options_hkcu_sont_ignorees_sous_un_autre_compte_et_les_listes_affichees()
        {
            var o = It("opt.services", "Optimisation", hkcu: true); o.Liste = "services";
            var sel = new Selection { OptionIds = new HashSet<string> { "opt.services" }, Listes = new Dictionary<string, List<string>> { { "services", new List<string> { "Fax", "XblGameSave" } } } };
            var t = Simulation.Decrire(new[] { o }, sel, null, null, false);
            Assert.Contains("ignorée (exécution sous un autre compte", t);
            Assert.Contains("éléments : Fax, XblGameSave", t);
            Assert.Contains("0 option(s) seraient exécutées sur 1.", t);
        }

        [Fact]
        public void Profil_sans_option_applicable()
        {
            Assert.Contains("Aucune option de ce profil", Simulation.Decrire(new CatalogItem[0], new Selection(), null, null, true));
        }
    }
}
