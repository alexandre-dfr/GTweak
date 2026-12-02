using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GamingTweaker.Core;
using GamingTweaker.Ui;
using Xunit;

namespace GamingTweaker.Tests
{
    /// <summary>Synthèse de l'aperçu avant exécution.</summary>
    public class ApercuTests
    {
        [Fact]
        public void Synthese_de_l_apercu()
        {
            var l = new List<PreviewRow>
            {
                new PreviewRow { Reversibilite = "Annulable", Redemarrage = "" },
                new PreviewRow { Reversibilite = "Annulable", Redemarrage = "Redémarrage requis" },
                new PreviewRow { Reversibilite = "définitif", Redemarrage = "" },
            };
            Assert.Equal("2 annulables · 1 définitive · 1 nécessite un redémarrage", MainViewModel.ResumeApercu(l));
        }
    }
}
