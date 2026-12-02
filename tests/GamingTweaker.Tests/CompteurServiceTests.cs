using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using GamingTweaker.Core;
using GamingTweaker.Ui;
using Xunit;

namespace GamingTweaker.Tests
{
    /// <summary>Compteur : lecture espacée des températures.</summary>
    public class CompteurServiceTests
    {
        // ---------- Compteur : températures espacées ----------

        [Fact]
        public void Les_temperatures_sont_lues_au_premier_releve_puis_toutes_les_quatre_secondes()
        {
            var lus = Enumerable.Range(0, 9).Where(CompteurService.DoitLireTemperatures).ToArray();
            Assert.Equal(new[] { 0, 4, 8 }, lus);
            Assert.Equal(4, CompteurService.TemperaturesToutesLesNSecondes);
        }
    }
}
