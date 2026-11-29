using System;
using System.Text;
using System.Threading;
using System.Windows.Input;
using GamingTweaker.Core;
using GamingTweaker.Lists;

namespace GamingTweaker.Ui
{
    public class OptionViewModel : ObservableObject
    {
        private readonly Func<OptionViewModel, bool> confirmer;
        private bool isChecked;
        private string etat = "Détection…";

        public OptionViewModel(CatalogItem item, Func<OptionViewModel, bool> confirmer, IListProvider fournisseurListe = null)
        {
            Item = item; this.confirmer = confirmer;
            if (fournisseurListe != null)
            {
                Liste = new ListeSelectionViewModel(fournisseurListe, () => { var h = CocheChanged; if (h != null) h(); });
                // Un élément Risqué demande la même confirmation qu'une option Risqué (ConfirmerElement la remplace par un texte propre à l'élément).
                Liste.ConfirmerRisque = (cle, titre, detail) => ConfirmerElement != null ? ConfirmerElement(this, titre, detail) : (this.confirmer != null && this.confirmer(this));
                BasculerListeCommand = new RelayCommand(_ => { ListeOuverte = !ListeOuverte; });
            }
            NiveauRisque = item.Risque ?? RiskLevel.Sur;
            Risque = NiveauRisque == RiskLevel.Sur ? "Sûr" : NiveauRisque == RiskLevel.Avance ? "Avancé" : "Risqué";
            SearchText = MainViewModel.Normaliser(item.Titre + " " + item.Description + " " + item.Groupe);
            DescriptionCourte = PremierePhrase(item.Description);
            BasculerDetailsCommand = new RelayCommand(_ => { DetailsOuverts = !DetailsOuverts; });
        }

        /// <summary>Première phrase de la description (la suite s'affiche avec « Plus de détails »).</summary>
        internal static string PremierePhrase(string d)
        {
            if (string.IsNullOrWhiteSpace(d)) return "";
            d = d.Trim();
            for (int i = 0; i < d.Length - 2; i++)
            {
                // Fin de phrase : « . » suivi d'un espace puis d'une majuscule (pas « C:\Windows\Prefetch. » au milieu d'un chemin, ni « etc. »).
                if (d[i] == '.' && d[i + 1] == ' ' && char.IsUpper(d[i + 2]) && i >= 20) return d.Substring(0, i + 1);
            }
            return d;
        }

        public CatalogItem Item { get; private set; }

        /// <summary>Choix des éléments (null pour une option sans liste ou sans fournisseur enregistré).</summary>
        public ListeSelectionViewModel Liste { get; private set; }
        public bool ALaListe { get { return Liste != null; } }
        public ICommand BasculerListeCommand { get; private set; }
        private bool listeOuverte;
        public bool ListeOuverte
        {
            get { return listeOuverte; }
            set
            {
                if (!Set(ref listeOuverte, value)) return;
                if (value && Liste != null) { var _ = Liste.ChargerAsync(); }
            }
        }
        public string Id { get { return Item.Id; } }
        public string Titre { get { return Item.Titre; } }
        public string Description { get { return Item.Description; } }
        /// <summary>Première phrase de la description, affichée par défaut pour garder la liste lisible.</summary>
        public string DescriptionCourte { get; private set; }
        /// <summary>Vrai si la description a plus d'une phrase (bouton « Plus de détails »).</summary>
        public bool ADetails { get { return DescriptionCourte != (Item.Description ?? "").Trim(); } }
        private bool detailsOuverts;
        public bool DetailsOuverts
        {
            get { return detailsOuverts; }
            set { if (Set(ref detailsOuverts, value)) { Raise("DescriptionAffichee"); Raise("TexteDetails"); } }
        }
        public string DescriptionAffichee { get { return detailsOuverts || !ADetails ? Description : DescriptionCourte; } }
        public string TexteDetails { get { return detailsOuverts ? "Moins de détails" : "Plus de détails"; } }
        public ICommand BasculerDetailsCommand { get; private set; }
        /// <summary>Action ponctuelle (nettoyage, mises à jour) : état « Fait depuis le démarrage » / « À faire ».</summary>
        public bool Ponctuel { get { return Item.Ponctuel; } }
        /// <summary>Étiquette « Non annulable » : option sans annulation (sauf les actions ponctuelles, où c'est évident).</summary>
        public bool AfficherDefinitif { get { return !Item.Reversible && !Item.Ponctuel; } }
        private string dernierPassage = "";
        /// <summary>« Dernier passage : hier à 21:10 » pour une action ponctuelle déjà lancée ; vide sinon.</summary>
        public string DernierPassage { get { return dernierPassage; } private set { Set(ref dernierPassage, value ?? ""); } }
        public string Groupe { get { return Item.Groupe; } }
        public string Menu { get { return Item.Menu; } }
        public RiskLevel NiveauRisque { get; private set; }
        public string Risque { get; private set; }
        /// <summary>Vrai si « Recommandé » peut cocher l'option : classée Sûr et non exclue par le catalogue.</summary>
        public bool Recommandee { get { return NiveauRisque == RiskLevel.Sur && Item.Recommande; } }
        public bool Reversible { get { return Item.Reversible; } }
        public bool Redemarrage { get { return Item.Redemarrage; } }
        internal string SearchText { get; private set; }
        internal event Action CocheChanged;
        internal bool Confirme { get; set; }
        /// <summary>Confirmation d'un élément Risqué de la liste (option, titre, détail) ; à défaut, la confirmation de l'option est réutilisée.</summary>
        internal Func<OptionViewModel, string, string, bool> ConfirmerElement { get; set; }

        /// <summary>Titre suivi des éléments Risqué choisis (pour la confirmation d'un profil).</summary>
        public string TitreRisque
        {
            get
            {
                var r = Liste == null ? new System.Collections.Generic.List<ListEntry>() : Liste.ElementsRisques();
                return r.Count == 0 ? Titre : Titre + " (" + string.Join(", ", System.Linq.Enumerable.Select(r, x => x.Titre ?? x.Key)) + ")";
            }
        }

        public string Etat { get { return etat; } private set { Set(ref etat, value); } }

        public bool IsChecked
        {
            get { return isChecked; }
            set
            {
                if (value == isChecked) return;
                if (value && NiveauRisque == RiskLevel.Risque && !Confirme)
                {
                    if (confirmer == null || !confirmer(this))
                    {
                        // La case a déjà basculé côté interface : on republie l'ancienne valeur après la mise à jour de la liaison.
                        var ctx = SynchronizationContext.Current;
                        if (ctx != null) ctx.Post(_ => Raise("IsChecked"), null); else Raise("IsChecked");
                        return;
                    }
                    Confirme = true;
                }
                isChecked = value; Raise();
                if (value && Liste != null && Liste.EstVide) Liste.AppliquerDefaut();
                var h = CocheChanged; if (h != null) h();
            }
        }

        /// <summary>Décoche sans confirmation (réinitialisation avant le chargement d'un profil).</summary>
        internal void ForceUnchecked()
        {
            if (!isChecked) return;
            isChecked = false; Raise("IsChecked");
            var h = CocheChanged; if (h != null) h();
        }

        public const string EtatFaitDepuisDemarrage = "Fait depuis le démarrage";
        public const string EtatAFaire = "À faire";
        public const string EtatRienAFaire = "Rien à faire";

        internal void SetEtat(DetectState s) { SetEtat(s, null); }

        /// <summary>
        /// Une action ponctuelle n'est jamais « Déjà appliqué » : « Fait depuis le démarrage » si elle a réussi depuis le dernier démarrage
        /// du PC, « Rien à faire » si la détection ne trouve rien (ex. pas de dossier Windows.old), sinon « À faire ».
        /// </summary>
        internal void SetEtat(DetectState s, DateTime? passage)
        {
            if (Item.Ponctuel)
            {
                DernierPassage = passage.HasValue ? "Dernier passage : " + DerniersPassages.Quand(passage.Value, DateTime.Now) : "";
                if (s == DetectState.Detecting) { Etat = "Détection…"; return; }
                if (passage.HasValue && passage.Value >= DerniersPassages.HeureDemarrage()) Etat = EtatFaitDepuisDemarrage;
                else if (s == DetectState.Applied) Etat = EtatRienAFaire;
                else Etat = EtatAFaire;
                return;
            }
            Etat = s == DetectState.Applied ? "Déjà appliqué" : s == DetectState.NotApplied ? "Non appliqué"
                 : s == DetectState.Detecting ? "Détection…" : "Inconnu";
        }

        public string TexteConfirmation
        {
            get
            {
                var sb = new StringBuilder();
                sb.Append(Titre).Append("\r\n\r\n").Append(Description).Append("\r\n\r\n");
                sb.Append("Cette option est classée Risqué : ");
                sb.Append(Reversible
                    ? "elle modifie des réglages sensibles du système. Elle peut être annulée depuis l'historique."
                    : "son effet est définitif et ne peut pas être annulé.");
                sb.Append("\r\n\r\nLa cocher quand même ?");
                return sb.ToString();
            }
        }
    }
}
