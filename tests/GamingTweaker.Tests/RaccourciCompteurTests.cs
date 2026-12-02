using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GamingTweaker.Core;
using GamingTweaker.Ui;
using Xunit;

namespace GamingTweaker.Tests
{
    public class RaccourciCompteurTests : IDisposable
    {
        private readonly string tmp = Path.Combine(Path.GetTempPath(), "gt-racc-" + Guid.NewGuid().ToString("N"));
        public void Dispose() { try { Directory.Delete(tmp, true); } catch { } }

        private sealed class Source : ISourceCompteur
        {
            public bool TCpu, TGpu;
            public void Demarrer() { }
            public void Arreter() { }
            public void Choisir(bool cpu, bool gpu, bool ram) { }
            public void ChoisirTemperatures(bool cpu, bool gpu) { TCpu = cpu; TGpu = gpu; }
            public ReleveCompteur Lire() { return null; }
            public string Erreur { get { return null; } }
        }

        [Theory]
        [InlineData(2u | 4u, 0x7Au, null)]          // Ctrl+Maj+F11 (défaut)
        [InlineData(1u, 0x46u, null)]               // Alt+F
        [InlineData(4u, 0x46u, "Ctrl ou Alt")]      // Maj+F seul : gênerait le jeu
        [InlineData(0u, 0x7Au, "Ctrl ou Alt")]      // F11 seul
        [InlineData(2u, 0x7Bu, "F12")]              // F12 réservée
        [InlineData(2u, 0x11u, "en plus")]          // Ctrl seul
        [InlineData(2u, 0x5Bu, "Windows")]
        public void Combinaisons_acceptees_ou_refusees(uint mods, uint touche, string refus)
        {
            var r = CompteurConfig.RefusRaccourci(mods, touche);
            if (refus == null) Assert.Null(r); else Assert.Contains(refus, r);
        }

        [Fact]
        public void Texte_des_combinaisons()
        {
            Assert.Equal("Ctrl+Maj+F11", CompteurViewModel.TexteCombinaison(6, 0x7A));
            Assert.Equal("Ctrl+Alt+K", CompteurViewModel.TexteCombinaison(3, 0x4B));
            Assert.Equal("Alt+5", CompteurViewModel.TexteCombinaison(1, 0x35));
        }

        [Fact]
        public void Changer_le_raccourci_enregistre_et_previent_l_application()
        {
            var vm = new CompteurViewModel(tmp, new Source(), new CompteurConfig());
            int changements = 0; vm.RaccourciChange += () => changements++;
            Assert.NotNull(vm.DefinirRaccourci(4, 0x46));      // refusé : rien ne change
            Assert.Equal("Ctrl+Maj+F11", vm.Raccourci);
            Assert.Null(vm.DefinirRaccourci(3, 0x4B));
            Assert.Equal("Ctrl+Alt+K", vm.Raccourci);
            Assert.Equal(1, changements);
            vm.RaccourciDisponible = false;
            Assert.Contains("indisponible", vm.TexteRaccourci);
            vm.Enregistrer();
            var c = CompteurConfig.Charger(tmp);
            Assert.Equal(3u, c.RaccourciModificateurs);
            Assert.Equal(0x4Bu, c.RaccourciTouche);
        }

        [Fact]
        public void Raccourci_invalide_dans_le_fichier_remis_par_defaut()
        {
            Directory.CreateDirectory(tmp);
            File.WriteAllText(Path.Combine(tmp, CompteurConfig.NomFichier), "{ \"raccourciModificateurs\": 0, \"raccourciTouche\": 123 }");
            var c = CompteurConfig.Charger(tmp);
            Assert.Equal(CompteurConfig.RaccourciModificateursParDefaut, c.RaccourciModificateurs);
            Assert.Equal(CompteurConfig.RaccourciToucheParDefaut, c.RaccourciTouche);
        }

        [Fact]
        public void Temperatures_demandees_seulement_si_la_ligne_est_affichee_et_affichage()
        {
            var src = new Source();
            var vm = new CompteurViewModel(tmp, src, new CompteurConfig { Actif = true });
            Assert.False(src.TGpu);
            vm.TempGpu = true; vm.TempCpu = true;
            Assert.True(src.TGpu); Assert.True(src.TCpu);
            vm.Cpu = false;
            Assert.False(src.TCpu);   // ligne CPU masquée : pas de lecture de la température du processeur
            vm.Cpu = true;
            vm.Rafraichir(new ReleveCompteur { Charge = new ChargeSysteme { Cpu = 20, Gpu = 90, TempGpu = 71.6, TempCpu = null } });
            Assert.Equal("GPU  90 %   72 °C", vm.TexteGpu);
            Assert.Equal("CPU  20 %    — °C", vm.TexteCpu);
        }
    }
}
