using System;
using System.Collections.Generic;
using System.IO;
using GamingTweaker.Core;
using GamingTweaker.Ui;
using Xunit;

namespace GamingTweaker.Tests
{
    /// <summary>Export HTML de la comparaison avant / après.</summary>
    public class ExportComparaisonTests : IDisposable
    {
        private readonly string dir = Path.Combine(Path.GetTempPath(), "gt-export-" + Guid.NewGuid().ToString("N"));
        public ExportComparaisonTests() { Directory.CreateDirectory(dir); }
        public void Dispose() { try { Directory.Delete(dir, true); } catch { } }

        [Fact] public void Les_verdicts_des_releves_et_des_parties_sont_reconnus()
        {
            Assert.Equal("mieux", ExportComparaison.Classe("Temps DPC : 0,50 % → 0,20 % (-0,30 point(s)) : mieux"));
            Assert.Equal("moins", ExportComparaison.Classe("Processus : 200 → 210 (+10) : moins bien"));
            Assert.Equal("stable", ExportComparaison.Classe("Services en cours : 120 → 120 (0) : stable"));
            Assert.Equal("mieux", ExportComparaison.Classe("FPS moyens : 120 → 132 (+10 % : mieux)"));
            Assert.Equal("moins", ExportComparaison.Classe("1 % bas (fluidité) : 90 → 80 (-11 % : moins bien)"));
            Assert.Null(ExportComparaison.Classe("Bilan : 1 mesure(s) en progrès, 0 en recul."));
        }

        [Fact] public void La_page_est_autonome_et_echappe_le_texte()
        {
            var html = ExportComparaison.Html("Partie du x (<script>alert(1)</script>) → partie du y :\r\nFPS moyens : 1 → 2 (+100 % : mieux)\r\nBilan : 1 mesure(s) en progrès, 0 en recul.",
                "0.9.4", new DateTime(2026, 12, 2, 21, 30, 0));
            Assert.StartsWith("<!DOCTYPE html>", html);
            Assert.DoesNotContain("<script>", html);
            Assert.Contains("&lt;script&gt;", html);
            Assert.Contains("<li class=\"mieux\">FPS moyens", html);
            Assert.Contains("<p class=\"bilan\">Bilan", html);
            Assert.Contains("GamingTweaker 0.9.4", html);
            Assert.DoesNotContain("http", html);
        }

        [Fact] public void Le_nom_de_fichier_porte_la_date()
        {
            Assert.Equal("GamingTweaker-comparaison-2026-12-02-2130.html", ExportComparaison.NomFichier(new DateTime(2026, 12, 2, 21, 30, 0)));
        }

        [Fact] public void Le_bouton_n_exporte_qu_une_vraie_comparaison_puis_ecrit_le_fichier_choisi()
        {
            var paths = new DataPaths { MachineDir = dir, SessionsDir = Path.Combine(dir, "Sessions"), QuarantineDir = Path.Combine(dir, "Q") };
            var cible = Path.Combine(dir, "comparaison.html");
            string montre = null;
            var vm = new HistoriqueViewModel(paths, null, new List<CatalogItem>(), new QuarantineService(paths.QuarantineDir, paths.SessionsDir))
            {
                ChoisirDestinationComparaison = nom => { Assert.EndsWith(".html", nom); return cible; },
                ApresExportComparaison = c => montre = c,
            };
            vm.Charger();
            vm.AvantApres();   // aucun relevé : simple conseil, rien à exporter
            Assert.False(vm.ExporterComparaisonCommand.CanExecute(null));
            Assert.Null(vm.ExporterComparaison());

            Mesures.Save(new MesureSnapshot { Date = "2026-11-18T10:00:00", DpcTime = 0.5, InterruptTime = 0.1, Services = 120, Processus = 200, RamDisponibleMo = 8000 }, dir);
            Mesures.Save(new MesureSnapshot { Date = "2026-11-18T11:00:00", DpcTime = 0.2, InterruptTime = 0.1, Services = 100, Processus = 200, RamDisponibleMo = 9000 }, dir);
            vm.Charger();
            vm.AvantApres();
            Assert.True(vm.ExporterComparaisonCommand.CanExecute(null));
            Assert.Equal(cible, vm.ExporterComparaison());
            Assert.Equal(cible, montre);
            Assert.Contains("Temps DPC", File.ReadAllText(cible));
        }
    }
}
