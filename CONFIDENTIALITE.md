# Confidentialité

GamingTweaker ne collecte rien : aucune télémétrie, aucune statistique d'utilisation, aucun compte.

## Connexions réseau

L'appli ne se connecte à Internet que dans ces cas, tous visibles :

| Quand | Vers | Ce qui est envoyé |
|---|---|---|
| Au démarrage de l'interface (pas en mode `--silent` ni par la routine planifiée) | `api.github.com` | Une requête anonyme pour connaître la dernière release. Aucun identifiant de la machine ni de l'utilisateur. |
| Clic sur « Mettre à jour » | `github.com` (fichiers des releases) | Le téléchargement de `GamingTweaker.exe` et de sa signature, rien d'autre. |
| Options du menu Mises à jour que vous cochez, et ouverture de leur liste | Windows Update, `winget` (sources de vos applis), site de NVIDIA (recherche du dernier pilote pour votre carte) | Ce que ces outils envoient eux-mêmes ; pour NVIDIA, le modèle de la carte graphique, nécessaire à la recherche du pilote. |
| Options du menu Installation que vous cochez (ou réponses de l'assistant après installation) | `winget` et Microsoft Store ; sinon le site officiel de l'éditeur de chaque appli choisie (lien direct inscrit dans l'appli) | Ce que `winget`, le Store ou le site de l'éditeur reçoivent pour un téléchargement. Rien n'est envoyé sur votre matériel : la détection des marques (carte mère, périphériques USB) reste sur le PC. |
| Bloatware : réinstallation d'une appli lors d'une annulation | Microsoft Store | Ce que le Store envoie pour installer l'appli. |
| « Activer les capteurs » (menu Informations), si vous acceptez l'installation de PawnIO | `winget` (ou la page officielle de PawnIO dans le navigateur) | Ce que `winget` envoie pour télécharger le pilote. |

## Données enregistrées sur le PC

Tout reste sur le PC : profils, journaux d'annulation, rapports de session et `app.log` dans le dossier de données protégé
(`%ProgramFiles%\GamingTweaker`) ; `erreurs.log` et `demarrage.log` dans `%LOCALAPPDATA%\GamingTweaker` ; réglages du compteur dans `compteur.json`.
Ces fichiers ne contiennent pas de donnée personnelle (pas de mot de passe, pas de contenu de fichiers). Ils ne sont envoyés à personne :
c'est vous qui choisissez de les joindre à une demande d'aide.
« Rapport pour le support… » (Historique) les rassemble dans un `.zip` à l'endroit que vous choisissez, avec le nom d'utilisateur, le nom du PC
et le dossier du profil remplacés ; il n'est envoyé à personne, et le bouton « Signaler un problème » ouvre seulement la page GitHub dans votre navigateur.

`GamingTweaker.exe --uninstall --confirm` supprime le dossier de données et la routine planifiée.
