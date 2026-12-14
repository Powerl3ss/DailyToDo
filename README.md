# DailyToDo

Un carnet en français pour Final Fantasy XIV et Dalamud 15. Tape `/dailytodo` pour ouvrir ou fermer la fenêtre. Chaque personnage a sa propre liste et sa propre progression.

## Installation dans Dalamud

La version 0.1.1 utilise l’identifiant `Powerl3ssDailyToDo` pour séparer sa configuration de celle de DailyTodo. Elle apparaît comme une nouvelle installation. Si la 0.1.0 est encore présente, désactive-la puis redémarre le jeu. Conserve les anciens fichiers de configuration. L’alias `/ptodo` ouvre ce carnet si `/dailytodo` est déjà pris.

1. Si tu as déjà installé la version de développement, désactive-la et retire son chemin dans **Dev Plugin Locations**.
2. Si tu utilises déjà Powerl3ssPlugins, passe à l’étape 3. Sinon, dans `/xlsettings` → **Experimental** → **Custom Plugin Repositories**, ajoute et active cette adresse, puis enregistre.

   ```
   https://raw.githubusercontent.com/Powerl3ss/Powerl3ssPlugins/main/repo.json
   ```

3. Ouvre `/xlplugins`, actualise la liste, cherche **DailyToDo** et clique sur **Installer**.
4. Tape `/dailytodo` pour ouvrir ton carnet.

## Mon carnet

La case valide tout l’objectif ou le remet à zéro. Utilise **−** et **+** pour corriger une quantité. Le survol du décompte indique l’heure locale du prochain renouvellement.

Dans **+ Ajouter / gérer**, saisis un nom, choisis un rythme et une quantité de 1 à 999. Tu peux aussi masquer les activités inutiles, réactiver les missions optionnelles ou supprimer tes propres tâches après confirmation. L’ouverture à la connexion est commune aux personnages.

| Rythme | Renouvellement UTC | Exemples |
| --- | --- | --- |
| Chaque jour | 15 h | Mini Cactpot, missions aléatoires, chasse |
| Grande compagnie | 20 h | 8 livraisons d’artisanat et 3 de récolte |
| Chaque semaine | Mardi à 8 h | 12 commandes spéciales, carnet de Khloe |
| Sans reset | Manuel | Objectif de collection |

Les compteurs terminés et partiels repartent à zéro à l’échéance, même si tu étais déconnecté. Une tâche cochée reste validée jusque-là. L’horloge du PC doit être à l’heure. [Calendrier des resets](https://ffxiv.watch/).

## Détection expérimentale

- Mini Cactpot : compte les résultats observés lorsque le plugin fonctionne. Corrige les tickets déjà joués avant son chargement avec **+**.
- Grande compagnie : ouvre la fenêtre des livraisons. Le plugin estime les remises depuis les lignes indisponibles des métiers identifiés. Les objectifs correspondent aux 11 métiers débloqués.
- Commandes spéciales : le compteur est lu quand les données du client sont initialisées pour la semaine en cours.
- Les autres activités et tes objectifs personnels sont manuels. Les réinitialisations fonctionnent même si tu désactives la détection.

Aucune action de jeu n’est envoyée. La configuration est sauvegardée localement par Dalamud. La détection doit encore être validée en jeu.

## Développement

Avec le SDK .NET 10 et les bibliothèques de Dalamud 15 dans le dossier de développement de XIVLauncher :

```powershell
dotnet run --project Tests -c Release
dotnet build DailyToDo/DailyToDo.csproj -c Release
```

Avant diffusion, tester en jeu les trois tickets successifs, les deux onglets de grande compagnie, une commande spéciale, puis une reconnexion et un changement de personnage.

Créé pour Powerl3ss.
