using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GamingTweaker.Core
{
    public enum DetectState { Applied, NotApplied, Unknown, Detecting }

    public static class Detection
    {
        public static Task<Dictionary<string, DetectState>> RunAsync(IEnumerable<CatalogItem> items)
            => RunAsync(items, TimeSpan.FromSeconds(120));

        /// <summary>Détections réparties en lots, un processus PowerShell par lot, en parallèle. Absente, en erreur ou en délai : Unknown.</summary>
        public static Task<Dictionary<string, DetectState>> RunAsync(IEnumerable<CatalogItem> items, TimeSpan timeout)
        {
            return RunAsync(items, timeout, null);
        }

        /// <param name="auFil">Appelé dès qu'un état est lu (thread quelconque) : l'interface affiche chaque option sans attendre la fin.</param>
        public static Task<Dictionary<string, DetectState>> RunAsync(IEnumerable<CatalogItem> items, TimeSpan timeout, Action<string, DetectState> auFil)
        {
            return RunAsync(items, timeout, auFil, CancellationToken.None);
        }

        /// <summary>Détection annulable : à l'annulation, les PowerShell en cours sont arrêtés et les options non lues restent Unknown.</summary>
        public static Task<Dictionary<string, DetectState>> RunAsync(IEnumerable<CatalogItem> items, CancellationToken ct)
        {
            return RunAsync(items, TimeSpan.FromSeconds(120), null, ct);
        }

        public static Task<Dictionary<string, DetectState>> RunAsync(IEnumerable<CatalogItem> items, TimeSpan timeout, Action<string, DetectState> auFil, CancellationToken ct)
        {
            var list = items.ToList();
            return Task.Run(() => Run(list, timeout, auFil, ct));
        }

        /// <summary>Processus PowerShell en parallèle au plus (un par lot d'au moins 8 options).</summary>
        public static int Paralleles { get { return Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2)); } }

        /// <summary>Répartition en lots : un tour de rôle (les détections lentes, regroupées par menu dans le catalogue, se partagent).</summary>
        public static List<List<CatalogItem>> Lots(IList<CatalogItem> items, int maxLots)
        {
            int n = Math.Max(1, Math.Min(maxLots, (items.Count + 7) / 8));
            var lots = Enumerable.Range(0, n).Select(_ => new List<CatalogItem>()).ToList();
            for (int i = 0; i < items.Count; i++) lots[i % n].Add(items[i]);
            return lots;
        }

        private static Dictionary<string, DetectState> Run(List<CatalogItem> items, TimeSpan timeout, Action<string, DetectState> auFil, CancellationToken ct)
        {
            var res = items.ToDictionary(i => i.Id, i => DetectState.Unknown);
            var withScript = items.Where(i => !string.IsNullOrWhiteSpace(i.Detect)).ToList();
            if (withScript.Count == 0 || ct.IsCancellationRequested) return res;
            // Plusieurs PowerShell en parallèle : une détection lente (applications, fonctionnalités Windows) ne retarde plus toutes les autres.
            var chrono = Stopwatch.StartNew();
            var lots = Lots(withScript, Paralleles);
            Parallel.ForEach(lots, new ParallelOptions { MaxDegreeOfParallelism = Paralleles }, lot => RunLot(lot, timeout, res, auFil, ct));
            lock (res)
            {
                if (withScript.Count > 1)
                    TraceAppli.Ecrire("détection : " + withScript.Count + " option(s) en " + chrono.Elapsed.TotalSeconds.ToString("0.0") + " s (" + lots.Count + " processus) ; inconnues : " + res.Values.Count(v => v == DetectState.Unknown));
                return new Dictionary<string, DetectState>(res);
            }
        }

        private static void RunLot(List<CatalogItem> withScript, TimeSpan timeout, Dictionary<string, DetectState> res, Action<string, DetectState> auFil, CancellationToken ct)
        {
            ScriptVerrouille script = null;
            try
            {
                // Dossier Run protégé ; script verrouillé jusqu'à la fin de PowerShell.
                script = PowerShellLanceur.EcrireScript("detect", BuildScript(withScript));
                var psi = PowerShellLanceur.Creer(PowerShellLanceur.ArgumentsFichier(script.Chemin));
                using (var p = new Process { StartInfo = psi })
                {
                    p.OutputDataReceived += (s, e) =>
                    {
                        if (e.Data == null || !e.Data.StartsWith("##GT|detect|", StringComparison.Ordinal)) return;
                        var parts = e.Data.Split(new[] { '|' }, 4);
                        if (parts.Length < 4) return;
                        DetectState st;
                        lock (res)
                        {
                            if (!res.ContainsKey(parts[2])) return;
                            st = parts[3] == "Applied" ? DetectState.Applied : parts[3] == "NotApplied" ? DetectState.NotApplied : DetectState.Unknown;
                            res[parts[2]] = st;
                        }
                        if (auFil != null) { try { auFil(parts[2], st); } catch (Exception ex) { TraceAppli.Erreur("Détection : suivi de l'avancement", ex); } }
                    };
                    p.ErrorDataReceived += (s, e) => { };
                    p.Start();
                    p.StandardInput.Close();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!AttendreFin(p, timeout, ct))
                    {
                        if (ct.IsCancellationRequested) { TraceAppli.Ecrire("détection : annulée, processus arrêté (" + withScript.Count + " options)"); Kill(p); }
                        else { TraceAppli.Ecrire("détection : délai de " + (int)timeout.TotalSeconds + " s dépassé, processus arrêté (" + withScript.Count + " options)"); Kill(p); }
                    }
                    else PowerShellLanceur.AttendreFlux(p); // vide les flux asynchrones (borné)
                }
            }
            catch (Exception ex) { TraceAppli.Erreur("détection : lancement de PowerShell impossible, ce lot reste Inconnu", ex); }
            finally { if (script != null) script.Dispose(); }
        }

        /// <summary>Vrai si le processus se termine dans le délai ; faux au délai dépassé ou dès l'annulation.</summary>
        private static bool AttendreFin(Process p, TimeSpan timeout, CancellationToken ct)
        {
            if (!ct.CanBeCanceled) return p.WaitForExit((int)timeout.TotalMilliseconds);
            var limite = DateTime.UtcNow + timeout;
            while (!ct.IsCancellationRequested)
            {
                var reste = limite - DateTime.UtcNow;
                if (reste <= TimeSpan.Zero) return false;
                if (p.WaitForExit((int)Math.Min(250, Math.Max(1, reste.TotalMilliseconds)))) return true;
            }
            return false;
        }

        private static string BuildScript(List<CatalogItem> items)
        {
            var sb = new StringBuilder();
            sb.Append(ScriptBuilder.Header("", null, false));
            foreach (var it in items)
            {
                var id = ScriptBuilder.Quote(it.Id);
                sb.Append("try {\r\n$gtOut = @(& {\r\n").Append(it.Detect).Append("\r\n})\r\n");
                sb.Append("$gtLast = if ($gtOut.Count -gt 0) { [string]$gtOut[$gtOut.Count - 1] } else { '' }\r\n");
                sb.Append("if ($gtLast.Trim() -eq 'Applied') { Write-GTEvent 'detect' ").Append(id).Append(" 'Applied' }\r\n");
                sb.Append("elseif ($gtLast.Trim() -eq 'NotApplied') { Write-GTEvent 'detect' ").Append(id).Append(" 'NotApplied' }\r\n");
                sb.Append("else { Write-GTEvent 'detect' ").Append(id).Append(" 'Unknown' }\r\n");
                sb.Append("} catch { Write-GTEvent 'detect' ").Append(id).Append(" 'Unknown' }\r\n");
            }
            return sb.ToString();
        }

        /// <summary>Arrêt après délai : processus et enfants tués, puis flux vidés (au plus 5 s) pour garder les lignes déjà émises.</summary>
        internal static void Kill(Process p) { PowerShellLanceur.Tuer(p); }
    }
}
