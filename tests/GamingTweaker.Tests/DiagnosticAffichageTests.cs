using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GamingTweaker.Core;
using GamingTweaker.Ui;
using Xunit;

namespace GamingTweaker.Tests
{
    /// <summary>Diagnostic : plage de fréquence (EDID), programmes au démarrage, HDR, fréquence variable.</summary>
    public class DiagnosticAffichageTests
    {
        private static readonly DateTime Maintenant = new DateTime(2026, 11, 18);

        // ---------- EDID ----------

        private static byte[] Edid(int min, int max, int drapeaux = 0, string nom = "VG27AQ")
        {
            var e = new byte[128];
            // Descripteur 1 (octet 54) : nom (0xFC) ; descripteur 2 (octet 72) : plage (0xFD).
            e[57] = 0xFC; var n = System.Text.Encoding.ASCII.GetBytes(nom + "\n"); Array.Copy(n, 0, e, 59, n.Length);
            e[75] = 0xFD; e[76] = (byte)drapeaux; e[77] = (byte)min; e[78] = (byte)max;
            return e;
        }

        [Fact]
        public void Plage_de_frequence_lue_dans_l_edid()
        {
            Assert.Equal(Tuple.Create(48, 144), Affichage.PlageVerticale(Edid(48, 144)));
            Assert.Equal(Tuple.Create(48, 360), Affichage.PlageVerticale(Edid(48, 105, drapeaux: 0x02)));   // maximum + 255
            Assert.Equal("VG27AQ", Affichage.NomEdid(Edid(48, 144)));
            Assert.Null(Affichage.PlageVerticale(new byte[128]));
            Assert.Null(Affichage.PlageVerticale(null));
        }

        [Fact]
        public void Entree_de_demarrage_desactivee_si_premier_octet_impair()
        {
            Assert.True(ProgrammesDemarrage.Desactive(new byte[] { 3, 0, 0 }));
            Assert.True(ProgrammesDemarrage.Desactive(new byte[] { 7 }));
            Assert.False(ProgrammesDemarrage.Desactive(new byte[] { 2, 0 }));
            Assert.False(ProgrammesDemarrage.Desactive(new byte[] { 6 }));
            Assert.False(ProgrammesDemarrage.Desactive(null));
        }

        // ---------- Diagnostic ----------

        private static PointDiag Seul(MesuresDiag m, string debut) => DiagnosticJeu.Analyser(m, Maintenant).Single(p => p.Titre.StartsWith(debut, StringComparison.Ordinal));

        [Fact]
        public void Programmes_au_demarrage()
        {
            Assert.Equal(NiveauDiag.Attention, Seul(new MesuresDiag { ProgrammesDemarrage = 14 }, "14 programmes").Niveau);
            Assert.Equal("option:opt.startup", Seul(new MesuresDiag { ProgrammesDemarrage = 14 }, "14 programmes").Action);
            Assert.Equal(NiveauDiag.Info, Seul(new MesuresDiag { ProgrammesDemarrage = 7 }, "7 programmes").Niveau);
            Assert.Equal(NiveauDiag.Ok, Seul(new MesuresDiag { ProgrammesDemarrage = 3 }, "Peu de programmes").Niveau);
        }

        [Fact]
        public void Hdr_compatible_mais_desactive()
        {
            var m = new MesuresDiag(); m.Hdr.Add(new HdrEcran { Pris = true, Actif = false });
            Assert.Equal("ms-settings:display-hdr", Seul(m, "Écran compatible HDR").Action);
            m.Hdr[0].Actif = true;
            Assert.Equal(NiveauDiag.Ok, Seul(m, "HDR activé").Niveau);
            Assert.Empty(DiagnosticJeu.Analyser(new MesuresDiag(), Maintenant));
        }

        [Fact]
        public void Frequence_variable_seulement_pour_une_plage_large()
        {
            var m = new MesuresDiag();
            m.Plages.Add(new PlageEcran { Nom = "VG27AQ", HzMin = 48, HzMax = 165 });
            m.Plages.Add(new PlageEcran { Nom = "Bureau", HzMin = 56, HzMax = 61 });
            var pts = DiagnosticJeu.Analyser(m, Maintenant);
            Assert.Single(pts);
            Assert.Equal("Écran à fréquence variable (48–165 Hz)", pts[0].Titre);
            Assert.Equal("ms-settings:display-advancedgraphics", pts[0].Action);
        }
    }
}
