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
    public class MiseAJourTests
    {
        private static readonly Version Courante = new Version(0, 9, 1);
        // Sans clé : la version est annoncée même sans exe signé (ces tests portent sur la lecture de la release).
        private static readonly string[] SansCle = new string[0];
        private const string Page = "https://github.com/alexandre-dfr/GTweak/releases/tag/";

        private static string Json(string tag, bool pre = false, bool draft = false, string url = null)
        {
            return "{ \"tag_name\": \"" + tag + "\", \"prerelease\": " + (pre ? "true" : "false") + ", \"draft\": " + (draft ? "true" : "false")
                 + ", \"html_url\": \"" + (url ?? Page + tag) + "\" }";
        }

        [Fact]
        public void Version_plus_recente_est_proposee()
        {
            var v = MiseAJour.Analyser(Json("v0.10.0"), Courante, SansCle);
            Assert.NotNull(v);
            Assert.Equal(new Version(0, 10, 0), v.Version);
            Assert.Equal(Page + "v0.10.0", v.Url);
        }

        [Theory]
        [InlineData("v0.9.1")]
        [InlineData("v0.9.0")]
        [InlineData("test-build")]
        [InlineData("v1.0")]
        [InlineData("")]
        public void Meme_version_plus_ancienne_ou_tag_inconnu_ne_propose_rien(string tag) { Assert.Null(MiseAJour.Analyser(Json(tag), Courante, SansCle)); }

        [Fact] public void Pre_version_ignoree() { Assert.Null(MiseAJour.Analyser(Json("v9.0.0", pre: true), Courante, SansCle)); }
        [Fact] public void Brouillon_ignore() { Assert.Null(MiseAJour.Analyser(Json("v9.0.0", draft: true), Courante, SansCle)); }

        [Theory]
        [InlineData("https://evil.example/releases/v9.0.0")]
        [InlineData("http://github.com/alexandre-dfr/GTweak/releases/tag/v9.0.0")]
        [InlineData("https://github.com/autre/depot/releases/tag/v9.0.0")]
        public void Page_hors_des_releases_du_depot_refusee(string url) { Assert.Null(MiseAJour.Analyser(Json("v9.0.0", url: url), Courante, SansCle)); }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("pas du json")]
        [InlineData("{ \"message\": \"API rate limit exceeded\" }")]
        public void Reponse_inattendue_ne_propose_rien(string json) { Assert.Null(MiseAJour.Analyser(json, Courante, SansCle)); }

        [Fact]
        public async Task Erreur_reseau_silencieuse()
        {
            Assert.Null(await MiseAJour.VerifierAsync(u => { throw new System.Net.Http.HttpRequestException("hors ligne"); }));
        }

        [Fact]
        public async Task Interroge_l_api_des_releases_du_depot()
        {
            string demande = null;
            await MiseAJour.VerifierAsync(u => { demande = u; return Task.FromResult<string>(null); });
            Assert.Equal("https://api.github.com/repos/alexandre-dfr/GTweak/releases/latest", demande);
        }

        [Fact]
        public void Bandeau_de_la_vue_modele()
        {
            var vm = new MainViewModel(new List<CatalogItem>(), new MachineFacts(), new DataPaths(), its => Task.FromResult(new Dictionary<string, DetectState>()), null, o => true);
            Assert.False(vm.NouvelleVersionVisible);
            vm.NouvelleVersion = new VersionDisponible { Version = new Version(9, 0, 0), Url = Page + "v9.0.0" };
            Assert.True(vm.NouvelleVersionVisible);
            Assert.Contains("9.0.0", vm.TexteNouvelleVersion);
            vm.NouvelleVersionMasquee = true;
            Assert.False(vm.NouvelleVersionVisible);
        }
    }
}
