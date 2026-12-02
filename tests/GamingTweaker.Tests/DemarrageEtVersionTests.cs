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
    public class DemarrageEtVersionTests : IDisposable
    {
        private readonly string tmp = Path.Combine(Path.GetTempPath(), "gt-guide-" + Guid.NewGuid().ToString("N"));
        public void Dispose() { try { Directory.Delete(tmp, true); } catch { } }

        [Fact]
        public void Version_avec_numero_de_build()
        {
            Assert.Equal("0.9.1 (build 58)", VersionAppli.Formater(new Version(0, 9, 1, 58)));
            Assert.Equal("0.9.1", VersionAppli.Formater(new Version(0, 9, 1, 0)));
        }

        [Fact]
        public void Lancement_interrompu_detecte_par_la_derniere_etape()
        {
            Assert.Null(RapportErreur.DerniereEtapeInachevee(new[] { "2026-11-20 10:00:00.000 lancement", "2026-11-20 10:00:02.000 " + RapportErreur.JalonFin }));
            Assert.Equal("dossier de données vérifié", RapportErreur.DerniereEtapeInachevee(new[] { "2026-11-20 10:00:00.000 lancement", "2026-11-20 10:00:01.123 dossier de données vérifié" }));
            Assert.Null(RapportErreur.DerniereEtapeInachevee(new string[0]));
        }

        [Fact]
        public void Guide_de_l_accueil_masque_pour_de_bon()
        {
            Directory.CreateDirectory(tmp);
            Func<MainViewModel> creer = () => new MainViewModel(new List<CatalogItem>(), new MachineFacts(), new DataPaths { MachineDir = tmp },
                its => Task.FromResult(new Dictionary<string, DetectState>()), null, o => true);
            var vm = creer();
            Assert.True(vm.AfficherGuide);
            vm.MasquerGuide();
            Assert.False(vm.AfficherGuide);
            Assert.False(creer().AfficherGuide);
            Assert.StartsWith("GamingTweaker ", vm.TexteVersion);
        }
    }
}
