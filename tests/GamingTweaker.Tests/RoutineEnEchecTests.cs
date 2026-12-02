using System;
using System.IO;
using GamingTweaker.Core;
using Xunit;

namespace GamingTweaker.Tests
{
    /// <summary>Routine planifiée en échec : signalée une fois sur l'accueil.</summary>
    public class RoutineEnEchecTests : IDisposable
    {
        private readonly string machine = Path.Combine(Path.GetTempPath(), "gt-routine-" + Guid.NewGuid().ToString("N"));
        public RoutineEnEchecTests() { Directory.CreateDirectory(Path.Combine(machine, "Sessions")); }
        public void Dispose() { try { Directory.Delete(machine, true); } catch { } }

        private string Session(string nom, string etat)
        {
            var d = Path.Combine(machine, "Sessions", nom);
            Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "state.json"), etat);
            return d;
        }

        [Fact] public void Aucune_routine_rien_a_signaler()
        {
            Session("20260101-100000", "{\"etat\":\"Done\",\"debut\":\"2026-01-01T10:00:00\",\"code\":1}");
            Assert.Null(RunPipeline.DerniereRoutineEnEchec(machine));
        }

        [Fact] public void Routine_en_echec_signalee_une_seule_fois_avec_le_nombre_d_echecs()
        {
            var d = Session("20260102-200000", "{\"etat\":\"Done\",\"debut\":\"2026-01-02T20:00:00\",\"routine\":true,\"code\":1}");
            File.WriteAllText(Path.Combine(d, "report.json"), "{\"Items\":[{\"Id\":\"a\",\"Status\":\"Failed\"},{\"Id\":\"b\",\"Status\":\"Ok\"},{\"Id\":\"c\",\"Status\":\"Failed\"}]}");
            var r = RunPipeline.DerniereRoutineEnEchec(machine);
            Assert.NotNull(r);
            Assert.Equal(2, r.Echecs);
            Assert.False(r.Interrompue);
            Assert.Equal("La routine planifiée du 02/01/2026 à 20:00 a terminé avec 2 option(s) en échec : voir Historique > Sessions.", RunPipeline.TexteRoutineEnEchec(r));
            RunPipeline.MarquerRoutineSignalee(machine, r.SessionDir);
            Assert.Null(RunPipeline.DerniereRoutineEnEchec(machine));
        }

        [Fact] public void Une_routine_reussie_depuis_efface_l_alerte()
        {
            Session("20260102-200000", "{\"etat\":\"Done\",\"debut\":\"2026-01-02T20:00:00\",\"routine\":true,\"code\":1}");
            Session("20260109-200000", "{\"etat\":\"Done\",\"debut\":\"2026-01-09T20:00:00\",\"routine\":true,\"code\":0}");
            // Une session de l'interface plus récente ne masque pas la routine, mais n'est pas une routine.
            Session("20260110-100000", "{\"etat\":\"Done\",\"debut\":\"2026-01-10T10:00:00\",\"code\":1}");
            Assert.Null(RunPipeline.DerniereRoutineEnEchec(machine));
        }

        [Fact] public void Une_routine_interrompue_est_signalee()
        {
            Session("20260102-200000", "{\"etat\":\"Running\",\"debut\":\"2026-01-02T20:00:00\",\"routine\":true}");
            var r = RunPipeline.DerniereRoutineEnEchec(machine);
            Assert.True(r.Interrompue);
            Assert.Contains("s'est arrêtée avant la fin", RunPipeline.TexteRoutineEnEchec(r));
        }
    }
}
