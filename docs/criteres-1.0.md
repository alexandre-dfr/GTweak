# Critères de la version 1.0

GamingTweaker est en 0.9.x. La 1.0 est publiée quand tous les points ci-dessous sont cochés ; chacun dit comment le vérifier.

## Bloquants

- [x] **PC géré détecté** : domaine Active Directory, Microsoft Entra ID et MDM signalés au démarrage ; une routine n'est planifiée sur un tel PC qu'après confirmation (`Core/MachineGeree.cs`, `MachineGereeTests`, `PlanificationTests.Machine_geree_exige_la_confirmation`).
- [ ] **PawnIO et anti-triche** : sur un PC avec PawnIO installé, lancer une partie de Valorant (Vanguard), d'un jeu FACEIT et d'un jeu Easy Anti-Cheat ou BattlEye. Résultat attendu : le jeu se lance. Sinon, ne plus proposer PawnIO par défaut et le dire dans le README. En attendant, l'invite d'installation prévient l'utilisateur.
- [ ] **`tel.app-access-off` et Game Pass** : appliquer l'option, puis installer et lancer un jeu Game Pass depuis l'application Xbox. Résultat attendu : installation et lancement normaux. Sinon, ajouter le cas à la description et l'exclure des profils intégrés. En attendant, la description prévient les joueurs Game Pass.
- [ ] **Exe signé (Authenticode)** : l'exe publié affiche un éditeur dans la fenêtre d'administrateur. Voir `docs/signature.md` (piste recommandée : SignPath Foundation).
- [ ] **Recherche du pilote NVIDIA sur un portable** : l'installateur trouvé par le repli sans « Laptop GPU » s'installe (point du suivi du 30 novembre, `docs/revue-code-2026-11-11.md`).

## Déjà en place

- CI Windows verte à chaque push : compilation, tests, cycle réel de chaque option réversible (détection, application, vérification, annulation).
- Mise à jour intégrée vérifiée par une signature faite hors CI, téléchargement borné en taille et en inactivité.
- `CHANGELOG.md` repris dans les notes de chaque release.

## Publier la 1.0

1. Renommer « Non publié » en `[1.0.0] - AAAA-MM-JJ` dans `CHANGELOG.md`.
2. Mettre `<Version>1.0.0</Version>` (et `AssemblyVersion`, `FileVersion`) dans `src/GamingTweaker/GamingTweaker.csproj`.
3. Fusionner dans `main` : la CI crée la release `v1.0.0` ; signer ensuite `GamingTweaker.exe.sig` avec `tools/signer-release.ps1`.
