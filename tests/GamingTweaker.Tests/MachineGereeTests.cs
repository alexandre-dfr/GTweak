using System.Collections.Generic;
using GamingTweaker.Core;
using Xunit;

namespace GamingTweaker.Tests
{
    public class MachineGereeTests
    {
        [Fact]
        public void Machine_personnelle_n_est_pas_geree()
        {
            Assert.Empty(MachineGeree.Raisons(false, false, 0));
            Assert.Equal("", MachineGeree.Bandeau(MachineGeree.Raisons(false, false, 0)));
            Assert.False(new MachineFacts().EstGeree);
        }

        [Fact]
        public void Chaque_gestion_est_nommee_en_clair()
        {
            var r = MachineGeree.Raisons(true, true, 2);
            Assert.Equal(new[] { "domaine Active Directory", "Microsoft Entra ID", "gestion des appareils (MDM)" }, r);
            var b = MachineGeree.Bandeau(r);
            Assert.Contains("domaine Active Directory, Microsoft Entra ID, gestion des appareils (MDM)", b);
            Assert.Contains("service informatique", b);
        }

        [Theory]
        [InlineData("MS DM Server", 1, true)]
        [InlineData("MS DM Server", 0, false)]      // inscription commencée ou retirée
        [InlineData("", 1, false)]                  // sous-clé technique (Context, Status…)
        [InlineData(null, null, false)]
        [InlineData("MS DM Server", null, true)]    // ancien format sans état
        public void Inscription_mdm_active(string fournisseur, object etat, bool attendu)
        {
            Assert.Equal(attendu, MachineGeree.InscriptionMdmActive(fournisseur, etat));
        }

        [Fact]
        public void Etat_illisible_ne_compte_pas()
        {
            Assert.False(MachineGeree.InscriptionMdmActive("MS DM Server", "pas un nombre"));
        }

        [Fact]
        public void Bandeau_de_demarrage_combine_gestion_et_portable()
        {
            Assert.Equal("", GamingTweaker.Ui.MainWindow.BandeauDemarrage(null));
            Assert.Equal("", GamingTweaker.Ui.MainWindow.BandeauDemarrage(new MachineFacts()));
            var portable = new MachineFacts { EstPortable = true };
            Assert.Equal(GamingTweaker.Ui.MainWindow.BandeauPortable, GamingTweaker.Ui.MainWindow.BandeauDemarrage(portable));
            var geree = new MachineFacts { EstPortable = true, Gestion = new List<string> { "Microsoft Entra ID" } };
            var b = GamingTweaker.Ui.MainWindow.BandeauDemarrage(geree);
            Assert.StartsWith("PC géré par une organisation détecté (Microsoft Entra ID)", b);
            Assert.EndsWith(GamingTweaker.Ui.MainWindow.BandeauPortable, b);
        }

        [Fact]
        public void La_copie_sans_pertinence_garde_la_gestion()
        {
            var f = new MachineFacts { Gestion = new List<string> { "domaine Active Directory" } };
            Assert.True(Compatibilite.SansPertinence(f).EstGeree);
        }
    }
}
