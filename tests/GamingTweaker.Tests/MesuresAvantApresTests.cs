using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GamingTweaker.Core;
using GamingTweaker.Ui;
using Xunit;

namespace GamingTweaker.Tests
{
    /// <summary>Mesures avant / après : comparaison et choix des relevés.</summary>
    public class MesuresAvantApresTests : IDisposable
    {
        private readonly string dir = Path.Combine(Path.GetTempPath(), "gt-mesures-" + Guid.NewGuid().ToString("N"));
        public MesuresAvantApresTests() { Directory.CreateDirectory(dir); }
        public void Dispose() { try { Directory.Delete(dir, true); } catch { } }

        // ---------- Mesures avant / après ----------

        private static MesureSnapshot M(string date, double dpc, double cpu, int services, long ram, int demarrage) =>
            new MesureSnapshot { Date = date, DpcTime = dpc, InterruptTime = 0.1, Cpu = cpu, Services = services, Processus = 200, RamDisponibleMo = ram, Demarrage = demarrage };

        [Fact]
        public void Comparaison_avec_verdict_par_mesure()
        {
            // Libellés en français (virgule décimale), quelle que soit la langue de la machine de test.
            var avant = System.Threading.Thread.CurrentThread.CurrentCulture;
            System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("fr-FR");
            try { VerifierComparaison(); } finally { System.Threading.Thread.CurrentThread.CurrentCulture = avant; }
        }

        private static void VerifierComparaison()
        {
            var t = HistoriqueViewModel.FormaterComparaison(M("2026-11-18T10:00:00", 0.5, 4.0, 120, 8000, 12), M("2026-11-18T11:00:00", 0.2, 1.5, 100, 9000, 5));
            Assert.Contains("Temps DPC : 0,50 % → 0,20 % (-0,30 point(s)) : mieux", t);
            Assert.Contains("Processeur au repos : 4,00 % → 1,50 %", t);
            Assert.Contains("Programmes au démarrage : 12 → 5 : mieux", t);
            Assert.Contains("Mémoire disponible : 8000 Mo → 9000 Mo (+1000 Mo) : mieux", t);
            Assert.Contains("Temps d'interruptions : 0,10 % → 0,10 % (0,00 point(s)) : stable", t);
            Assert.Contains("Bilan : 5 mesure(s) en progrès, 0 en recul.", t);
        }

        [Fact]
        public void Avant_apres_compare_les_deux_derniers_releves()
        {
            var paths = new DataPaths { MachineDir = dir, SessionsDir = Path.Combine(dir, "Sessions"), QuarantineDir = Path.Combine(dir, "Q") };
            Mesures.Save(M("2026-11-18T09:00:00", 0.9, 9, 130, 7000, 15), dir);
            Mesures.Save(M("2026-11-18T10:00:00", 0.5, 4, 120, 8000, 12), dir);
            Mesures.Save(M("2026-11-18T11:00:00", 0.2, 1.5, 100, 9000, 5), dir);
            var vm = new HistoriqueViewModel(paths, null, new List<CatalogItem>(), new QuarantineService(paths.QuarantineDir, paths.SessionsDir));
            vm.Charger();
            vm.AvantApres();
            Assert.StartsWith("Du relevé du 2026-11-18T10:00:00 à celui du 2026-11-18T11:00:00", vm.Comparaison);
            // Deux relevés cochés : ce sont eux qui sont comparés (un seul bouton « Avant / après »).
            vm.Releves.Single(r => r.Mesure.Date == "2026-11-18T09:00:00").IsChecked = true;
            vm.Releves.Single(r => r.Mesure.Date == "2026-11-18T11:00:00").IsChecked = true;
            Assert.True(vm.ComparerCommand.CanExecute(null));
            vm.ComparerCommand.Execute(null);
            Assert.StartsWith("Du relevé du 2026-11-18T09:00:00 à celui du 2026-11-18T11:00:00", vm.Comparaison);
        }
    }
}
