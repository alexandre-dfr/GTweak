using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using GamingTweaker.Core;
using Xunit;

namespace GamingTweaker.Tests
{
    public class ProcessusBorneTests
    {
        /// <summary>
        /// cmd lance ping en arrière-plan (start /b) : ping hérite de la sortie redirigée et la garde ouverte après la fin de cmd.
        /// L'attente des flux est bornée : le résultat revient bien avant la fin de ping.
        /// </summary>
        [Fact] public void Un_enfant_qui_garde_la_sortie_ouverte_ne_bloque_pas_le_retour()
        {
            var ancien = ProcessusBorne.DelaiFluxMs;
            ProcessusBorne.DelaiFluxMs = 1000;
            try
            {
                var psi = new ProcessStartInfo(SystemExe.Chemin("cmd.exe"), "/d /c start /b " + Path.Combine(SystemExe.DossierSystem32, "ping.exe") + " -n 20 127.0.0.1")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                var chrono = Stopwatch.StartNew();
                var r = ProcessusBorne.Executer(psi, 60000, CancellationToken.None, "test");
                chrono.Stop();
                Assert.Equal(0, r.CodeSortie);
                Assert.True(chrono.Elapsed < TimeSpan.FromSeconds(12), "retour après " + chrono.Elapsed);
            }
            finally { ProcessusBorne.DelaiFluxMs = ancien; }
        }

        [Fact] public void Un_processus_ordinaire_rend_toute_sa_sortie()
        {
            var psi = new ProcessStartInfo(SystemExe.Chemin("cmd.exe"), "/d /c echo bonjour")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            var r = ProcessusBorne.Executer(psi, 30000, CancellationToken.None, "test");
            Assert.Equal(0, r.CodeSortie);
            Assert.Contains("bonjour", r.Sortie);
        }
    }
}
