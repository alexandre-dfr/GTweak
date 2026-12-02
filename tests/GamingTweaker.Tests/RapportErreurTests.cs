using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GamingTweaker.Core;
using GamingTweaker.Ui;
using Xunit;

namespace GamingTweaker.Tests
{
    public class RapportErreurTests
    {
        [Fact]
        public void Rapport_contient_l_exception_et_les_dernieres_lignes_du_journal()
        {
            TraceAppli.Ecrire("étape témoin avant l'erreur");
            Exception ex;
            try { throw new InvalidOperationException("panne de test"); } catch (Exception e) { ex = e; }
            var t = RapportErreur.Texte("démarrage", ex);
            Assert.Contains("Contexte : démarrage", t);
            Assert.Contains("InvalidOperationException: panne de test", t);
            Assert.Contains("étape témoin avant l'erreur", t);
        }

        [Fact]
        public void Rapport_ecrit_dans_un_dossier_lisible_sans_droits_administrateur()
        {
            var chemin = RapportErreur.Ecrire("test", new Exception("x"));
            Assert.NotNull(chemin);
            Assert.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), chemin);
            Assert.Contains("Contexte : test", File.ReadAllText(chemin));
        }

        [Fact]
        public void Message_indique_le_rapport_et_si_l_appli_continue()
        {
            Assert.Contains("va se fermer", RapportErreur.Message(new Exception("x"), @"C:\r.log", false));
            Assert.Contains("continue", RapportErreur.Message(new Exception("x"), @"C:\r.log", true));
            Assert.Contains(@"C:\r.log", RapportErreur.Message(new Exception("x"), @"C:\r.log", true));
        }
    }
}
