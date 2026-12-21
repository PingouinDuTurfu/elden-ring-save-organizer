# Elden Ring Save Organizer

Gestionnaire de saves pour Elden Ring (Steam, Windows) : crée des saves pendant que tu joues avec un raccourci clavier, puis recharge-les pour refaire une section, **sans jamais perdre ta partie en cours**.

![Fenêtre principale : partie en cours, historique en branches et détails de la save sélectionnée](docs/screenshot.png)

## Utilisation

1. Lance `EldenRingSaveOrganizer.exe`. Il trouve tout seul `%APPDATA%\EldenRing\<SteamID>\ER0000.sl2`.
2. Joue normalement. Quand tu veux un point de sauvegarde, appuie sur **Ctrl + F5** (sauvegarder maintenant). Tu entends un bip et tu continues à jouer.
3. Pour charger une save :
   1. Dans le jeu : **Menu → Système → Quitter le jeu** (retour à l'écran titre).
   2. Appuie sur **Ctrl + F9** (recharger la dernière save), ou double-clique sur une save dans l'historique.
   3. Dans le jeu : **Continuer**.
4. Pour revenir à ta vraie partie : écran titre, **Ctrl + Maj + F9** (reprendre la partie principale), puis Continuer.

> ⚠ Il faut être **à l'écran titre** (ou jeu fermé) au moment du chargement. En jeu, Elden Ring garde la partie en mémoire et réécrit son fichier en quittant : le chargement serait annulé par le jeu. Ta partie, elle, est de toute façon copiée avant.

Fermer la fenêtre ne quitte pas le logiciel : il reste dans la zone de notification (près de l'horloge) et les raccourcis restent actifs. Pour quitter : clic droit sur l'icône → Quitter.

### Plusieurs parties en parallèle

Tu peux mener plusieurs parties (une par personnage), chacune avec sa propre partie principale, ses saves et ses branches. Le **sélecteur de partie**, en haut à gauche, affiche la partie en cours (personnage, niveau, temps de jeu) et permet :

- **De passer à une autre partie.** Ta partie actuelle est copiée telle quelle, puis la save du jeu est remplacée par l'autre partie, là où tu l'avais laissée (y compris si tu étais dans une branche d'entraînement). Comme pour un chargement : sois à l'écran titre.
- **De commencer une nouvelle partie** (« Nouvelle partie… »). Ta partie actuelle est mise de côté, sans toucher à la save du jeu. Dans le jeu, choisis « Nouvelle partie » et crée ton personnage : le logiciel le détecte, nomme la partie d'après lui et crée son point de départ.
- De renommer la partie en cours, ou de supprimer une autre partie (ses saves vont dans `trash/`).

Le logiciel lit les personnages directement dans la save du jeu (nom, niveau, temps de jeu, emplacement). Si un personnage inconnu apparaît sans que tu sois passé par « Nouvelle partie », un bandeau propose de **créer une partie pour lui** ou de l'**ignorer**. Un personnage recommencé au même emplacement avec le même nom (temps de jeu revenu à zéro) est aussi repéré.

> Les 10 emplacements de personnage sont dans le même fichier `.sl2` : passer d'une partie à l'autre remplace tout le fichier, et chaque partie retrouve exactement le fichier qu'elle avait laissé.

### L'historique en branches

L'historique affiche uniquement la partie sélectionnée. Il se lit de la plus récente à la plus ancienne :

- **La ligne dorée, c'est ta partie principale.** Elle reste toujours à gauche.
- **Chaque save rechargée ouvre une branche d'entraînement**, avec sa propre couleur. La branche part de la save dont elle est issue.
- **Le point entouré « Tu es ici »** est la partie en cours dans le jeu. Le pointillé le relie à la save dont elle provient.
- **Point plein :** une save que tu as faite. **Point creux :** une copie automatique faite avant un chargement.
- Badges : **À RECHARGER** (ce que chargera le raccourci « Recharger »), **PARTIE PRINCIPALE** (la copie que reprendra « Partie principale »), **NOUVELLE BRANCHE**.

Le bandeau du haut indique si tu es sur ta partie principale ou dans une branche. Le panneau de droite permet de renommer une save, d'ajouter des notes, de la charger ou de la mettre à la corbeille. Clic droit, Entrée (charger), F2 (renommer) et Suppr fonctionnent aussi dans l'historique.

Les copies automatiques d'entraînement sont masquées par défaut : l'interrupteur « Copies auto » les affiche.

### Sons

| Son | Signification |
|---|---|
| 1 bip aigu | save créée |
| 2 bips montants | save chargée |
| bip grave | erreur (voir la fenêtre) |

## Raccourcis (modifiables dans Paramètres)

| Action | Par défaut |
|---|---|
| Sauvegarder maintenant | Ctrl + F5 |
| Recharger la dernière save (créée ou chargée) | Ctrl + F9 |
| Charger la save sélectionnée dans la liste | aucun |
| Reprendre la partie principale | Ctrl + Maj + F9 |
| Afficher / cacher la fenêtre | Ctrl + F8 |

Les raccourcis sont des raccourcis globaux Windows (`RegisterHotKey`) : rien n'est injecté dans le jeu.

## Garanties contre la perte de données

- **Avant chaque chargement**, la partie en cours (`ER0000.sl2` et son `.bak`) est copiée dans la bibliothèque, puis relue et vérifiée. Si la copie échoue, rien n'est remplacé.
- Les checksums MD5 internes du fichier sont vérifiés : une copie faite pendant que le jeu écrit est détectée et refaite. Si le fichier reste incohérent, il est quand même archivé, avec un marqueur ⚠.
- Une save de la bibliothèque est vérifiée (empreinte SHA-256 et checksums) avant d'être chargée.
- Le remplacement se fait par un fichier temporaire suivi d'un renommage, puis le résultat est relu.
- Au premier lancement, une **copie initiale** de ta partie est faite.
- « Supprimer » déplace la save dans `trash/` (récupérable). Rien n'est supprimé définitivement, sauf si tu règles une limite de copies auto d'entraînement dans les paramètres.

### Les types de saves

- **Save** : créée par toi.
- **Partie principale (auto)** : ta vraie partie, copiée au moment où tu as chargé une save.
- **Entraînement (auto)** : l'état d'une partie chargée puis jouée, copié avant le chargement suivant. Ces copies sont masquées par défaut.

Chaque save garde dans `meta.json` sa partie (`RunId`), la save dont elle est issue (`ParentId`), sa branche (`OnMainLine`) et les personnages présents dans le fichier (`Characters`). `state.json` contient la liste des parties et la partie active. Une bibliothèque d'une version précédente est convertie automatiquement au premier lancement : tout ce qui existe devient la première partie, nommée d'après son personnage. Mettre une save à la corbeille rattache ses saves « enfants » à son parent.

Note : le fichier `.sl2` contient tes 10 emplacements de personnage. Une save restaure donc tous les personnages à leur état de ce moment-là. Rien n'est perdu pour autant, puisque l'état précédent est archivé.

## Bibliothèque

Par défaut : `Documents\EldenRingSaveOrganizer\`

```
saves/<id>/ER0000.sl2      copie de la save
saves/<id>/ER0000.sl2.bak  copie du .bak du jeu (si présent)
saves/<id>/meta.json       nom, notes, type, date, empreinte
trash/                     saves supprimées
state.json                 partie en cours / save à recharger / copie de la partie principale
```

Les réglages sont dans `%APPDATA%\EldenRingSaveOrganizer\settings.json`.

## Steam Cloud

Si tu charges une save **jeu fermé**, Steam peut signaler un conflit de synchronisation au lancement suivant : choisis les **fichiers locaux**. Charger depuis l'écran titre évite ce cas.

## Compiler

Il faut le SDK .NET 10.

```powershell
dotnet test
dotnet publish src\EldenRingSaveOrganizer.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

Ça produit `publish\EldenRingSaveOrganizer.exe`, un fichier unique qui n'a besoin d'aucune installation de .NET.

### Démo et captures (développement)

```powershell
$env:ESO_DEMO_DIR = "$env:TEMP\eso-demo"
dotnet test --filter DemoLibrary
EldenRingSaveOrganizer.exe --settings "$env:ESO_DEMO_DIR\settings.json"
```

Le test `DemoLibrary` crée deux fausses parties avec des branches, plus un troisième personnage tout juste créé. `--settings` lance le logiciel avec un autre fichier de réglages, à côté de l'instance normale. `--screenshot`, `--screenshot-runs` et `--screenshot-settings` (suivis d'un fichier .png) enregistrent une capture de la fenêtre, du menu des parties ou des paramètres, puis quittent.

## Structure

- `src/EldenRingSaveOrganizer.Core` : moteur (vérification du `.sl2`, lecture des personnages, bibliothèque, parties, chargement sans perte, filiation des saves et calcul du graphe de branches, réglages)
- `src/EldenRingSaveOrganizer.App` : interface WPF (thème sombre, dessin du graphe), icône de notification, raccourcis globaux
- `tests/EldenRingSaveOrganizer.Tests` : tests du moteur, dont un scénario complet qui vérifie qu'aucun état de jeu n'est perdu
