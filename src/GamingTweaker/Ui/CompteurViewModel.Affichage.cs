using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using GamingTweaker.Core;

namespace GamingTweaker.Ui
{
    /// <summary>Compteur en jeu : valeurs affichées par la surimpression (textes, courbe des FPS, couleurs).</summary>
    public partial class CompteurViewModel
    {
        // ---------- Valeurs affichées ----------

        private string texteFps = "—", texteDetails = "", texteProcessus = "", texteCpu = "", texteGpu = "", texteRam = "";
        private PointCollection points = new PointCollection();

        public string TexteFps { get { return texteFps; } private set { Set(ref texteFps, value); } }
        public string TexteDetails { get { return texteDetails; } private set { Set(ref texteDetails, value); } }
        public string TexteProcessus { get { return texteProcessus; } private set { Set(ref texteProcessus, value); } }
        public string TexteCpu { get { return texteCpu; } private set { Set(ref texteCpu, value); } }
        public string TexteGpu { get { return texteGpu; } private set { Set(ref texteGpu, value); } }
        public string TexteRam { get { return texteRam; } private set { Set(ref texteRam, value); } }
        public PointCollection PointsCourbe { get { return points; } private set { points = value; Raise(); } }
        public bool AfficherCourbe { get { return config.Fps && config.Courbe; } }
        public bool AfficherCharge { get { return config.Cpu || config.Gpu || config.Ram; } }
        public double Echelle { get { return config.EchelleEffective; } }

        public Brush BrosseTexte { get { return Brosse(ElementCompteur.Tout); } }
        public Brush BrosseFps { get { return Brosse(ElementCompteur.Fps); } }
        public Brush BrosseDetails { get { return Brosse(ElementCompteur.Details); } }
        public Brush BrosseCourbe { get { return Brosse(ElementCompteur.Courbe); } }
        public Brush BrosseCpu { get { return Brosse(ElementCompteur.Cpu); } }
        public Brush BrosseGpu { get { return Brosse(ElementCompteur.Gpu); } }
        public Brush BrosseRam { get { return Brosse(ElementCompteur.Ram); } }

        private Brush Brosse(ElementCompteur e)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(config.CouleurDe(e)));
            b.Freeze(); return b;
        }

        public Brush BrosseFond
        {
            get
            {
                var b = new SolidColorBrush(Color.FromArgb((byte)Math.Round(config.OpaciteFond * 255), 0x10, 0x10, 0x14));
                b.Freeze(); return b;
            }
        }

        /// <summary>Met à jour les textes et la courbe à partir d'un relevé (appelé par le minuteur ; public pour les tests).</summary>
        public void Rafraichir(ReleveCompteur r)
        {
            if (r == null) return;
            var m = r.Images;
            TexteFps = m == null ? "—" : Math.Round(m.Fps).ToString("0", Fr);
            // Largeurs fixes (police à chasse fixe) : le compteur ne « danse » pas quand les chiffres changent.
            TexteDetails = m == null ? "" : m.TempsImageMs.ToString("0.0", Fr).PadLeft(5) + " ms" + (m.UnPourcentBas.HasValue ? "  ·  1% bas " + Math.Round(m.UnPourcentBas.Value).ToString("0", Fr).PadLeft(3) : "");
            TexteProcessus = m == null ? (string.IsNullOrEmpty(r.Processus) ? "" : r.Processus + " : aucune image")
                           : r.Processus + (string.IsNullOrEmpty(m.Source) ? "" : " · " + m.Source);
            var c = r.Charge ?? new ChargeSysteme();
            TexteCpu = Pourcent("CPU", c.Cpu) + (config.TempCpu ? (c.AntiTricheCpu != null && !c.TempCpu.HasValue ? "   AC °C" : Temperature(c.TempCpu)) : "");
            TexteGpu = Pourcent("GPU", c.Gpu) + (config.TempGpu ? Temperature(c.TempGpu) : "");
            TexteRam = Pourcent("RAM", c.Ram) + (c.Ram.HasValue && c.RamTotaleGo > 0 ? "  " + c.RamUtiliseeGo.ToString("0.0", Fr) + "/" + c.RamTotaleGo.ToString("0", Fr) + " Go" : "");

            historique.Add(m == null ? double.NaN : m.Fps);
            var max = config.DureeCourbe * RelevesParSeconde;
            if (historique.Count > CompteurConfig.DureesCourbe.Max() * RelevesParSeconde) historique.RemoveAt(0);
            PointsCourbe = CalculerCourbe(historique.Skip(Math.Max(0, historique.Count - max)).ToList(), max);
            Raise("Erreur");
        }

        private static string Temperature(double? t) { return "  " + (t.HasValue ? Math.Round(t.Value).ToString("0", Fr).PadLeft(3) + " °C" : "  — °C"); }

        private static string Pourcent(string nom, double? v) { return nom + " " + (v.HasValue ? Math.Round(v.Value).ToString("0", Fr).PadLeft(3) + " %" : "  —  "); }

        /// <summary>
        /// Points de la courbe des FPS : les valeurs les plus récentes à droite, sur <paramref name="capacite"/> relevés ;
        /// l'échelle va de 0 au plus haut FPS de la période (au moins 60). Un relevé sans image vaut 0.
        /// </summary>
        public static PointCollection CalculerCourbe(IReadOnlyList<double> valeurs, int capacite)
        {
            var pc = new PointCollection();
            if (valeurs.Count == 0 || capacite < 2) { pc.Freeze(); return pc; }
            var haut = Math.Max(60, valeurs.Where(v => !double.IsNaN(v)).DefaultIfEmpty(0).Max() * 1.1);
            var pas = LargeurCourbe / (capacite - 1);
            var debut = capacite - valeurs.Count;
            for (int i = 0; i < valeurs.Count; i++)
            {
                var v = double.IsNaN(valeurs[i]) ? 0 : valeurs[i];
                pc.Add(new Point((debut + i) * pas, HauteurCourbe - Math.Min(1, v / haut) * HauteurCourbe));
            }
            pc.Freeze();
            return pc;
        }
    }
}
