using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GamingTweaker.Core;
using GamingTweaker.Ui;
using Xunit;

namespace GamingTweaker.Tests
{
    /// <summary>Mode Jeu : libération de la mémoire à l'activation.</summary>
    public class ModeJeuMemoireTests : IDisposable
    {
        private readonly string dir = Path.Combine(Path.GetTempPath(), "gt-memoire-" + Guid.NewGuid().ToString("N"));
        private readonly string verrou = "Local\\GT.Test.Amel." + Guid.NewGuid().ToString("N");
        public ModeJeuMemoireTests() { Directory.CreateDirectory(dir); }
        public void Dispose() { try { Directory.Delete(dir, true); } catch { } }

        // ---------- Libération de mémoire ----------

        private class Actions : IModeJeuActions, IViderMemoire
        {
            public List<string> Exclusions;
            public ServiceState StopService(string nom) { return ServiceState.Running; }
            public void StartService(string nom) { }
            public bool KillProcess(string nom, string chemin) { return true; }
            public void RestartProcess(string chemin) { }
            public string SetPlan(string guid) { return "p"; }
            public string GetPlan() { return "p"; }
            public long ViderMemoire(IEnumerable<string> exclusions) { Exclusions = exclusions.ToList(); return 512; }
        }

        [Fact]
        public void Liberation_de_memoire_a_l_activation_avec_les_jeux_exclus()
        {
            var a = new Actions();
            var mj = new ModeJeu(dir, a, verrou);
            var cfg = new ModeJeuAutoConfig { LibererMemoire = true, Plan = false, Jeux = new List<JeuSurveille> { new JeuSurveille { Nom = "J", Chemin = @"D:\Jeux\A", Source = "Steam" } } };
            var b = mj.Activate(cfg.VersModeJeu());
            Assert.Contains("Mémoire libérée : 512 Mo disponibles en plus.", b.Actions);
            Assert.Equal(new[] { @"D:\Jeux\A" }, a.Exclusions);
            mj.Restore();
            Assert.False(mj.IsActive);
        }

        [Fact]
        public void Sans_l_option_rien_n_est_libere()
        {
            var a = new Actions();
            new ModeJeu(dir, a, verrou).Activate(new ModeJeuConfig { PlanGuid = ModeJeu.PlanPerformances });
            Assert.Null(a.Exclusions);
        }
    }
}
