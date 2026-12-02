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
    public class SurveillanceReactiveTests : IDisposable
    {
        private readonly string dir = Path.Combine(Path.GetTempPath(), "gt-reac-" + Guid.NewGuid().ToString("N"));
        public SurveillanceReactiveTests() { Directory.CreateDirectory(dir); }
        public void Dispose() { try { Directory.Delete(dir, true); } catch { } }

        [Fact]
        public void Un_demarrage_de_programme_avance_le_releve_sans_attendre_5_secondes()
        {
            int releves = 0;
            var cfg = new ModeJeuAutoConfig { Actif = true, Jeux = new List<JeuSurveille> { new JeuSurveille { Nom = "A", Chemin = @"D:\Jeux\A", Source = "Steam" } } };
            using (var s = new SurveillanceJeux(new ModeJeu(dir, new Inertes()), () => cfg, () => { Interlocked.Increment(ref releves); return new string[0]; }))
            {
                s.SignalerDemarrage(); // sans surveillance démarrée : sans effet
                s.Demarrer();
                var t0 = DateTime.UtcNow;
                while (Volatile.Read(ref releves) < 1 && DateTime.UtcNow - t0 < TimeSpan.FromSeconds(3)) Thread.Sleep(20);
                Assert.Equal(1, Volatile.Read(ref releves));
                var t1 = DateTime.UtcNow;
                s.SignalerDemarrage();
                while (Volatile.Read(ref releves) < 2 && DateTime.UtcNow - t1 < TimeSpan.FromSeconds(4.5)) Thread.Sleep(20);
                var ecoule = DateTime.UtcNow - t1;
                Assert.Equal(2, Volatile.Read(ref releves));
                Assert.True(ecoule < TimeSpan.FromSeconds(4), "relevé après " + ecoule.TotalSeconds + " s");
            }
        }

        private sealed class Inertes : IModeJeuActions
        {
            public ServiceState StopService(string nom) { return default(ServiceState); }
            public void StartService(string nom) { }
            public bool KillProcess(string nom, string chemin) { return true; }
            public void RestartProcess(string chemin) { }
            public string SetPlan(string guid) { return null; }
            public string GetPlan() { return null; }
        }
    }
}
