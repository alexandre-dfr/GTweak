using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using GamingTweaker.Core;
using GamingTweaker.Ui;
using Xunit;

namespace GamingTweaker.Tests
{
    public class PaquetSupportTests : IDisposable
    {
        private readonly string tmp = Path.Combine(Path.GetTempPath(), "gt-support-" + Guid.NewGuid().ToString("N"));

        public PaquetSupportTests() { Directory.CreateDirectory(tmp); }

        public void Dispose() { try { Directory.Delete(tmp, true); } catch { } }

        private static List<KeyValuePair<string, string>> Remp(params string[] paires)
        {
            var l = new List<KeyValuePair<string, string>>();
            for (int i = 0; i + 1 < paires.Length; i += 2) l.Add(new KeyValuePair<string, string>(paires[i], paires[i + 1]));
            return l;
        }

        [Fact]
        public void Anonymiser_remplace_le_profil_en_entier_avant_le_nom_sans_tenir_compte_de_la_casse()
        {
            var r = Remp("alexandre", "<utilisateur>", @"C:\Users\alexandre", "%USERPROFILE%", "PC-ALEX", "<PC>");
            var t = PaquetSupport.Anonymiser(@"Chemin c:\users\Alexandre\AppData\Local\Temp sur pc-alex par ALEXANDRE", r);
            Assert.Equal(@"Chemin %USERPROFILE%\AppData\Local\Temp sur <PC> par <utilisateur>", t);
        }

        [Fact]
        public void Anonymiser_ignore_les_textes_trop_courts_et_les_entrees_vides()
        {
            Assert.Equal("Bob et Al", PaquetSupport.Anonymiser("Bob et Al", Remp("Al", "<u>", "", "x")));
            Assert.Equal("", PaquetSupport.Anonymiser(null, Remp("abc", "d")));
        }

        [Fact]
        public void LireFin_garde_la_fin_d_un_gros_fichier()
        {
            var f = Path.Combine(tmp, "gros.log");
            var sb = new StringBuilder();
            for (int i = 0; i < 2000; i++) sb.Append("ligne ").Append(i).Append("\r\n");
            File.WriteAllText(f, sb.ToString());
            var t = PaquetSupport.LireFin(f, 1024);
            Assert.StartsWith("[début du fichier omis", t);
            Assert.Contains("ligne 1999", t);
            Assert.DoesNotContain("ligne 10\r\n", t);
            Assert.Equal(sb.ToString(), PaquetSupport.LireFin(f, 1024 * 1024));
        }

        [Fact]
        public void Le_zip_reprend_les_journaux_et_les_trois_dernieres_sessions_anonymises()
        {
            var erreurs = Path.Combine(tmp, "erreurs.log");
            File.WriteAllText(erreurs, @"Erreur dans C:\Users\alexandre\Desktop sur PC-ALEX");
            var sessions = new List<string>();
            for (int i = 4; i >= 1; i--)
            {
                var d = Path.Combine(tmp, "Sessions", "2026120" + i + "-120000");
                Directory.CreateDirectory(d);
                File.WriteAllText(Path.Combine(d, "report.txt"), "rapport " + i);
                File.WriteAllText(Path.Combine(d, "journal.jsonl"), "{}");
                sessions.Add(d);
            }
            var zip = Path.Combine(tmp, "sortie", "support.zip");
            var entrees = PaquetSupport.Creer(zip, new SourcesSupport
            {
                ErreursLog = erreurs,
                DemarrageLog = Path.Combine(tmp, "absent.log"),
                Sessions = sessions,
                Resume = "Résumé de PC-ALEX",
                Anonymisation = Remp(@"C:\Users\alexandre", "%USERPROFILE%", "PC-ALEX", "<PC>"),
            });
            Assert.True(File.Exists(zip));
            Assert.False(File.Exists(zip + ".tmp"));
            using (var a = ZipFile.OpenRead(zip))
            {
                var noms = a.Entries.Select(e => e.FullName).ToList();
                Assert.Equal(entrees.OrderBy(x => x), noms.OrderBy(x => x));
                Assert.Contains("resume.txt", noms);
                Assert.Contains("erreurs.log", noms);
                Assert.DoesNotContain("demarrage.log", noms);
                Assert.Contains("sessions/20261204-120000/report.txt", noms);
                Assert.Contains("sessions/20261202-120000/report.txt", noms);
                Assert.DoesNotContain("sessions/20261201-120000/report.txt", noms);   // seules les 3 plus récentes
                Assert.DoesNotContain(noms, n => n.EndsWith("journal.jsonl"));
                using (var r = new StreamReader(a.GetEntry("erreurs.log").Open()))
                    Assert.Equal(@"Erreur dans %USERPROFILE%\Desktop sur <PC>", r.ReadToEnd());
                using (var r = new StreamReader(a.GetEntry("resume.txt").Open()))
                    Assert.Equal("Résumé de <PC>", r.ReadToEnd());
            }
        }

        [Fact]
        public void Le_resume_ne_contient_ni_nom_ni_numero_de_serie()
        {
            var f = new MachineFacts { WindowsMajor = "11", Edition = "Pro", CpuVendor = "AMD", GpuVendors = new List<string> { "NVIDIA" }, RamGo = 32, MachineName = "PC-ALEX", MachineGuid = "1234-5678" };
            var t = PaquetSupport.ResumeMachine(f, "0.9.3 (build 1)", "26100.1");
            Assert.Contains("Windows : 11 Pro (build 26100.1)", t);
            Assert.Contains("Carte graphique : NVIDIA", t);
            Assert.DoesNotContain("PC-ALEX", t);
            Assert.DoesNotContain("1234-5678", t);
        }

        [Fact]
        public async Task Historique_cree_le_rapport_a_l_emplacement_choisi()
        {
            var paths = DataPaths.Resolve(Path.Combine(tmp, "exe"), new MachineFacts { MachineName = "PC", MachineGuid = "12345678-aaaa-bbbb-cccc-ddddeeeeffff" }, Path.Combine(tmp, "pd"));
            var zip = Path.Combine(tmp, "choisi.zip");
            string montre = null;
            var vm = new HistoriqueViewModel(paths, null, null, new QuarantineService(paths.QuarantineDir, paths.SessionsDir))
            {
                ChoisirDestinationSupport = nom => { Assert.StartsWith("GamingTweaker-support-", nom); return zip; },
                FournirSources = () => new SourcesSupport { Resume = "r" },
                ApresRapportSupport = c => montre = c,
            };
            await vm.CreerRapportSupportAsync();
            Assert.True(File.Exists(zip));
            Assert.Equal(zip, montre);
            Assert.Contains("Rapport pour le support créé", vm.Message);
        }

        [Fact]
        public async Task Historique_abandon_du_choix_ne_cree_rien()
        {
            var paths = DataPaths.Resolve(Path.Combine(tmp, "exe"), new MachineFacts { MachineName = "PC", MachineGuid = "12345678-aaaa-bbbb-cccc-ddddeeeeffff" }, Path.Combine(tmp, "pd"));
            bool appele = false;
            var vm = new HistoriqueViewModel(paths, null, null, new QuarantineService(paths.QuarantineDir, paths.SessionsDir))
            {
                ChoisirDestinationSupport = nom => null,
                FournirSources = () => { appele = true; return new SourcesSupport(); },
            };
            await vm.CreerRapportSupportAsync();
            Assert.False(appele);
            Assert.Equal("", vm.Message);
        }
    }
}
