# Signer l'exe (Authenticode)

Deux signatures différentes existent dans le projet :

- **`GamingTweaker.exe.sig`** : signature RSA propre à GamingTweaker, vérifiée par la mise à jour intégrée. Elle est faite par le mainteneur sur son PC (`tools/signer-release.ps1`), jamais par la CI. Ce document n'en parle pas.
- **Authenticode** : signature Windows de l'exe lui-même. C'est elle qui change « Éditeur : inconnu » dans la fenêtre d'administrateur, aide SmartScreen et réduit les faux positifs des antivirus. Aujourd'hui l'exe n'en a pas.

## Pourquoi le secret `SIGN_PFX_BASE64` ne suffit plus

La CI sait signer avec un certificat `.pfx` (secrets `SIGN_PFX_BASE64` et `SIGN_PFX_PASSWORD`). Depuis le 1er juin 2023, les règles du CA/Browser Forum imposent que la clé privée de tout nouveau certificat de signature de code (OV comme EV) reste dans un module matériel (jeton USB ou HSM dans le cloud) : un certificat acheté aujourd'hui ne peut plus être exporté en `.pfx`. Le chemin actuel de la CI ne sert donc qu'avec un ancien certificat, ou en test avec un certificat auto-signé (sans effet sur SmartScreen).

## Options réalistes

| Option | Coût | Éditeur affiché | Intégration CI | Remarques |
|---|---|---|---|---|
| **SignPath Foundation** | Gratuit pour les projets open source acceptés | SignPath Foundation (le projet est cité dans le certificat) | Action GitHub officielle : la CI envoie l'exe, SignPath le signe | Candidature à faire ; conditions : licence open source, build reproductible depuis le dépôt public, CI GitHub. Le projet remplit déjà les deux dernières. |
| **Trusted Signing (Microsoft Azure)** | Abonnement mensuel modeste | Votre nom (validation d'identité) | Action GitHub Microsoft, clé gardée dans Azure | Vérifiez d'abord que la validation d'identité est ouverte aux particuliers résidant en France. |
| **Certificat OV classique sur jeton** | Une à plusieurs centaines d'euros par an | Votre nom | Difficile : le jeton USB doit être branché sur la machine qui signe | Adapté à une signature manuelle sur le PC du mainteneur, comme `GamingTweaker.exe.sig`. |

Un certificat EV ne donne plus de réputation SmartScreen immédiate (changement de Microsoft en 2024) : la réputation se construit avec les téléchargements, signée ou non, mais elle est attachée à l'éditeur au lieu de chaque fichier, ce qui évite de repartir de zéro à chaque version.

## Recommandation

1. Faire la demande à **SignPath Foundation** : gratuit, et la CI s'y prête déjà (build public, actions épinglées, publication seulement si les tests passent).
2. Une fois le projet accepté, remplacer l'étape « Signer » de `.github/workflows/build.yml` par leur action, en gardant le comportement actuel : sans signature disponible, l'exe est publié non signé avec un avertissement dans le résumé.
3. Mettre à jour le README (sections « Avertissement SmartScreen » et « Sécurité ») quand le premier exe signé est publié.
