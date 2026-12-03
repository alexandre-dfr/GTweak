# Consignes pour Claude

## Dossier protégé : ne jamais bloquer le démarrage

Au démarrage élevé, `DossierProtege.SecuriserAuDemarrage` (`src/GamingTweaker/Core/DossierProtege.cs`) parcourt tout `%ProgramFiles%\GamingTweaker`. Un seul élément jugé douteux suffit à arrêter l'appli (« Le dossier de données … n'est pas sûr ») : propriétaire autre que SYSTEM, Administrateurs ou TrustedInstaller, lien, lien physique, autre volume, fichier ouvert en écriture.

Ce qu'une option lance écrit dans ce dossier : `TEMP` et `TMP` des scripts PowerShell pointent sur `…\GamingTweaker\Run` (`PowerShellLanceur.EnvironnementPropre`). winget, les installateurs (menu Installation, pilote NVIDIA, OneDrive) et tout programme lancé par un script y créent des fichiers, **parfois au nom de l'utilisateur du bureau même lancés élevés** (cas de winget : `Run\WinGet`, corrigé le 3 décembre 2026, voir `docs/revue-securite-2026-11-17.md` point 12).

Avant toute modification de ces éléments, vérifier que le lancement suivant de l'appli passe encore la vérification :

- `DossierProtege` (décision, DACL attendue, parcours) ;
- l'environnement des scripts (`PowerShellLanceur`), en particulier `TEMP`/`TMP` ;
- tout ce qu'une option lance ou installe (`Assets/runtime/common/*.ps1`, `Assets/scripts/*.ps1`, catalogues) ;
- les dossiers créés sous la racine protégée (`DataPaths`, `Planification`, `CopiesProtegees`, quarantaine, téléchargements).

Règles :

- Ne jamais affaiblir la vérification pour faire passer un cas : la corriger de façon ciblée (comme l'exception limitée à `Run`) et garder le refus partout ailleurs, pour la racine, et pour les liens, liens physiques et redirections.
- La DACL protégée en mode élevé contient OWNER RIGHTS (`S-1-3-4`) en lecture et exécution : le propriétaire d'un élément n'a aucun droit implicite. Ne pas la retirer.
- Tout nouveau cas a un test dans `tests/GamingTweaker.Tests/DossierProtegeTests.cs` (décision pure, et application réelle si possible).
- Le documenter dans `docs/revue-securite-2026-11-17.md` et dans `CHANGELOG.md` (« Non publié »).

## Conventions du dépôt

- Code, commentaires, messages et documentation en français.
- `python -I tools/style.py` avant de commiter (UTF-8 sans BOM, pas d'espace en fin de ligne, saut de ligne final, JSON valide).
- Changement visible pour l'utilisateur : `CHANGELOG.md`, section « Non publié » ; le README si le fonctionnement décrit change.
- Pas de .NET ni de Windows dans les sessions cloud : les tests tournent dans la CI (`.github/workflows/build.yml`). Ne rien annoncer comme vérifié avant qu'elle soit verte.
