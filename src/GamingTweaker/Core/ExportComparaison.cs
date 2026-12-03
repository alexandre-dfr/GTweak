using System;
using System.Globalization;
using System.Net;
using System.Text;

namespace GamingTweaker.Core
{
    /// <summary>
    /// Comparaison avant / après (relevés système ou parties) en page HTML autonome : à garder ou à partager (forum, signalement).
    /// Aucune donnée de la machine n'y est ajoutée en dehors du texte de la comparaison et de la version de l'appli.
    /// </summary>
    public static class ExportComparaison
    {
        /// <summary>« GamingTweaker-comparaison-2026-12-02-2130.html ».</summary>
        public static string NomFichier(DateTime date)
        {
            return "GamingTweaker-comparaison-" + date.ToString("yyyy-MM-dd-HHmm", CultureInfo.InvariantCulture) + ".html";
        }

        /// <summary>Page HTML (UTF-8, sans script ni ressource externe) ; chaque ligne est échappée, les verdicts sont colorés.</summary>
        public static string Html(string comparaison, string version, DateTime date)
        {
            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE html>\n<html lang=\"fr\">\n<head>\n<meta charset=\"utf-8\">\n<title>GamingTweaker : comparaison avant / après</title>\n<style>\n")
              .Append("body{font-family:Segoe UI,Arial,sans-serif;max-width:760px;margin:32px auto;padding:0 16px;color:#1b1b1b;background:#fafafa}\n")
              .Append("h1{font-size:20px;margin:0 0 4px}.meta{color:#666;font-size:13px;margin-bottom:16px}\n")
              .Append("ul{list-style:none;padding:0;margin:0;border:1px solid #ddd;border-radius:6px;background:#fff}\n")
              .Append("li{padding:8px 12px;border-top:1px solid #eee;font-variant-numeric:tabular-nums}li:first-child{border-top:none}\n")
              .Append(".mieux{border-left:4px solid #2e7d32}.moins{border-left:4px solid #c62828}.stable{border-left:4px solid #9e9e9e}\n")
              .Append(".bilan{margin-top:12px;font-weight:600}\n</style>\n</head>\n<body>\n")
              .Append("<h1>Comparaison avant / après</h1>\n<div class=\"meta\">GamingTweaker ").Append(Echapper(version ?? ""))
              .Append(" · exportée le ").Append(Echapper(date.ToString("dd/MM/yyyy HH:mm", CultureInfo.GetCultureInfo("fr-FR")))).Append("</div>\n");
            var lignes = (comparaison ?? "").Replace("\r\n", "\n").Split('\n');
            bool listeOuverte = false;
            foreach (var brute in lignes)
            {
                var l = brute.Trim();
                if (l.Length == 0) continue;
                var classe = Classe(l);
                if (classe == null)
                {
                    if (listeOuverte) { sb.Append("</ul>\n"); listeOuverte = false; }
                    sb.Append(l.StartsWith("Bilan", StringComparison.Ordinal) ? "<p class=\"bilan\">" : "<p>").Append(Echapper(l)).Append("</p>\n");
                    continue;
                }
                if (!listeOuverte) { sb.Append("<ul>\n"); listeOuverte = true; }
                sb.Append("<li class=\"").Append(classe).Append("\">").Append(Echapper(l)).Append("</li>\n");
            }
            if (listeOuverte) sb.Append("</ul>\n");
            sb.Append("</body>\n</html>\n");
            return sb.ToString();
        }

        /// <summary>Classe CSS d'après le verdict en fin de ligne (« : mieux », « : moins bien », « : stable », éventuellement suivi de « ) ») ; null pour une ligne de texte.</summary>
        public static string Classe(string ligne)
        {
            // Parties : « FPS moyens : 120 → 132 (+10 % : mieux) » ; verdict entre parenthèses.
            ligne = ligne.TrimEnd(')');
            if (ligne.EndsWith(": moins bien", StringComparison.Ordinal)) return "moins";
            if (ligne.EndsWith(": mieux", StringComparison.Ordinal)) return "mieux";
            if (ligne.EndsWith(": stable", StringComparison.Ordinal)) return "stable";
            return null;
        }

        private static string Echapper(string s) { return WebUtility.HtmlEncode(s); }
    }
}
