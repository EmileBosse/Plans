# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

**Plans** : PWA de dessin de plans de coupe (iPhone), front statique à la racine, API `Plan.Api`
sous `api/`. Contrat binding : `../doc/architecture.md` §2–3 (jetons, Auth) et **§8** (API,
synchro, PWA). Le lire avant de toucher une route, le format d'un dessin ou la synchro.

## Commandes

```bash
python -m http.server 8770                 # front, http://localhost:8770
node --check app.js session.js sw.js       # pas de build : c'est la seule verification du front
cd api && dotnet build && dotnet test      # banc en memoire, ni base ni reseau
dotnet run --project api/src/Plan.Api      # :5204, base apps sur localhost:15432, migre au demarrage
dotnet run --project api/src/Plan.Api -- --migrate-only
docker build -f api/src/Plan.Api/Dockerfile .   # depuis la racine du depot (Railway fait pareil)
```

`Commun/` est un sous-module (`git submodule update --init`). `api/Directory.Build.props` prend
le sous-module s'il est initialisé, sinon le dépôt frère `../../Commun`. Versions de paquets :
identiques à `Commun/Directory.Packages.props`. Ne pas modifier Commun depuis ici.

## Disposition

- Front (aucun framework, aucun bundler, aucun package.json — garder ainsi) : `index.html`,
  `styles.css`, `app.js` (dessin + branchement synchro), `session.js` (connexion, jetons,
  moteur de synchro, **même code que Facture+** : rester générique), `config.js`, `sw.js`.
- `api/src/Plan.Api` : `Controllers/` lient, `Services/DessinService` porte la logique et lève
  des `ErreurMetier` (→ ProblemDetails en français), `Donnees/PlanDbContext` (schéma `plan`,
  filtre global par compagnie). `api/db/migrations` : scripts Evolve, objets **qualifiés**
  `plan.`, jamais modifiés une fois appliqués.

## Règles de synchro (§8.2, §8.5)

- Serveur : `revision` = `nextval('plan.revision_seq')` pris juste avant l'écriture (interface
  `IFournisseurRevision`, compteur en test) ; `modifie_le` = horloge serveur (`TimeProvider`) ;
  `supprime_le` = pierre tombale (objs et vignette vidés). `GET /dessins?depuis=` : 200 au plus,
  **sans objs** ; le curseur ne franchit que les écritures de plus de 5 s ; `suite` seulement si
  le curseur a franchi toute la page. PUT : le dernier gagne, ressuscite une pierre tombale.
  `tenant_id` vient du jeton (`tid`), jamais du client ; `auteur`/`modifiePar` = claim `name`.
- Client : enregistrement IndexedDB `docs` (v2, index `attente`) : `attente` 1 = à envoyer,
  2 = refusé (pas renvoyé avant modification), `version` locale (un envoi ne démarque que la
  version envoyée), `rev` serveur, `supprime` = pierre tombale locale. Un élément tiré ne
  remplace jamais une copie marquée. Les dessins tirés sont chargés en entier (hors ligne).
- `saveNow()` n'écrit (et ne marque à envoyer) que si le dessin a changé (`unsaved`) ou `force`.

## Pièges

- **Un seul rafraîchissement à la fois** (`session.js`) : deux refresh avec le même jeton =
  réutilisation détectée par Auth = appareil révoqué.
- Données locales liées à une compagnie (`plans.proprietaire`) : adoptées au premier login,
  effacées par un login dans une autre compagnie ou une déconnexion. Un vrai client a des dessins
  d'avant la connexion : ne jamais casser l'adoption.
- Changer la liste `SHELL` de `sw.js` ⇒ changer `VERSION`. Le SW n'intercepte ni les autres
  origines (Auth, API) ni les non-GET ; `config.js` en réseau d'abord.
- Un dessin vient d'un collègue : `hydrate()` n'accepte que des images `data:image/`, et la
  liste échappe tout (`esc`) — vignette comprise.
- Commentaires et identifiants C# en français **sans accents** ; textes visibles **avec accents**.
