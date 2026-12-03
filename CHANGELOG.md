# Nouveautés

Changements visibles pour l'utilisateur, version par version. La section d'une version est reprise dans les notes de sa release GitHub, ouvertes par le bouton « Nouveautés » de l'appli.

Pour publier une version : renommez « Non publié » en `[X.Y.Z] - AAAA-MM-JJ`, mettez la même `<Version>` dans `src/GamingTweaker/GamingTweaker.csproj`, puis fusionnez dans `main`. Un test vérifie que la version du projet a sa section.

## [Non publié]

### Ajouts

- Historique > Mesures : « Exporter… » enregistre la comparaison avant / après (relevés ou parties) en page HTML, à garder ou à partager.
- Importer un profil : la liste des options qu'il coche en plus et décoche est affichée avant l'import (rien n'est importé sur « Non »).
- Raccourcis clavier : Ctrl+Entrée ouvre l'Aperçu, Ctrl+S enregistre la sélection en profil, Ctrl+O importe un profil.
- Routine planifiée terminée en échec ou interrompue : signalée une fois dans le bandeau de l'accueil, avec le nombre d'options en échec.
- Historique > « Rapport pour le support… » : un .zip des journaux et des 3 dernières sessions, nom d'utilisateur et nom du PC masqués, rien n'est envoyé.
- Ligne de commande : `--profile <fichier> --dry-run` affiche ce que ferait la routine, sans rien modifier.
- Diagnostic : pilote graphique ancien, la mise à jour NVIDIA est cochée ou la page des pilotes AMD / Intel s'ouvre ; disque presque plein, les nettoyages Sûr sont cochés.
- Mesures en jeu : l'effet d'une session (partie avant / après) s'affiche dans son rapport, avec un rappel après LANCER.
- Stratégie de groupe qui bloque les scripts PowerShell : signalée au démarrage et en tête du rapport.
- PC géré par une organisation (domaine Active Directory, Microsoft Entra ID, gestion des appareils MDM) : bandeau d'avertissement au démarrage, mention dans le résumé du PC, confirmation avant de planifier une routine.
- Mise à jour intégrée : l'avancement du téléchargement est affiché (Mo reçus, pourcentage).
- Menu Installation : launchers, logiciels des marques, applications et composants, avec l'assistant après installation de Windows.
- Bloatware : WhatsApp, LinkedIn, Adobe Express et les autres applis promues de Windows 11.
- Nettoyage et mises à jour : état « Fait depuis le démarrage » ou « À faire ».
- Exécution : progression réelle (« Option 3 sur 12 »), options déjà en place signalées dans l'aperçu, options appliquées décochées après LANCER.

### Corrections

- Démarrage refusé (« Le dossier de données … n'est pas sûr : propriétaire non fiable … Run\WinGet ») après une installation par winget : winget crée son dossier temporaire au nom de l'utilisateur. Ce dossier ne bloque plus le démarrage, et l'utilisateur n'a plus aucun droit dessus, comme sur tout le dossier de données (entrée OWNER RIGHTS en lecture seule).
- Installation du pilote NVIDIA et désinstallation de OneDrive limitées à 15 min comme les autres installateurs (elles attendaient aussi chaque processus enfant resté ouvert).
- Fin d'exécution : un programme lancé par une option qui garde la sortie ouverte ne fige plus la fenêtre d'exécution.
- Démarrage : un service WMI qui ne répond plus ne bloque plus l'ouverture (15 s au plus, valeurs inconnues à la place).
- Point de restauration : plus de ligne « toujours en cours » après la fin de sa création.
- Annuler pendant la création du point de restauration rend la main tout de suite (sans rien appliquer) au lieu d'attendre jusqu'à 10 min ; une annulation n'attend plus la détection.
- Ajout de jeux au Mode Jeu automatique et mise à jour intégrée : une erreur inattendue s'affiche en message au lieu du rapport d'erreur.
- Mise à jour intégrée : une connexion bloquée est arrêtée après 60 s sans données, une connexion lente qui avance va au bout.
- Pilote NVIDIA : la cause d'un échec de recherche est indiquée (site injoignable, GPU inconnu, branche absente), noms de GPU de portable reconnus.
- Veille USB et réseau, faible latence NVIDIA, point de restauration.

### Avertissements

- Installation de PawnIO (températures du processeur) : prévient que la cohabitation avec les anti-triche noyau (Vanguard, FACEIT, EAC, BattlEye, Javelin) n'est pas vérifiée.
- « Accès des applis aux données personnelles bloqué » : prévient que l'effet sur l'installation des jeux Game Pass n'est pas vérifié.

## [0.9.3] - 2026-11-24

### Ajouts

- Historique > Mesures : mesure d'une partie (FPS, 1 % bas) avant et après les réglages.
- Compteur : alerte quand des réglages ont été rétablis ; température du processeur suspendue pendant un anti-triche.
- Désinstallation depuis l'Historique, avec « Tout restaurer » proposé avant de supprimer les journaux.
- Noms pour les lecteurs d'écran (accessibilité), interface adaptée aux petits écrans.
- Propriétés de l'exe renseignées (version, description).

### Corrections

- Point de restauration créé par WMI directement, avec sa progression ; point de restauration avant la mise à jour des pilotes.
- Processus externes bornés en durée partout.

## [0.9.2] - 2026-11-23

### Ajouts

- Mise à jour intégrée, vérifiée par signature, sans invite de sécurité.
- Rapport de fin d'exécution lisible, démarrage plus rapide.
- L'exe retire lui-même sa marque « téléchargé depuis Internet » : l'avertissement SmartScreen n'apparaît qu'une fois.
- Compteur en jeu (FPS, CPU, GPU, RAM), Mode Jeu, diagnostic jeu, partage de profils.

### Corrections

- Compteur : plus de plantage à l'arrêt.
- Mise à jour : remplacement de l'exe fiable quand il n'est pas sur le lecteur du dossier courant.
