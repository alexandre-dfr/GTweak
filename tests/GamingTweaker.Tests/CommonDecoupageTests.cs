using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GamingTweaker.Core;
using GamingTweaker.Tests.Helpers;
using Xunit;

namespace GamingTweaker.Tests
{
    /// <summary>Fonctions communes découpées par thème (Assets/runtime/common/NN-theme.ps1) : l'exe les assemble comme les tests.</summary>
    public class CommonDecoupageTests
    {
        [Fact]
        public void L_exe_embarque_toutes_les_parties_dans_l_ordre_des_noms()
        {
            Assert.Equal(PsCommon.CommonText().Replace("\r\n", "\n"), ScriptBuilder.ReadCommon().Replace("\r\n", "\n"));
        }

        [Fact]
        public void Chaque_partie_est_numerotee_et_aucune_fonction_n_est_definie_deux_fois()
        {
            var fichiers = Directory.GetFiles(PsCommon.CommonDir(), "*.ps1");
            Assert.True(fichiers.Length >= 2);
            Assert.All(fichiers, f => Assert.Matches(@"^\d\d-[a-z0-9\-]+\.ps1$", Path.GetFileName(f)));
            var noms = Regex.Matches(PsCommon.CommonText(), @"(?m)^function\s+([A-Za-z0-9\-]+)").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            var doubles = noms.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            Assert.Empty(doubles);
        }
    }
}
