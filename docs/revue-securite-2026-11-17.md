# Revue de sécurité du 17 novembre 2026

Revue complète du code actuel (branche `main` après la fusion de la PR 2), centrée sur les frontières de confiance : ce que l'outil, lancé en administrateur (interface ou routine hebdomadaire), lit, exécute ou supprime dans des emplacements qu'un utilisateur standard peut modifier.

## Failles critiques (corrigées)

### 1. Nettoyage : suppression détournable par une jonction (élévation de privilèges)

- **Où :** `Invoke-GTWalk` / `Remove-TweakPath` (`Assets/runtime/Common.ps1`), options `cln.temp`, `cln.browsers`, `cln.shaders`, `cln.crash`, `cln.launchers`, `cln.recent`, `cln.thumbs`, etc.
- **Problème :** le nettoyage tourne avec les droits administrateur (et chaque semaine sans surveillance via la routine), dans des dossiers où l'utilisateur peut écrire : son `Temp`, ses caches, `C:\Windows\Temp`. Les jonctions étaient contrôlées puis l'élément était supprimé **par son chemin** (`[IO.File]::Delete`). Entre le contrôle et la suppression, un processus sans droits pouvait remplacer un dossier parent par une jonction vers `\RPC Control` et y créer un lien du gestionnaire d'objets vers n'importe quel fichier. La suppression atteignait alors un fichier système. C'est une technique connue de suppression arbitraire de fichier, qui mène à SYSTEM.
- **Correctif :** suppression par poignée (`GTNative.SafeFs`).
  - Chaque élément est ouvert sans suivre un lien final (`FILE_FLAG_OPEN_REPARSE_POINT`).
  - Son chemin réel est lu sur la poignée (`GetFinalPathNameByHandle`) et doit rester sous le chemin réel de la racine.
  - L'élément est supprimé par cette même poignée (`FileDispositionInfo`).
  - Le chemin réel de la racine est relu sur une poignée et comparé au chemin attendu : un dossier parent redirigé est refusé.
  - Chaque dossier traversé est vérifié de la même façon avant la descente.

### 2. Routine : l'exe copié dans Program Files pouvait être remplacé (élévation persistante)

- **Où :** `Planification.InstallVerrouille` (`Core/Planification.cs`).
- **Problème :** l'exe portable est souvent dans un dossier où l'utilisateur peut écrire (Téléchargements). Pour la routine, il était relu par son chemin (`File.Copy(MainModule.FileName, …)`) puis copié dans `%ProgramFiles%\GamingTweaker\App`, d'où la tâche le lance chaque semaine avec les droits les plus élevés. Un exe en cours d'exécution ne peut pas être modifié, mais il peut être renommé : un processus sans droits pouvait renommer l'original, déposer un autre exe sous le même nom, et c'est ce dernier qui était copié puis exécuté chaque semaine en administrateur.
- **Correctif :** `ExeEnCours.CopierVers`.
  - L'exe est ouvert sans partage en écriture ni en suppression, ce qui rend tout renommage impossible.
  - L'appli vérifie que cette poignée désigne bien l'image chargée en mémoire, en comparant le nom de l'image mappée (`GetMappedFileName`) au chemin réel de la poignée.
  - La copie se fait depuis cette poignée. Si les deux ne correspondent pas, la routine n'est pas planifiée.

## Bugs du cycle de test dans Windows Sandbox (corrigés)

### 3. Option laissée appliquée après un problème

`CycleTest.Cycle` sortait sans annuler quand l'application échouait, quand l'état initial était indéterminé ou quand la détection ne confirmait pas l'application. L'option restait appliquée dans le bac à sable et faussait les options testées ensuite. L'annulation est désormais toujours tentée dès que le journal contient des entrées, et son résultat est ajouté à la raison de l'échec.

### 4. Faux échec « registre non restauré »

Le contrôle final comparait la valeur actuelle à la valeur « avant » de **chaque** entrée du journal. Pour une option qui écrit deux fois la même valeur, la deuxième entrée a pour « avant » la valeur intermédiaire : l'option était déclarée en échec alors que l'annulation était correcte. Seule la première entrée de chaque cible est désormais comparée (`CycleTest.VerifierRegistre`).

## Durcissement

- **Signature du pilote NVIDIA :** le contrôle acceptait tout certificat dont le sujet *contenait* « NVIDIA Corporation » (par exemple `CN=Not NVIDIA Corporation`). Le nom commun doit maintenant être exactement `NVIDIA Corporation`.

## Points relevés, non corrigés (risque faible)

- `Grant-GTOwnership` (Windows.old uniquement) contrôle le lien puis appelle `takeown`/`icacls` par chemin. Une course reste théoriquement possible, mais elle ne donne aux Administrateurs que des droits qu'ils peuvent déjà obtenir.
- `Profils.Save` écrit à côté de l'exe s'il est inscriptible. Un dossier `Profils` remplacé par une jonction redirigerait l'écriture d'un fichier `.json` choisi par l'utilisateur ailleurs. Le contenu reste un profil (aucune commande) et le nom vient de l'administrateur.
- `--cycle-test` n'est autorisé que sous le compte `WDAGUtilityAccount`. Ce compte existe, désactivé, sur un vrai Windows : seul un administrateur pourrait l'activer.

## Suite du 23 novembre 2026 : mise à jour intégrée, copies protégées, CI

### 5. Mise à jour intégrée : fichier échangeable entre la vérification et le lancement (corrigé)

- **Où :** `MiseAJour.InstallerAsync` (`Core/MiseAJour.cs`).
- **Problème :** l'exe téléchargé (`GamingTweaker.exe.nouveau`, dans le dossier souvent modifiable de l'exe portable) était haché, refermé, déplacé par son chemin puis relancé par un processus administrateur, donc sans invite UAC. Entre le contrôle et le lancement, un processus sans droits pouvait le remplacer : son exe démarrait en administrateur. Même famille que le point 2.
- **Correctif :** le fichier est ouvert une seule fois, en lecture et suppression, partagé en lecture seulement (aucune écriture, aucun renommage ni suppression par un autre processus). Lien, dossier, lien physique ou chemin réel différent du chemin attendu : refus. L'empreinte et la signature sont vérifiées sur cette poignée, le fichier est renommé par elle (`FileRenameInfo`) et elle reste ouverte jusqu'au lancement de la nouvelle version (`MiseAJourPrete`).

### 6. Empreinte SHA-256 publiée avec l'exe : intégrité sans authenticité (corrigé)

- **Problème :** l'empreinte venait de la même release que l'exe. Un compte GitHub, un jeton ou une CI compromis pouvait publier un exe et son empreinte, installés ensuite en administrateur par tous les utilisateurs.
- **Correctif :** signature RSA 3072 bits faite hors de GitHub par le mainteneur (`tools/signer-release.ps1`, clé privée chiffrée DPAPI sur son PC). L'exe ne contient que la clé publique (`Assets/cles-release.txt`) et vérifie « GamingTweaker.exe|version|SHA-256 » : un ancien exe signé ne peut pas être republié sous un tag plus récent. Sans signature valide, rien n'est remplacé ; avec une clé configurée, une release non signée n'est pas annoncée. Le script d'installation `installer.ps1` est retiré : GamingTweaker est uniquement portable.

### 7. Copie de la routine jamais mise à jour (corrigé)

`Planification.InstallVerrouille` copiait l'exe dans `%ProgramFiles%\GamingTweaker\App` une seule fois : après une mise à jour, la routine hebdomadaire gardait l'ancien catalogue. Au démarrage de l'interface, `CopiesProtegees.ActualiserSiAnciennes` remplace désormais les copies de la routine et du démarrage avec Windows quand elles sont d'une version plus ancienne (jamais par une plus ancienne), par `ExeEnCours.CopierVers`, après le contrôle du dossier protégé.

### 8. CI

Actions épinglées par SHA de commit, permissions en lecture seule par défaut (écriture limitée aux jobs qui publient), jeton retiré de `.git/config` pendant la compilation et les tests (`persist-credentials: false`). Le job de build garde l'écriture : le quota d'artefacts du compte est épuisé, l'exe ne peut pas passer à un job de publication séparé.

## Suite du 28 novembre 2026 : menu Installation

### 9. Modèle de confiance des installations (documenté)

Deux voies, essayées dans cet ordre, avec des garanties différentes :

- **winget** (`--exact --source winget` ou `--source msstore`) : winget télécharge l'installateur indiqué par le manifeste du dépôt communautaire `winget-pkgs` (ou par le Microsoft Store) et vérifie son **empreinte SHA-256** contre ce manifeste. GamingTweaker ne vérifie pas en plus le signataire Authenticode. La confiance repose donc sur la revue des manifestes par Microsoft et les mainteneurs de `winget-pkgs` : un manifeste malveillant accepté dans ce dépôt serait installé. Seuls les identifiants du catalogue intégré (`applis-list.json`, avec `--exact`) peuvent être demandés ; un profil ne contient que des clés de ce catalogue.
- **Téléchargement direct** (winget absent ou en échec) : https uniquement, **y compris à chaque redirection** (suivies à la main, 5 au plus ; `HttpWebRequest` de .NET Framework suivait sinon une redirection vers http), taille et durée bornées, dossier réservé aux administrateurs, fichier verrouillé de la vérification au lancement, **signature Authenticode valide et délivrée exactement à l'un des éditeurs attendus** (CN ou O), sinon le fichier est supprimé sans être lancé.

Protocoles TLS : ceux de Windows (`SystemDefault`, TLS 1.2 et TLS 1.3 sur Windows 11) ; l'ancien `SecurityProtocol = Tls12` excluait TLS 1.3.

### 10. Installateur bloqué (corrigé)

Un installateur (direct ou lancé par winget) qui ne se terminait pas, par exemple sur une fenêtre cachée, bloquait toute la catégorie jusqu'à la limite de l'option. Chacun est désormais borné à 15 min, puis arrêté avec ses processus enfants (`taskkill /T`), et l'application suivante est installée.

### 11. Analyse statique des scripts

La CI lance PSScriptAnalyzer (version épinglée) sur les fonctions communes, les scripts du catalogue et les outils : les règles de `tools/PSScriptAnalyzerSettings.psd1` (exécution de texte, secrets en clair, opérateurs trompeurs…) bloquent le build ; les autres sont décomptées dans le résumé.

## Suite du 3 décembre 2026 : dossier temporaire de winget

### 12. Dossier créé au nom de l'utilisateur dans Run (corrigé)

- **Où :** `DossierProtege` (`Core/DossierProtege.cs`) ; `TEMP` des scripts = `%ProgramFiles%\GamingTweaker\Run` (`PowerShellLanceur.EnvironnementPropre`).
- **Constat :** winget, lancé élevé par le menu Installation, crée `Run\WinGet` avec l'utilisateur du bureau pour propriétaire. Un propriétaire garde des droits implicites (`READ_CONTROL`, `WRITE_DAC`) : sans élévation, l'utilisateur pouvait se donner l'écriture sur ce dossier, où winget dépose des installateurs qu'il lance en administrateur. La vérification du démarrage le détectait et l'appli refusait de démarrer.
- **Correctif :** en mode élevé, la DACL protégée contient en plus OWNER RIGHTS (`S-1-3-4`) en lecture et exécution, héritée : le propriétaire d'un élément n'a plus aucun droit implicite. Les DACL existantes sans cette entrée sont réécrites une fois au démarrage. Dans `Run` seulement, un élément au nom d'un utilisateur reçoit cette DACL au lieu de provoquer un refus (tracé dans `app.log`) ; ailleurs, et pour la racine, le refus reste. Liens, liens physiques et redirections restent refusés partout.

