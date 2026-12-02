using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using GamingTweaker.Core;
using Xunit;

namespace GamingTweaker.Tests
{
    public class SystemInfoDelaiTests
    {
        [Fact] public void Une_lecture_WMI_figee_donne_une_valeur_inconnue_a_la_limite()
        {
            var jamais = new TaskCompletionSource<List<string>>().Task;
            var chrono = Stopwatch.StartNew();
            var r = SystemInfo.Attendre(jamais, DateTime.UtcNow.AddMilliseconds(300), "test");
            Assert.Empty(r);
            Assert.True(chrono.Elapsed < TimeSpan.FromSeconds(5));
        }

        [Fact] public void Une_limite_deja_passee_n_attend_pas_et_garde_une_lecture_terminee()
        {
            var finie = Task.FromResult(new List<string> { "NVIDIA GeForce" });
            Assert.Equal(new[] { "NVIDIA GeForce" }, SystemInfo.Attendre(finie, DateTime.UtcNow.AddSeconds(-1), "test"));
        }

        [Fact] public void Une_lecture_en_erreur_donne_une_valeur_inconnue()
        {
            var erreur = Task.FromException<List<int>>(new InvalidOperationException("WMI"));
            Assert.Empty(SystemInfo.Attendre(erreur, DateTime.UtcNow.AddSeconds(5), "test"));
        }
    }
}
