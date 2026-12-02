using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using GamingTweaker.Core;
using GamingTweaker.Ui;
using Xunit;

namespace GamingTweaker.Tests
{
    /// <summary>Version portable et publication par la CI.</summary>
    public class PublicationTests
    {
        // ---------- Version portable et CI ----------

        private static string Racine() => Path.GetDirectoryName(Path.GetDirectoryName(Helpers.Couverture.Chemin()));

        [Fact]
        public void Version_portable_uniquement_sans_script_d_installation()
        {
            Assert.False(File.Exists(Path.Combine(Racine(), "installer.ps1")));
            var readme = File.ReadAllText(Path.Combine(Racine(), "README.md"), Encoding.UTF8);
            Assert.DoesNotContain("installer.ps1", readme);
            Assert.DoesNotContain("| iex", readme);
        }

        [Fact]
        public void La_ci_publie_l_empreinte_et_epingle_ses_actions()
        {
            var ci = File.ReadAllText(Path.Combine(Racine(), ".github", "workflows", "build.yml"), Encoding.UTF8);
            Assert.Contains("SHA-256 de GamingTweaker.exe : $env:HASH", ci);   // texte relu par MiseAJour (ShaNotes)
            var uses = System.Text.RegularExpressions.Regex.Matches(ci, @"uses:\s*(\S+)").Cast<System.Text.RegularExpressions.Match>().Select(m => m.Groups[1].Value).ToList();
            Assert.NotEmpty(uses);
            Assert.All(uses, u => Assert.Matches(@"^[\w.-]+/[\w.-]+@[0-9a-f]{40}$", u));
        }

        [Fact]
        public void Le_changelog_decrit_la_version_du_projet()
        {
            var projet = System.Xml.Linq.XDocument.Load(Path.Combine(Racine(), "src", "GamingTweaker", "GamingTweaker.csproj"));
            var version = projet.Descendants("Version").First().Value;
            var journal = File.ReadAllText(Path.Combine(Racine(), "CHANGELOG.md"), Encoding.UTF8);
            Assert.Contains("## [" + version + "]", journal);   // section reprise dans les notes de la release par la CI
            var ci = File.ReadAllText(Path.Combine(Racine(), ".github", "workflows", "build.yml"), Encoding.UTF8);
            Assert.Contains("CHANGELOG.md", ci);
        }
    }
}
