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

- **Case « ⋯ »** : elle apparaît au survol, en haut à droite. Un clic ouvre le menu (replier, verrouiller, masquer, réglages) ; la glisser déplace le HUD.
- **Déplacer** : glisse la case « ⋯ » (ou n’importe quel espace vide) et dépose le HUD où tu veux. La poignée en bas à droite règle la largeur, la hauteur suit le contenu.
- **Verrou** : verrouille la position et la largeur. Une fois verrouillé, le HUD peut aussi laisser passer les clics (option dans les réglages).
- **Repli** : réduit le HUD sur une ligne, avec le nombre d’objectifs faits.
- **Masquer le HUD** et **Réglages** : dans le même menu.
- **Clic sur une ligne** : valide l’objectif (sauf ceux suivis par la détection en jeu). Sur un compteur, chaque clic ajoute une unité, puis remet à zéro une fois plein. Les boutons **−** et **+** apparaissent au survol pour corriger.
- **Clic droit sur une ligne** : valider, remettre à zéro, masquer l’objectif.
- Un objectif qui avance, à la main ou détecté en jeu, s’illumine un instant.
- La case carrée de chaque ligne se remplit avec l’avancement. Chaque catégorie affiche son compte, et le détail d’un objectif est dans son infobulle. Au survol d’une ligne : la progression et le renouvellement. Au survol d’une catégorie : le temps avant le renouvellement et son heure locale.

Le HUD s’efface pendant les cinématiques et les chargements, et au choix en combat ou en instance. Les catégories (bandes « Chaque jour », « Chaque semaine »…) et l’emplacement se règlent dans l’onglet **HUD** : **Replacer** ramène le HUD à l’écran s’il s’est perdu. L’opacité du fond, le contour du HUD, la taille du texte et son contour se règlent dans l’onglet **Apparence**, pour DailyToDo seul ou, avec **Même apparence partout**, aussi pour BigBrother, Pomme et BetterChat.

## Les objectifs

Dans l’onglet **Objectifs** des réglages : un clic sur « Ajouter un objectif » dans la catégorie voulue, un nom, puis Entrée. Le carré de chaque ligne l’affiche ou le masque dans le HUD, la poignée à gauche change l’ordre, et la quantité à atteindre, de 1 à 999, se règle à droite.

| Rythme | Renouvellement UTC | Exemples |
| --- | --- | --- |
| Chaque jour | 15 h | Mini Cactpot, missions aléatoires, chasse |
| Grande compagnie | 20 h | 8 livraisons d’artisanat et 3 de récolte |
| Chaque semaine | Mardi à 8 h | 12 commandes spéciales, carnet de Khloe |
| Méga Cactpot | Au tirage : samedi à 19 h en Europe, selon la région du monde d’origine | 3 tickets |
| Sans reset | Manuel | Objectif de collection |

Les compteurs terminés et partiels repartent à zéro à l’échéance, même si tu étais déconnecté. Une tâche cochée reste validée jusque-là. L’horloge du PC doit être à l’heure. [Calendrier des resets](https://ffxiv.watch/).

## Détection en jeu

Le plugin lit l’avancement dans les données que le jeu tient déjà à jour. Les sources sont celles qu’utilise [DailyDuty](https://github.com/MidoriKami/DailyDuty) de MidoriKami ; le code est propre à DailyToDo.

| Objectif | Ce qui est lu |
| --- | --- |
| Missions aléatoires | L’état « terminée aujourd’hui » de chaque mission (gain de niveaux, épopée, expert, défis, front, raids en alliance, raids normaux). |
| Quêtes des sociétés alliées | Les quêtes restantes sur les 12 du jour. |
| Contrats de chasse | Les contrats du jour pris auprès des responsables et les monstres déjà abattus. Validé quand tous les contrats pris sont remplis. |
| Mini Cactpot | Le nombre de tickets restants annoncé par le croupier quand on lui parle, puis chaque ticket ouvert. Parler au croupier remet le compteur d’aplomb, même pour des tickets joués sans le plugin. |
| Méga Cactpot | Les tickets de la semaine annoncés par le guichet quand on lui parle, puis chaque ticket acheté. La fenêtre **Personnage → Gold Saucer** (`/goldsaucer`) les donne aussi, n’importe où : il suffit de l’ouvrir pour rattraper des tickets achetés sans le plugin. |
| Livraisons de grande compagnie | Les lignes déjà livrées, à l’ouverture de la fenêtre des livraisons. |
| Commandes spéciales | Les commandes utilisées cette semaine, lues à tout moment (pas seulement fenêtre ouverte). |
| Carnet de Khloe | Le carnet de la semaine rempli (9 vignettes) ou déjà rendu. |
| Missions des servants | Chaque servant : sans mission, mission terminée ou en mission jusqu’à telle heure. L’objectif est atteint quand tous sont en mission. L’infobulle donne les missions terminées sur le nombre de servants (2/2 quand les deux ont fini) et le détail par servant. Les heures de fin sont gardées, donc le statut reste juste loin d’une cloche d’appel ; les données sont relues dès que le jeu les charge (par exemple à une cloche). |
| Carte au trésor | Le message « Vous obtenez … » d’une carte au trésor pendant une récolte (même repère que DailyDuty). La carte suivante se récolte 18 heures plus tard : l’objectif se décoche tout seul à ce moment, et l’infobulle donne l’heure. |
| Enclave de Doma | Les dons de la semaine face au plafond, après un passage dans l’enclave. |

Tant que la détection est active, ces objectifs ne se cochent pas à la main (leur quantité est verrouillée dans les réglages). Pour corriger un compteur, désactive la détection le temps de la correction : ils redeviennent manuels. Les objectifs personnels restent toujours manuels, et les réinitialisations fonctionnent même sans détection.

Aucune action de jeu n’est envoyée. La configuration est sauvegardée localement par Dalamud.

## Thèmes

Réglages → **Apparence** → **Thème** : **Carbone** (sombre, angles droits, ambre) ou **Observatoire** (presque noir, coins arrondis, violet). **Appliquer à** choisit si le thème vaut pour tous les plugins Powerl3ss ou pour celui-ci seulement. Les tailles restent les mêmes.

## Développement

Avec le SDK .NET 10 et les bibliothèques de Dalamud 15 dans le dossier de développement de XIVLauncher :

```powershell
dotnet run --project Tests -c Release
dotnet build DailyToDo/DailyToDo.csproj -c Release
```

Chaque push sur `main` compile le plugin. Quand la `<Version>` du `.csproj` change, GitHub Actions crée la release, met à jour `repo.json` et prévient le dépôt commun Powerl3ssPlugins, comme pour BetterChat.

Avant diffusion, tester en jeu les trois tickets successifs, les deux onglets de grande compagnie, une commande spéciale, puis une reconnexion et un changement de personnage.

Créé pour Powerl3ss.
