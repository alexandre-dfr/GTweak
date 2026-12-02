using System.Threading;
using System.Threading.Tasks;
using GamingTweaker.Core;
using Xunit;

namespace GamingTweaker.Tests
{
    public class StrategiePowerShellTests
    {
        [Fact]
        public void Sans_strategie_de_groupe_rien_ne_bloque()
        {
            Assert.Null(StrategiePowerShell.Bloquante(null, null));
            Assert.Null(StrategiePowerShell.Bloquante(null, "AllSigned"));   // ExecutionPolicy sans EnableScripts : ignorée par PowerShell
            Assert.Equal("", StrategiePowerShell.Bandeau(null));
        }

        [Theory]
        [InlineData("RemoteSigned")]
        [InlineData("Unrestricted")]
        [InlineData("Bypass")]
        [InlineData("")]
        public void Strategies_qui_laissent_passer_les_scripts_locaux(string strategie)
        {
            Assert.Null(StrategiePowerShell.Bloquante(1, strategie));
        }

        [Fact]
        public void Scripts_desactives_ou_signature_exigee_bloquent()
        {
            Assert.Equal("Restricted", StrategiePowerShell.Bloquante(0, "Unrestricted"));
            Assert.Equal("AllSigned", StrategiePowerShell.Bloquante(1, "allsigned"));
            Assert.Equal("Restricted", StrategiePowerShell.Bloquante(1, "Restricted"));
            Assert.Null(StrategiePowerShell.Bloquante("pas un nombre", "AllSigned"));
        }

        [Fact]
        public void Le_bandeau_nomme_la_strategie_et_sa_portee()
        {
            var b = StrategiePowerShell.Bandeau("AllSigned|stratégie de l'ordinateur");
            Assert.Contains("« AllSigned »", b);
            Assert.Contains("stratégie de l'ordinateur", b);
            Assert.Contains("Windows PowerShell", b);
        }

        [Fact]
        public void Le_bandeau_de_demarrage_signale_le_blocage_en_premier()
        {
            var f = new MachineFacts { BlocageScripts = "AllSigned|stratégie de l'ordinateur", EstPortable = true };
            var b = GamingTweaker.Ui.MainWindow.BandeauDemarrage(f);
            Assert.StartsWith("Une stratégie de groupe impose", b);
            Assert.Contains(GamingTweaker.Ui.MainWindow.BandeauPortable, b);
        }
    }
}
