# DailyToDo

Un carnet en français pour Final Fantasy XIV et Dalamud 15, posé directement sur l'écran sous forme de HUD déplaçable. Chaque personnage a sa propre liste et sa propre progression.

| Commande | Effet |
| --- | --- |
| `/dailytodo` | Afficher ou masquer le HUD |
| `/dailytodo config` | Ouvrir les réglages |
| `/dailytodo lock` | Verrouiller ou déverrouiller la position |

`/ptodo` fonctionne de la même façon si `/dailytodo` est déjà pris.

## Installation dans Dalamud

Depuis la 0.1.1, l’identifiant `Powerl3ssDailyToDo` sépare la configuration de celle de DailyTodo. Si la 0.1.0 est encore présente, désactive-la puis redémarre le jeu. La 0.2.0 reprend les listes et la progression de la 0.1.1.

1. Si tu as déjà installé la version de développement, désactive-la et retire son chemin dans **Dev Plugin Locations**.
2. Si tu utilises déjà Powerl3ssPlugins, passe à l’étape 3. Sinon, dans `/xlsettings` → **Experimental** → **Custom Plugin Repositories**, ajoute et active cette adresse, puis enregistre.

   ```
   https://raw.githubusercontent.com/Powerl3ss/Powerl3ssPlugins/main/repo.json
   ```

3. Ouvre `/xlplugins`, actualise la liste, cherche **DailyToDo** et clique sur **Installer**.
4. Le HUD apparaît dès la connexion du personnage. `/dailytodo` le masque ou le réaffiche.

## Le HUD

- **Déplacer** : attrape l’en-tête (ou n’importe quel espace vide) et dépose le HUD où tu veux. La poignée en bas à droite règle la largeur, la hauteur suit le contenu.
- **Punaise** : verrouille la position et la largeur. Une fois verrouillé, le HUD peut aussi laisser passer les clics (option dans les réglages).
- **Chevron** : replie le HUD sur son en-tête et sa barre de progression.
- **Roue** : ouvre les réglages. **Œil barré** : masque le HUD.
- **Clic sur une ligne** : valide l’objectif (sauf ceux suivis par la détection en jeu). Sur un compteur, chaque clic ajoute une unité, puis remet à zéro une fois plein. Les boutons **−** et **+** apparaissent au survol pour corriger.
- **Clic droit sur une ligne** : valider, remettre à zéro, masquer l’objectif.
- Un objectif qui avance, à la main ou détecté en jeu, s’illumine un instant. Le survol d’une échéance donne l’heure locale du renouvellement.

Le HUD s’efface pendant les cinématiques et les chargements, et au choix en combat ou en instance. Opacité du fond, contour du HUD, taille du texte, contour du texte et couleur d’accent se règlent dans **Affichage du HUD**. **Replacer le HUD** le ramène à l’écran s’il s’est perdu.

## Les objectifs

Dans l’onglet **Objectifs** des réglages : un nom, un rythme et une quantité de 1 à 999 suffisent pour en ajouter un. L’interrupteur de chaque ligne l’affiche ou le masque dans le HUD, les flèches changent l’ordre et la quantité à atteindre se modifie, y compris pour les activités du jeu (pratique pour les livraisons quand tous les métiers ne sont pas débloqués). Les objectifs personnels se suppriment après confirmation.

| Rythme | Renouvellement UTC | Exemples |
| --- | --- | --- |
| Chaque jour | 15 h | Mini Cactpot, missions aléatoires, chasse |
| Grande compagnie | 20 h | 8 livraisons d’artisanat et 3 de récolte |
| Chaque semaine | Mardi à 8 h | 12 commandes spéciales, carnet de Khloe |
| Sans reset | Manuel | Objectif de collection |

Les compteurs terminés et partiels repartent à zéro à l’échéance, même si tu étais déconnecté. Une tâche cochée reste validée jusque-là. L’horloge du PC doit être à l’heure. [Calendrier des resets](https://ffxiv.watch/).

## Détection expérimentale

- Mini Cactpot : compte les résultats observés lorsque le plugin fonctionne. Les tickets joués avant son chargement ne sont pas vus.
- Grande compagnie : ouvre la fenêtre des livraisons. Le plugin estime les remises depuis les lignes indisponibles des métiers identifiés. Les objectifs correspondent aux 11 métiers débloqués.
- Commandes spéciales : le compteur est lu quand les données du client sont initialisées pour la semaine en cours.
- Tant que la détection est active, ces quatre objectifs portent une petite baguette dans le HUD et ne se cochent pas à la main. Pour corriger un compteur, désactive la détection le temps de la correction : ils redeviennent manuels.
- Les autres activités et tes objectifs personnels sont manuels. Les réinitialisations fonctionnent même si tu désactives la détection.

Aucune action de jeu n’est envoyée. La configuration est sauvegardée localement par Dalamud. La détection doit encore être validée en jeu.

## Développement

Avec le SDK .NET 10 et les bibliothèques de Dalamud 15 dans le dossier de développement de XIVLauncher :

```powershell
dotnet run --project Tests -c Release
dotnet build DailyToDo/DailyToDo.csproj -c Release
```

Chaque push sur `main` compile le plugin. Quand la `<Version>` du `.csproj` change, GitHub Actions crée la release, met à jour `repo.json` et prévient le dépôt commun Powerl3ssPlugins, comme pour BetterChat.

Avant diffusion, tester en jeu les trois tickets successifs, les deux onglets de grande compagnie, une commande spéciale, puis une reconnexion et un changement de personnage.

Créé pour Powerl3ss.
