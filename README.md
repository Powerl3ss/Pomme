# Pomme

Le titre écouté dans Apple Music, affiché dans Final Fantasy XIV avec Dalamud 15 : pochette, titre, artiste, album, progression et commandes de lecture, dans un HUD déplaçable au même style que DailyToDo.

| Commande | Effet |
| --- | --- |
| `/pomme` | Afficher ou masquer le HUD |
| `/pomme config` | Ouvrir les réglages |
| `/pomme lock` | Verrouiller ou déverrouiller la position |
| `/pomme pause` | Mettre en pause ou reprendre |
| `/pomme suivant` | Titre suivant |
| `/pomme precedent` | Titre précédent |

Les trois dernières fonctionnent aussi dans une macro.

## Installation dans Dalamud

1. Si tu utilises déjà Powerl3ssPlugins, passe à l'étape 2. Sinon, dans `/xlsettings` → **Experimental** → **Custom Plugin Repositories**, ajoute et active cette adresse, puis enregistre.

   ```
   https://raw.githubusercontent.com/Powerl3ss/Powerl3ssPlugins/main/repo.json
   ```

2. Ouvre `/xlplugins`, actualise la liste, cherche **Pomme** et clique sur **Installer**.
3. Lance un titre dans Apple Music : le HUD l'affiche dès la connexion du personnage.

## Comment ça marche

Apple Music pour Windows publie le morceau en cours dans les contrôles multimédias de Windows, ceux des touches multimédia et du panneau du volume. Pomme lit ces informations : titre, artiste, album, pochette, position et durée. Les boutons envoient les mêmes ordres que les touches multimédia du clavier. Aucune connexion à un compte et aucun accès à Internet.

- **Pochette** : affichée à gauche ; une note de musique la remplace si le lecteur n'en fournit pas.
- **Progression** : la barre avance en direct, les temps s'affichent au survol. Un clic sur la barre déplace la lecture quand le lecteur l'accepte.
- **Case « ⋯ »** : elle apparaît au survol, en haut à droite. Un clic ouvre le menu (replier, verrouiller, masquer, réglages) ; la glisser déplace le HUD.

Par défaut, seul Apple Music (ou iTunes) est suivi. Dans les réglages, **Suivre uniquement Apple Music** se désactive pour suivre n'importe quel lecteur compatible avec les touches multimédia (Spotify, navigateur…).

## Titre du personnage avec Honorific

Avec [Honorific](https://github.com/Caraxi/Honorific) installé, l'option **Musique dans le titre** (réglages, onglet Musique) remplace le titre du personnage par le morceau en cours. Le titre habituel revient quand la musique s'arrête, ou dès la pause selon le réglage.

- « ♪ Titre · Artiste » quand le tout tient en 32 caractères, la limite de Honorific ; sinon le titre du morceau est raccourci avec « … » pour garder l'artiste, ou reste seul si l'artiste est trop long.
- Au-dessus ou au-dessous du nom, en couleur ou non.
- Halo animé : vague, pulsation ou fixe, avec un des 16 dégradés de Honorific ou un dégradé entre deux couleurs. Un aperçu animé est affiché dans les réglages.
- Les autres joueurs ne le voient que s'ils ont Honorific et un plugin de synchronisation en commun avec toi.

Options : annonce de chaque nouveau titre dans le chat, titre dans la barre d'infos du serveur, masquage sans musique, en combat ou en instance, taille de la pochette et du texte, opacité et contours.

Pomme a besoin de Windows 10 ou 11. Sous Wine (macOS, Linux), ces contrôles multimédias n'existent pas et le HUD l'indique.

## Thèmes

Réglages → **Apparence** → **Thème** : **Carbone** (sombre, angles droits, ambre) ou **Observatoire** (presque noir, coins arrondis, vert et violet). **Appliquer à** choisit si le thème vaut pour tous les plugins Powerl3ss ou pour celui-ci seulement. Les tailles restent les mêmes.

## Développement

Avec le SDK .NET 10 et les bibliothèques de Dalamud 15 dans le dossier de développement de XIVLauncher :

```powershell
dotnet build Pomme/Pomme.csproj -c Release
```

Chaque push sur `main` compile le plugin. Quand la `<Version>` du `.csproj` change, GitHub Actions crée la release, met à jour `repo.json` et prévient le dépôt commun Powerl3ssPlugins.

La lecture des sessions multimédias passe par [NPSMLib](https://github.com/ADeltaX/NPSMLib) (licence MIT).
