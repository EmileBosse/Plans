# Plans

PWA de dessin de plans de coupe pour iPhone (client : Alexis BP). Interface en français.
Le front reste sans framework ni compilation : HTML + CSS + JS servis tels quels. Depuis la
branche `connexion`, les dessins sont **partagés dans la compagnie** par une API (`api/`,
.NET 10) : l'app reste « hors ligne d'abord » (IndexedDB est la source), la synchro pousse et
tire dès qu'il y a du réseau. Contrat : `../doc/architecture.md`, section 8.

| Fichier | Rôle |
|---|---|
| `index.html` | Écran unique (dessin, menu, feuilles, dialogue, connexion) |
| `styles.css` | Styles, repris des maquettes |
| `app.js` | Moteur de dessin (canvas 2D), outils, IndexedDB, import/export, branchement de la synchro |
| `session.js` | Connexion à Auth, jetons, appels d'API, moteur de synchro (même code que Facture+) |
| `config.js` | `window.CONFIG = { authBase, apiBase }` — adresses locales, réécrit sur Vercel |
| `outils/config.mjs` | Construction Vercel : écrit `config.js` depuis `AUTH_BASE` et `API_BASE` |
| `sw.js` | Service worker : hors ligne, mise à jour au lancement suivant, `config.js` en réseau d'abord |
| `manifest.webmanifest`, `icons/` | Installation sur l'écran d'accueil |
| `tools/generer-icones.py` | Régénère `icons/` (`python tools/generer-icones.py`, nécessite Pillow) |
| `api/` | `Plan.Api` (routes `/api/v1/dessins`), tests, migrations SQL (schéma `plan` de la base `apps`) |
| `Commun/` | Sous-module `../Commun.git` (bibliothèque partagée de l'environnement) |

Les maquettes statiques sont dans `mockups/` (dépôt séparé, ignoré par `.gitignore`).

## Lancer en local

```bash
git submodule update --init          # Commun, nécessaire à l'API
python -m http.server 8770           # front : http://localhost:8770
```

L'app exige une connexion la première fois : il faut Auth (:5201) et Plan.Api (:5204), avec la
base `apps` sur `localhost:15432`. Le plus simple : `docker compose up --build` depuis
`5_Environnement/` (comptes de démonstration, mot de passe `Chantier!2026`). Ou, l'API seule :

```bash
cd api
dotnet run --project src/Plan.Api    # http://localhost:5204, migre le schéma plan au démarrage
dotnet test                          # aucun service ni base requis
```

Le service worker exige `localhost` ou HTTPS : sur l'iPhone, l'app est servie en HTTPS, puis
ajoutée avec Safari › Partager › « Sur l'écran d'accueil ».

## Déployer

- **Front (Vercel)** : `vercel.json` lance `node outils/config.mjs` ; définir `AUTH_BASE` et
  `API_BASE` (adresses `https://…/api/v1`) dans les variables du projet. `.vercelignore` écarte
  `api/` et `Commun/`.
- **API (Railway)** : `railway.json` construit `api/src/Plan.Api/Dockerfile` depuis la racine du
  dépôt (sous-module Commun initialisé). Variables : voir `api/.env.example`. Le schéma `plan` et
  le rôle `plan_api` se créent une fois dans Supabase (architecture §8.7).
- Ajouter l'origine du front aux `Cors__Origins__*` d'Auth **et** de Plan.Api.

**Passage de GitHub Pages à Vercel** : IndexedDB est propre à l'adresse. Un iPhone qui a des
dessins sur l'ancienne adresse doit d'abord s'y connecter et synchroniser (publier donc aussi
cette version sur GitHub Pages, avec l'ancienne origine dans les CORS), puis seulement ouvrir la
nouvelle adresse.

## Mettre à jour

Changer `VERSION` dans `sw.js` quand la liste `SHELL` change. Sinon les fichiers se mettent à
jour d'eux-mêmes : la nouvelle version s'affiche au lancement suivant.
