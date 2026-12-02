using System.Text;
using GamingTweaker.Core;
using Xunit;

namespace GamingTweaker.Tests
{
    public class ReseauTests
    {
        [Fact]
        public void Decoder_utf8_par_defaut_sans_marque_d_ordre()
        {
            var octets = new UTF8Encoding(true).GetPreamble();
            var texte = Encoding.UTF8.GetBytes("Pilote « Game Ready » é");
            var tout = new byte[octets.Length + texte.Length];
            octets.CopyTo(tout, 0); texte.CopyTo(tout, octets.Length);
            Assert.Equal("Pilote « Game Ready » é", Reseau.Decoder(tout, null));
            Assert.Equal("Pilote « Game Ready » é", Reseau.Decoder(texte, "utf-8"));
        }

        [Fact]
        public void Decoder_suit_le_jeu_annonce_et_ignore_un_jeu_inconnu()
        {
            Assert.Equal("é", Reseau.Decoder(Encoding.GetEncoding("iso-8859-1").GetBytes("é"), "\"ISO-8859-1\""));
            Assert.Equal("é", Reseau.Decoder(Encoding.UTF8.GetBytes("é"), "pas-un-jeu"));
        }

        [Fact]
        public void Agent_utilisateur_sans_identifiant()
        {
            Assert.StartsWith("GamingTweaker/", Reseau.AgentUtilisateur);
            Assert.DoesNotContain(System.Environment.MachineName, Reseau.AgentUtilisateur);
        }
    }
}
