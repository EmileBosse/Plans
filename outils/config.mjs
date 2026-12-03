// Construction Vercel (vercel.json → buildCommand) : réécrit config.js depuis les variables
// d'environnement du projet. Node seul, aucune dépendance.
//
//   AUTH_BASE=https://auth.exemple.ca/api/v1 API_BASE=https://plan.exemple.ca/api/v1 node outils/config.mjs

import { writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const variables = { authBase: 'AUTH_BASE', apiBase: 'API_BASE' };
const config = {};
const manquantes = [];

for (const [cle, nom] of Object.entries(variables)) {
  const valeur = (process.env[nom] || '').trim().replace(/\/+$/, '');
  if (!valeur) { manquantes.push(nom); continue; }
  let url;
  try { url = new URL(valeur); } catch { manquantes.push(`${nom} (adresse invalide : ${valeur})`); continue; }
  if (url.protocol !== 'https:' && url.hostname !== 'localhost') {
    manquantes.push(`${nom} (HTTPS obligatoire hors localhost : ${valeur})`);
    continue;
  }
  config[cle] = valeur;
}

if (manquantes.length) {
  console.error(`config.mjs : variable(s) manquante(s) ou invalide(s) : ${manquantes.join(', ')}.`);
  console.error('Les définir dans Vercel › Settings › Environment Variables (ex. https://…/api/v1).');
  process.exit(1);
}

const cible = fileURLToPath(new URL('../config.js', import.meta.url));
writeFileSync(cible,
  '// Généré par outils/config.mjs à la construction Vercel. Ne pas modifier ici.\n' +
  `window.CONFIG = ${JSON.stringify(config, null, 2)};\n`);
console.log(`config.js écrit : ${JSON.stringify(config)}`);
