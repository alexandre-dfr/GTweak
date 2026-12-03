using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace GamingTweaker.Core
{
    public class RunRequest
    {
        public Selection Selection { get; set; } = new Selection();
        public bool Silent { get; set; }
        /// <summary>Appelée (mode interactif) quand le point de restauration est impossible ; renvoie vrai pour continuer.</summary>
        public Func<string, bool> ConfirmSansPointDeRestauration { get; set; }
        public IReadOnlyList<CatalogItem> CatalogItems { get; set; } = new List<CatalogItem>();
        public MachineFacts Facts { get; set; } = new MachineFacts();
        public DataPaths Paths { get; set; }
        /// <summary>Avertissements déjà connus de l'appelant (profil : options inconnues ou incompatibles).</summary>
        public List<string> Avertissements { get; set; } = new List<string>();
    }

    public class SessionReport
    {
        public string SessionDir { get; set; }
        public List<ItemOutcome> Items { get; set; } = new List<ItemOutcome>();
        public List<string> Retablies { get; set; } = new List<string>();
        public List<string> Avertissements { get; set; } = new List<string>();
        public bool RedemarrageRequis { get; set; }
        /// <summary>0 : tout est Ok/AlreadyApplied/Skipped ; 1 : au moins un échec ; 2 : exécution impossible.</summary>
        public int ExitCode { get; set; }
    }

    /// <summary>Dernière session de la routine planifiée terminée en échec (pas encore signalée).</summary>
    public class RoutineEnEchec
    {
        public string SessionDir { get; set; }
        public DateTime Debut { get; set; }
        public int Echecs { get; set; }
        public bool Interrompue { get; set; }
    }

    public class SessionInterrompue
    {
        public string SessionDir { get; set; }
        public DateTime Debut { get; set; }
    }

    public class RunPipeline
    {
        private readonly IRestorePoint restorePoint;
        private readonly Func<bool> sameUserAsDesktop;

        private readonly string lockName;

        /// <summary>Lecture de la stratégie d'exécution PowerShell imposée (remplaçable par les tests).</summary>
        internal Func<string> BlocageScripts { get; set; } = StrategiePowerShell.Detecter;

        public RunPipeline(IRestorePoint restorePoint, Func<bool> sameUserAsDesktop, string lockName = null)
        {
            this.lockName = lockName;
            this.restorePoint = restorePoint;
            this.sameUserAsDesktop = sameUserAsDesktop;
        }

        private class SessionState
        {
            [JsonProperty("etat")] public string Etat { get; set; }
            [JsonProperty("debut")] public string Debut { get; set; }
            [JsonProperty("fin", NullValueHandling = NullValueHandling.Ignore)] public string Fin { get; set; }
            /// <summary>Vrai pour une session de la routine planifiée (--silent) ; absent sinon.</summary>
            [JsonProperty("routine", NullValueHandling = NullValueHandling.Ignore)] public bool? Routine { get; set; }
            /// <summary>Code de sortie de la session terminée (0 : tout appliqué ou ignoré ; 1 : au moins un échec).</summary>
            [JsonProperty("code", NullValueHandling = NullValueHandling.Ignore)] public int? Code { get; set; }
        }

        private const string Format = "yyyy-MM-ddTHH:mm:ss";

        /// <summary>Ligne de progression pendant la création du point de restauration (testée).</summary>
        public static string TexteAttentePoint(TimeSpan ecoule)
        {
            return "Point de restauration toujours en cours (" + DureeTexte(ecoule) + " écoulées, 10 min au plus)…";
        }

        /// <summary>« 45 s », « 2 min », « 2 min 30 s ».</summary>
        public static string DureeTexte(TimeSpan d)
        {
            var total = (int)Math.Max(0, Math.Round(d.TotalSeconds));
            int min = total / 60, sec = total % 60;
            if (min == 0) return sec + " s";
            return sec == 0 ? min + " min" : min + " min " + sec + " s";
        }

        public async Task<SessionReport> ExecuteAsync(RunRequest req, IProgress<string> log, CancellationToken ct)
        {
            var report = new SessionReport();
            report.Avertissements.AddRange(req.Avertissements ?? new List<string>());
            // Verrou d'instance : couvre l'interface et la routine ; pris avant tout effet (point de restauration, session).
            using (var verrou = SingleInstance.TryAcquire(lockName))
            {
                if (verrou == null)
                {
                    report.Avertissements.Add("Une autre exécution de GamingTweaker est en cours.");
                    report.ExitCode = 2;
                    return report;
                }
                return await ExecuteLocked(req, log, ct, report);
            }
        }

        private async Task<SessionReport> ExecuteLocked(RunRequest req, IProgress<string> log, CancellationToken ct, SessionReport report)
        {
            var selected = req.CatalogItems.Where(i => req.Selection.OptionIds.Contains(i.Id)).ToList();

            // 1. Point de restauration : option réversible, ou option non réversible qui le demande (pilote, mises à jour de Windows).
            if (selected.Any(i => i.Reversible || i.PointRestauration))
            {
                // Le cliché peut durer plusieurs minutes : la fenêtre d'exécution l'indique au lieu de paraître figée.
                if (log != null) log.Report("Création du point de restauration (peut prendre plusieurs minutes)…");
                RestorePointResult rp;
                // Toutes les 30 s, le temps écoulé : l'utilisateur voit que la création avance (jusqu'à 10 min).
                var debutPoint = DateTime.UtcNow;
                // Un rappel du minuteur peut partir pendant ou juste après sa libération : le drapeau empêche une ligne « toujours en cours »
                // après la fin de la création.
                var pointTermine = 0;
                using (log == null ? null : new Timer(_ => { if (Volatile.Read(ref pointTermine) == 0) log.Report(TexteAttentePoint(DateTime.UtcNow - debutPoint)); }, null, 30000, 30000))
                {
                    try { rp = await CreerPointAsync("GamingTweaker " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), ct).ConfigureAwait(false); }
                    finally { Volatile.Write(ref pointTermine, 1); }
                }
                if (rp == null && ct.IsCancellationRequested)
                {
                    // Annulé pendant la création : rien n'a été modifié. Windows peut terminer le point en arrière-plan, sans conséquence.
                    report.Avertissements.Add("Exécution annulée pendant la création du point de restauration : aucune option n'a été appliquée (Windows peut terminer le point en arrière-plan).");
                    TraceAppli.Ecrire("exécution annulée pendant la création du point de restauration");
                    foreach (var it in selected) report.Items.Add(new ItemOutcome { Id = it.Id, Status = OutcomeStatus.Skipped, Message = "annulé" });
                    report.ExitCode = 2;
                    return report;
                }
                if (log != null && rp != null && rp.Created)
                    log.Report("Point de restauration créé (" + DureeTexte(DateTime.UtcNow - debutPoint) + ").");
                if (rp != null && rp.Created && !string.IsNullOrEmpty(rp.Note)) report.Avertissements.Add(rp.Note);
                if (rp == null || !rp.Created)
                {
                    var msg = rp == null || string.IsNullOrEmpty(rp.Message) ? "Point de restauration impossible." : rp.Message;
                    bool continuer = req.Silent || (req.ConfirmSansPointDeRestauration != null && req.ConfirmSansPointDeRestauration(msg));
                    report.Avertissements.Add(msg + (continuer ? " Exécution sans point de restauration." : " Exécution annulée."));
                    if (!continuer) { report.ExitCode = 2; return report; }
                }
            }

            // 2. Dossier de session, état Running.
            var debut = DateTime.Now;
            report.SessionDir = CreateSessionDir(req.Paths.SessionsDir, debut);
            var debutTxt = debut.ToString(Format, CultureInfo.InvariantCulture);
            WriteState(report.SessionDir, new SessionState { Etat = "Running", Debut = debutTxt, Routine = req.Silent ? true : (bool?)null });
            TraceAppli.Ecrire("session " + Path.GetFileName(report.SessionDir) + (req.Silent ? " (routine)" : "") + " : " + selected.Count + " option(s) : " + string.Join(", ", selected.Select(i => i.Id)));
            var logFile = Path.Combine(report.SessionDir, "log.txt");
            var logLock = new object();
            Action<string> write = line =>
            {
                lock (logLock) { try { File.AppendAllText(logFile, line + "\r\n", new UTF8Encoding(true)); } catch (IOException) { } }
                if (log != null) log.Report(line);
            };

            var outcomes = new Dictionary<string, ItemOutcome>(StringComparer.Ordinal);
            var lastApplied = LoadLastApplied(req.Paths.MachineDir);
            var toRun = new List<CatalogItem>();
            bool echec = false;

            try
            {
                // 3. Élévation : sous un autre compte, HKCU n'est pas celui de l'utilisateur.
                var aExecuter = new List<CatalogItem>();
                bool memeUtilisateur = sameUserAsDesktop == null || sameUserAsDesktop();
                if (!memeUtilisateur)
                    report.Avertissements.Add("GamingTweaker tourne sous un autre compte que celui du bureau (ou le bureau n'est pas identifiable) : les options qui modifient l'utilisateur courant (HKCU) sont ignorées.");
                foreach (var it in selected)
                {
                    if (!memeUtilisateur && it.Hkcu)
                        outcomes[it.Id] = new ItemOutcome { Id = it.Id, Status = OutcomeStatus.Skipped, Message = "ignorée : exécution sous un autre compte que celui du bureau (réglage propre à l'utilisateur)" };
                    else aExecuter.Add(it);
                }

                // Stratégie de groupe qui bloque les scripts : les échecs qui suivent sont expliqués en tête du rapport.
                var blocage = BlocageScripts();
                if (!string.IsNullOrEmpty(blocage))
                {
                    report.Avertissements.Add(StrategiePowerShell.Bandeau(blocage));
                    TraceAppli.Ecrire("stratégie d'exécution PowerShell bloquante : " + blocage);
                }

                // 4. Détection préalable.
                write("Détection préalable de " + aExecuter.Count + " option(s)...");
                var pre = aExecuter.Count == 0 || ct.IsCancellationRequested ? new Dictionary<string, DetectState>() : await Detection.RunAsync(aExecuter, ct);
                foreach (var it in aExecuter)
                {
                    DetectState st;
                    if (!pre.TryGetValue(it.Id, out st)) st = DetectState.Unknown;
                    if (it.Reversible && st == DetectState.Applied)
                    {
                        outcomes[it.Id] = new ItemOutcome { Id = it.Id, Status = OutcomeStatus.AlreadyApplied, Message = "déjà appliquée" };
                        continue;
                    }
                    if (it.Reversible && st == DetectState.NotApplied && lastApplied.Contains(it.Id))
                        report.Retablies.Add(it.Id);
                    toRun.Add(it);
                }

                // 5. Exécution.
                if (toRun.Count > 0 && !ct.IsCancellationRequested)
                {
                    var delais = toRun.ToDictionary(i => i.Id, i => i.DelaiSec > 0 ? i.DelaiSec : 300);
                    var script = ScriptBuilder.Build(toRun, req.Selection, Path.Combine(report.SessionDir, "journal.jsonl"), req.Paths.QuarantineDir);
                    var res = await Runner.RunAsync(script, write, ct, id => delais.ContainsKey(id) ? delais[id] : 300);
                    foreach (var o in res.Items) outcomes[o.Id] = o;
                }
                else if (toRun.Count > 0)
                {
                    foreach (var it in toRun) outcomes[it.Id] = new ItemOutcome { Id = it.Id, Status = OutcomeStatus.Skipped, Message = "annulé" };
                }

                // 6. Redétection : une option réversible « Ok » que la détection ne confirme pas est signalée.
                var okRev = toRun.Where(i => i.Reversible && outcomes.ContainsKey(i.Id) && outcomes[i.Id].Status == OutcomeStatus.Ok).ToList();
                // Après une annulation, la vérification est sautée : l'utilisateur n'attend pas jusqu'à 2 min une détection dont il n'a plus besoin.
                if (okRev.Count > 0 && !ct.IsCancellationRequested)
                {
                    var post = await Detection.RunAsync(okRev, ct);
                    foreach (var it in okRev)
                        if (post[it.Id] == DetectState.NotApplied)
                            report.Avertissements.Add(it.Titre + " (" + it.Id + ") : appliquée sans erreur, mais la détection ne la confirme pas.");
                }
            }
            catch (Exception ex)
            {
                echec = true;
                TraceAppli.Erreur("exécution : erreur interne", ex);
                report.Avertissements.Add("Erreur inattendue pendant l'exécution : " + ex.Message);
                foreach (var it in selected)
                    if (!outcomes.ContainsKey(it.Id))
                        outcomes[it.Id] = new ItemOutcome { Id = it.Id, Status = OutcomeStatus.Failed, Message = "non exécutée : erreur interne (" + ex.Message + ")" };
            }

            // 7. Bilan : toujours écrit, même après une erreur.
            report.Items = selected.Where(i => outcomes.ContainsKey(i.Id)).Select(i => outcomes[i.Id]).ToList();
            // Erreur globale sans identifiant (PowerShell n'a rien produit).
            report.Items.AddRange(outcomes.Values.Where(o => !selected.Any(i => i.Id == o.Id)));
            report.RedemarrageRequis = selected.Any(i => i.Redemarrage && outcomes.ContainsKey(i.Id) && outcomes[i.Id].Status == OutcomeStatus.Ok);
            report.ExitCode = echec || report.Items.Any(i => i.Status == OutcomeStatus.Failed) ? 1 : 0;

            var okIds = report.Items.Where(i => i.Status == OutcomeStatus.Ok).Select(i => i.Id);
            SaveLastApplied(req.Paths.MachineDir, lastApplied.Union(okIds).OrderBy(x => x, StringComparer.Ordinal));
            // Actions ponctuelles (nettoyage, mises à jour) : date du passage, pour « Fait depuis le démarrage » / « À faire ».
            var ponctuelles = new HashSet<string>(selected.Where(i => i.Ponctuel).Select(i => i.Id), StringComparer.Ordinal);
            DerniersPassages.Noter(req.Paths.MachineDir, okIds.Where(ponctuelles.Contains), DateTime.Now);
            try { WriteReports(report, selected, debut); }
            catch (Exception ex) { report.Avertissements.Add("Rapport non écrit : " + ex.Message); }
            TraceAppli.Ecrire("session " + Path.GetFileName(report.SessionDir) + " terminée : code " + report.ExitCode + ", "
                + report.Items.Count(i => i.Status == OutcomeStatus.Ok) + " appliquée(s), " + report.Items.Count(i => i.Status == OutcomeStatus.Failed) + " échec(s)"
                + (report.Avertissements.Count > 0 ? " ; avertissements : " + string.Join(" | ", report.Avertissements) : ""));
            WriteState(report.SessionDir, new SessionState
            {
                Etat = echec ? "Failed" : "Done",
                Debut = debutTxt,
                Fin = DateTime.Now.ToString(Format, CultureInfo.InvariantCulture),
                Routine = req.Silent ? true : (bool?)null,
                Code = report.ExitCode,
            });
            return report;
        }

        /// <summary>
        /// Création du point de restauration sur un thread à part : une annulation rend la main tout de suite (null), sans attendre
        /// la fin du cliché, que Windows poursuit seul (la création n'a aucun effet sur les options).
        /// </summary>
        private async Task<RestorePointResult> CreerPointAsync(string description, CancellationToken ct)
        {
            var creation = Task.Run(() => restorePoint.TryCreate(description));
            if (!ct.CanBeCanceled) return await creation.ConfigureAwait(false);
            var annulation = new TaskCompletionSource<bool>();
            using (ct.Register(() => annulation.TrySetResult(true)))
            {
                var premiere = await Task.WhenAny(creation, annulation.Task).ConfigureAwait(false);
                if (premiere == creation) return await creation.ConfigureAwait(false);
            }
            // Le résultat (ou l'erreur) de la création abandonnée est observé pour ne pas lever d'exception non observée.
            var _ = creation.ContinueWith(t => { var e = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            return null;
        }

        /// <summary>Dernière session restée à l'état Running (arrêt brutal, coupure) ou Failed (erreur interne), ou null.</summary>
        public static SessionInterrompue FindInterrupted(string machineDir)
        {
            var dir = Path.Combine(machineDir ?? "", "Sessions");
            if (!Directory.Exists(dir)) return null;
            foreach (var d in Directory.GetDirectories(dir).OrderByDescending(x => Path.GetFileName(x), StringComparer.Ordinal))
            {
                try
                {
                    var f = Path.Combine(d, "state.json");
                    if (!File.Exists(f)) continue;
                    var st = JsonConvert.DeserializeObject<SessionState>(File.ReadAllText(f, Encoding.UTF8), new JsonSerializerSettings { DateParseHandling = DateParseHandling.None });
                    if (st == null || (st.Etat != "Running" && st.Etat != "Failed")) continue;
                    DateTime debut;
                    if (!DateTime.TryParseExact(st.Debut ?? "", Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out debut)) debut = Directory.GetCreationTime(d);
                    return new SessionInterrompue { SessionDir = d, Debut = debut };
                }
                catch (Exception ex) { TraceAppli.Erreur("Session interrompue : état illisible", ex); /* état illisible : ignoré */ }
            }
            return null;
        }

        /// <summary>Fichier du dossier machine : nom de la dernière session de routine en échec déjà signalée (signalée une seule fois).</summary>
        public const string FichierRoutineSignalee = "routine-signalee.txt";

        /// <summary>
        /// Dernière session de la routine planifiée, si elle s'est terminée avec au moins un échec (code 1) ou interrompue, et n'a pas
        /// encore été signalée ; sinon null. Seule la plus récente des sessions de routine compte : une routine réussie depuis efface l'alerte.
        /// </summary>
        public static RoutineEnEchec DerniereRoutineEnEchec(string machineDir)
        {
            var dir = Path.Combine(machineDir ?? "", "Sessions");
            if (!Directory.Exists(dir)) return null;
            string signalee = null;
            try { var f = Path.Combine(machineDir, FichierRoutineSignalee); if (File.Exists(f)) signalee = File.ReadAllText(f, Encoding.UTF8).Trim(); }
            catch (Exception ex) { TraceAppli.Erreur("routine signalée : fichier illisible", ex); }
            foreach (var d in Directory.GetDirectories(dir).OrderByDescending(x => Path.GetFileName(x), StringComparer.Ordinal))
            {
                SessionState st;
                try
                {
                    var f = Path.Combine(d, "state.json");
                    if (!File.Exists(f)) continue;
                    st = JsonConvert.DeserializeObject<SessionState>(File.ReadAllText(f, Encoding.UTF8), new JsonSerializerSettings { DateParseHandling = DateParseHandling.None });
                }
                catch (Exception ex) { TraceAppli.Erreur("routine : état illisible", ex); continue; }
                if (st == null || st.Routine != true) continue;
                // Routine la plus récente : réussie, ou déjà signalée, rien à dire.
                bool enEchec = st.Etat == "Failed" || st.Etat == "Running" || (st.Code.HasValue && st.Code.Value != 0);
                if (!enEchec || string.Equals(Path.GetFileName(d), signalee, StringComparison.OrdinalIgnoreCase)) return null;
                DateTime debut;
                if (!DateTime.TryParseExact(st.Debut ?? "", Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out debut)) debut = Directory.GetCreationTime(d);
                int echecs = 0;
                try
                {
                    var rf = Path.Combine(d, "report.json");
                    if (File.Exists(rf))
                    {
                        var r = JsonConvert.DeserializeObject<SessionReport>(File.ReadAllText(rf, Encoding.UTF8), new StringEnumConverter());
                        if (r != null) echecs = r.Items.Count(i => i.Status == OutcomeStatus.Failed);
                    }
                }
                catch (Exception ex) { TraceAppli.Erreur("routine : rapport illisible", ex); }
                return new RoutineEnEchec { SessionDir = d, Debut = debut, Echecs = echecs, Interrompue = st.Etat != "Done" };
            }
            return null;
        }

        /// <summary>Note la session comme signalée : l'alerte ne revient pas au prochain démarrage. Non bloquant.</summary>
        public static void MarquerRoutineSignalee(string machineDir, string sessionDir)
        {
            try { File.WriteAllText(Path.Combine(machineDir, FichierRoutineSignalee), Path.GetFileName(sessionDir ?? ""), new UTF8Encoding(false)); }
            catch (Exception ex) { TraceAppli.Erreur("routine signalée : écriture", ex); }
        }

        /// <summary>Texte du bandeau de l'accueil (testé).</summary>
        public static string TexteRoutineEnEchec(RoutineEnEchec r)
        {
            if (r == null) return "";
            var quand = r.Debut.ToString("dd/MM/yyyy à HH:mm", CultureInfo.GetCultureInfo("fr-FR"));
            var quoi = r.Interrompue ? "s'est arrêtée avant la fin"
                : r.Echecs > 0 ? "a terminé avec " + r.Echecs + " option(s) en échec"
                : "a terminé avec une erreur";
            return "La routine planifiée du " + quand + " " + quoi + " : voir Historique > Sessions.";
        }

        private static string CreateSessionDir(string sessionsDir, DateTime debut)
        {
            var baseName = debut.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var dir = Path.Combine(sessionsDir, baseName);
            for (int n = 2; Directory.Exists(dir); n++) dir = Path.Combine(sessionsDir, baseName + "-" + n);
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void WriteState(string sessionDir, SessionState st)
        {
            AtomicWrite(Path.Combine(sessionDir, "state.json"), JsonConvert.SerializeObject(st, Formatting.Indented));
        }

        /// <summary>Écrit dans un fichier temporaire puis remplace la cible (File.Replace), sans jamais la supprimer d'abord.</summary>
        private static void AtomicWrite(string path, string text)
        {
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        private static HashSet<string> LoadLastApplied(string machineDir)
        {
            try
            {
                var f = Path.Combine(machineDir, "last-applied.json");
                if (File.Exists(f))
                    return new HashSet<string>(JsonConvert.DeserializeObject<List<string>>(File.ReadAllText(f, Encoding.UTF8)) ?? new List<string>(), StringComparer.Ordinal);
            }
            catch (Exception ex) { TraceAppli.Erreur("Dernières applications : fichier illisible", ex); /* fichier corrompu : repart de zéro */ }
            return new HashSet<string>(StringComparer.Ordinal);
        }

        private static void SaveLastApplied(string machineDir, IEnumerable<string> ids)
        {
            try
            {
                Directory.CreateDirectory(machineDir);
                AtomicWrite(Path.Combine(machineDir, "last-applied.json"), JsonConvert.SerializeObject(ids.ToList(), Formatting.Indented));
            }
            catch (Exception ex) { TraceAppli.Erreur("Dernières applications : enregistrement", ex); /* non bloquant */ }
        }

        private static string VersionOutil()
        {
            try { return VersionAppli.Texte; } catch (Exception) { return "?"; }
        }

        private static string BuildWindows() { return PaquetSupport.BuildWindows(); }

        private static string Libelle(OutcomeStatus s)
        {
            switch (s)
            {
                case OutcomeStatus.Ok: return "Appliquée";
                case OutcomeStatus.Failed: return "ÉCHEC";
                case OutcomeStatus.Skipped: return "Ignorée";
                default: return "Déjà appliquée";
            }
        }

        private static void WriteReports(SessionReport r, List<CatalogItem> selected, DateTime debut)
        {
            File.WriteAllText(Path.Combine(r.SessionDir, "report.json"),
                JsonConvert.SerializeObject(r, Formatting.Indented, new StringEnumConverter()), new UTF8Encoding(false));

            var titres = selected.ToDictionary(i => i.Id, i => i.Titre ?? i.Id);
            var sb = new StringBuilder();
            sb.AppendLine("GamingTweaker - rapport du " + debut.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture));
            sb.AppendLine("Version " + VersionOutil() + " ; Windows build " + BuildWindows() + " (pour le support)");
            sb.AppendLine();
            foreach (var i in r.Items)
            {
                string t;
                sb.Append("[" + Libelle(i.Status) + "] " + (titres.TryGetValue(i.Id, out t) ? t + " (" + i.Id + ")" : i.Id));
                if (!string.IsNullOrEmpty(i.Message)) sb.Append(" : " + i.Message);
                sb.AppendLine();
            }
            if (r.Retablies.Count > 0)
            {
                sb.AppendLine().AppendLine("Options rétablies par Windows depuis la dernière exécution (réappliquées) :");
                foreach (var id in r.Retablies) sb.AppendLine("  - " + id);
            }
            if (r.Avertissements.Count > 0)
            {
                sb.AppendLine().AppendLine("Avertissements :");
                foreach (var w in r.Avertissements) sb.AppendLine("  - " + w);
            }
            if (r.RedemarrageRequis) sb.AppendLine().AppendLine("Un redémarrage est nécessaire pour terminer l'application de certaines options.");
            sb.AppendLine().AppendLine("Les options annulées ensuite depuis l'historique restent listées dans les exécutions précédentes ; ce rapport décrit uniquement cette session.");
            sb.AppendLine("Code de sortie : " + r.ExitCode);
            File.WriteAllText(Path.Combine(r.SessionDir, "report.txt"), sb.ToString(), new UTF8Encoding(true));
        }
    }
}
