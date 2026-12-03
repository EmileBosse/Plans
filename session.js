/* session.js — connexion à Auth, jetons, appels d'API et synchro « hors ligne d'abord ».
 *
 * Même code dans Plans et Facture+ (doc/architecture.md, section 8.5) : l'app appelle
 * Session.configurer({ prefixe, application, appVersion }) puis Session.synchro(collection, adaptateur).
 *
 * - Session dans localStorage[<préfixe>session] = { accessToken, refreshToken, expiresAt, user,
 *   mustChangePassword } ; <préfixe>installId identifie l'appareil auprès d'Auth.
 * - Jeton rafraîchi 60 s avant l'expiration et une fois sur 401. UN SEUL rafraîchissement à la
 *   fois (promesse partagée, et verrou entre onglets) : deux rafraîchissements avec le même jeton
 *   déclenchent la détection de réutilisation d'Auth, qui révoque l'appareil.
 * - Les données locales appartiennent à une compagnie (<préfixe>proprietaire = tenantId) : au
 *   premier login elles sont adoptées et marquées à envoyer ; un login dans une autre compagnie
 *   les efface.
 * - Synchro : pousser (PUT / DELETE des éléments marqués), puis tirer jusqu'à suite: false.
 */
(() => {
'use strict';

const CONFIG = window.CONFIG || {};
const MARGE_RAFRAICHISSEMENT = 60 * 1000;
const PERIODE_SYNCHRO = 60 * 1000;

let opt = null;
const synchros = new Map();
const ecouteurs = {session: new Set(), expiree: new Set()};
const emettre = (type, valeur) => ecouteurs[type].forEach(f => { try { f(valeur); } catch(e){ console.error(e); } });

const LS = {
  lire(k){ try { return JSON.parse(localStorage.getItem(opt.prefixe + k)); } catch(e){ return null; } },
  ecrire(k, v){ try { localStorage.setItem(opt.prefixe + k, JSON.stringify(v)); return true; } catch(e){ return false; } },
  retirer(k){ try { localStorage.removeItem(opt.prefixe + k); } catch(e){} }
};

/** Erreur d'appel : status HTTP (0 si réseau), message affichable en français, erreurs par champ. */
class ErreurApi extends Error {
  constructor(message, {status = 0, reseau = false, erreurs = null, detail = null} = {}){
    super(message);
    this.name = 'ErreurApi'; this.status = status; this.reseau = reseau; this.erreurs = erreurs; this.detail = detail;
  }
}

function uuid(){
  if (crypto.randomUUID) return crypto.randomUUID();
  const b = crypto.getRandomValues(new Uint8Array(16));
  b[6] = b[6] & 15 | 64; b[8] = b[8] & 63 | 128;
  const h = [...b].map(x => x.toString(16).padStart(2, '0')).join('');
  return `${h.slice(0,8)}-${h.slice(8,12)}-${h.slice(12,16)}-${h.slice(16,20)}-${h.slice(20)}`;
}

function appareil(){
  let installId = LS.lire('installId');
  if (!installId){ installId = uuid(); LS.ecrire('installId', installId); }
  const ua = navigator.userAgent;
  const plateforme = /iPhone|iPad|iPod/.test(ua) || (/Macintosh/.test(ua) && navigator.maxTouchPoints > 1) ? 'ios'
    : /Android/.test(ua) ? 'android' : 'web';
  const nom = /iPhone/.test(ua) ? 'iPhone' : /iPad/.test(ua) ? 'iPad' : /Android/.test(ua) ? 'Android'
    : /Windows/.test(ua) ? 'Windows' : /Macintosh/.test(ua) ? 'Mac' : 'Navigateur';
  return {installId, label:`${opt.nomApp || opt.application} — ${nom}`.slice(0, 120), platform:plateforme,
          appVersion:String(opt.appVersion || '').slice(0, 32) || null};
}

/* ---------- HTTP ---------- */

async function requete(url, {method = 'GET', body, jeton, delai = 30000} = {}){
  const headers = {Accept:'application/json'};
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  if (jeton) headers.Authorization = 'Bearer ' + jeton;
  const arret = new AbortController(), minuterie = setTimeout(() => arret.abort(), delai);
  let res;
  try {
    res = await fetch(url, {method, headers, cache:'no-store', signal:arret.signal,
      body:body === undefined ? undefined : typeof body === 'string' ? body : JSON.stringify(body)});
  } catch(e){
    throw new ErreurApi(navigator.onLine === false ? 'Pas de connexion Internet.' : 'Serveur injoignable — vérifiez la connexion.', {reseau:true});
  } finally { clearTimeout(minuterie); }
  const texte = res.status === 204 ? '' : await res.text().catch(() => '');
  let data = null;
  if (texte){ try { data = JSON.parse(texte); } catch(e){ data = null; } }
  if (!res.ok){
    const p = data || {};
    throw new ErreurApi(p.detail || p.title || `Erreur ${res.status}`, {status:res.status, erreurs:p.errors || null, detail:p.detail || null});
  }
  return data;
}

/* ---------- Session ---------- */

const session = () => opt ? LS.lire('session') : null;
const connecte = () => { const s = session(); return !!(s && s.refreshToken); };

function enregistrer(r){
  const precedente = session() || {};
  const s = {accessToken:r.accessToken, refreshToken:r.refreshToken, expiresAt:Date.now() + (r.expiresIn || 900) * 1000,
             user:r.user || precedente.user || null, mustChangePassword:!!r.mustChangePassword};
  LS.ecrire('session', s);
  if (s.user && s.user.email) LS.ecrire('email', s.user.email);
  emettre('session', s);
  return s;
}

/** Rafraîchissement refusé : écran de connexion, courriel prérempli, données locales conservées. */
function expirer(){
  LS.retirer('session');
  synchros.forEach(s => s.arreter());
  emettre('expiree');
}

function traduireConnexion(e){
  if (e.reseau) return new ErreurApi('Pas de réseau : la connexion exige Internet.', {reseau:true});
  switch (e.status){
    case 400: return new ErreurApi('Entrez votre courriel et votre mot de passe.', {status:400, erreurs:e.erreurs});
    case 401: return new ErreurApi('Courriel ou mot de passe incorrect.', {status:401});
    case 403: return new ErreurApi(e.detail || 'Accès refusé.', {status:403});
    case 429: return new ErreurApi('Trop d’essais. Patientez quelques minutes puis réessayez.', {status:429});
    default: return new ErreurApi(`Le service de connexion ne répond pas (erreur ${e.status}). Réessayez plus tard.`, {status:e.status});
  }
}

/**
 * Connexion. Si les données locales appartiennent à une autre compagnie, elles sont effacées
 * (après confirmation s'il reste des envois en attente) ; si elles n'ont pas de propriétaire,
 * elles sont adoptées et marquées à envoyer.
 */
async function connecter(email, motDePasse, {confirmerEffacement} = {}){
  let r;
  try {
    r = await requete(CONFIG.authBase + '/auth/login', {method:'POST',
      body:{email:(email || '').trim(), password:motDePasse || '', application:opt.application, device:appareil()}});
  } catch(e){ throw traduireConnexion(e); }

  const compagnie = r.user && r.user.tenantId;
  const ancienne = LS.lire('proprietaire');
  if (ancienne && ancienne !== compagnie){
    const attente = await compterAttente();
    if (attente && confirmerEffacement && !confirmerEffacement(attente)){
      requete(CONFIG.authBase + '/auth/logout', {method:'POST', jeton:r.accessToken, delai:8000}).catch(() => {});
      throw new ErreurApi('Connexion annulée : les données de cet appareil sont conservées.');
    }
    await effacerDonnees();
  }
  const s = enregistrer(r);
  await assurerProprietaire();
  return s;
}

/** Au premier login (ou après une adoption interrompue) : les données sans propriétaire sont adoptées. */
async function assurerProprietaire(){
  const s = session(), compagnie = s && s.user && s.user.tenantId;
  if (!compagnie || LS.lire('proprietaire') === compagnie) return;
  if (!LS.lire('proprietaire')) for (const sy of synchros.values()) if (sy.adaptateur.adopter) await sy.adaptateur.adopter();
  LS.ecrire('proprietaire', compagnie);
}

let enRafraichissement = null;
/**
 * Un seul rafraîchissement à la fois : la promesse est partagée dans l'onglet, et un verrou
 * (Web Locks) la partage entre onglets. jetonRejete : le jeton d'accès jugé périmé ; si la
 * session en porte déjà un autre, quelqu'un a rafraîchi pendant l'attente et on le reprend.
 */
function rafraichir(jetonRejete){
  if (!enRafraichissement){
    const tache = () => rafraichirSeul(jetonRejete);
    const p = navigator.locks && navigator.locks.request ? navigator.locks.request(opt.prefixe + 'rafraichir', tache) : tache();
    enRafraichissement = p.finally(() => { enRafraichissement = null; });
  }
  return enRafraichissement;
}

async function rafraichirSeul(jetonRejete){
  const s = session();
  if (!s || !s.refreshToken){ expirer(); throw new ErreurApi('Session expirée — reconnectez-vous.', {status:401}); }
  if (s.accessToken !== jetonRejete && s.expiresAt - Date.now() > MARGE_RAFRAICHISSEMENT) return s;
  try {
    return enregistrer(await requete(CONFIG.authBase + '/auth/refresh', {method:'POST', body:{refreshToken:s.refreshToken}}));
  } catch(e){
    // 4xx (jeton inconnu, réutilisé, révoqué, compte désactivé) : la session est finie.
    // Réseau, 5xx, 429 : on reste connecté, on réessaiera.
    if (!e.reseau && e.status >= 400 && e.status < 500 && e.status !== 408 && e.status !== 429){
      expirer();
      throw new ErreurApi('Session expirée — reconnectez-vous.', {status:401});
    }
    throw e;
  }
}

async function jetonValide(){
  let s = session();
  if (!s || !s.refreshToken) throw new ErreurApi('Non connecté.', {status:401});
  if (s.expiresAt - Date.now() < MARGE_RAFRAICHISSEMENT) s = await rafraichir(s.accessToken);
  return s.accessToken;
}

/** Appel à l'API de l'app (CONFIG.apiBase). corps : objet ou chaîne JSON déjà prête. */
async function api(method, chemin, corps, {delai} = {}){
  const jeton = await jetonValide();
  try {
    return await requete(CONFIG.apiBase + chemin, {method, body:corps, jeton, delai});
  } catch(e){
    if (e.status !== 401) throw e;
    const s = await rafraichir(jeton);
    return requete(CONFIG.apiBase + chemin, {method, body:corps, jeton:s.accessToken, delai});
  }
}

async function changerMotDePasse(actuel, nouveau){
  const jeton = await jetonValide();
  try {
    await requete(CONFIG.authBase + '/auth/password', {method:'POST', body:{currentPassword:actuel, newPassword:nouveau}, jeton});
  } catch(e){
    if (e.reseau) throw new ErreurApi('Pas de réseau : le changement de mot de passe exige Internet.', {reseau:true});
    if (e.status === 429) throw new ErreurApi('Trop d’essais. Patientez quelques minutes puis réessayez.', {status:429});
    throw e;
  }
  const s = session();
  if (s){ s.mustChangePassword = false; LS.ecrire('session', s); emettre('session', s); }
}

/**
 * Déconnexion : pousser l'attente ; s'il reste des envois impossibles, demander confirmation
 * (confirmer(n) → booléen). Puis POST /auth/logout (erreurs ignorées), effacer la session et
 * les données synchronisées. Rend false si l'utilisateur renonce.
 */
async function deconnecter({confirmer} = {}){
  for (const sy of synchros.values()) await sy.lancer().catch(() => {});
  const attente = await compterAttente();
  if (attente && confirmer && !confirmer(attente)) return false;
  try {
    const jeton = await jetonValide();
    await requete(CONFIG.authBase + '/auth/logout', {method:'POST', jeton, delai:8000});
  } catch(e){ /* hors ligne ou session déjà finie : on efface quand même */ }
  synchros.forEach(s => s.arreter());
  LS.retirer('session');
  await effacerDonnees();
  emettre('session', null);
  return true;
}

async function compterAttente(){
  let n = 0;
  for (const sy of synchros.values()) n += await sy.adaptateur.compter().catch(() => 0);
  return n;
}

async function effacerDonnees(){
  for (const [collection, sy] of synchros){
    await sy.adaptateur.effacer();
    LS.retirer('curseur.' + collection);
  }
  LS.retirer('proprietaire');
}

/* ---------- Synchro ---------- */

// Erreurs propres à un élément : il n'est plus renvoyé tant qu'on ne l'a pas modifié.
const estRefus = e => !e.reseau && [400, 404, 409, 413, 422].includes(e.status);

/**
 * Moteur de synchro d'une collection (GET ?depuis=, PUT /{id}, DELETE /{id}). L'adaptateur fournit :
 *   avant()                    enregistrer ce qui est en cours d'édition (facultatif)
 *   enAttente()                → identifiants marqués à envoyer, hors refusés
 *   preparer(id)               → { id, version, supprime: true } ou { id, version, corps } (corps du PUT),
 *                                ou null pour sauter
 *   envoye(element, reponse)   PUT réussi : retenir la révision, démarquer si la version n'a pas bougé
 *   supprime(element)          DELETE réussi : oublier la pierre tombale locale
 *   refuse(element, erreur)    refus du serveur (400, 409, 413…) : marquer pour ne plus renvoyer
 *   appliquer(elements)        éléments tirés (pierres tombales comprises), sauf copies locales marquées
 *   compter() / compterRefuses()
 *   adopter() / effacer()      premier login / autre compagnie ou déconnexion
 *   tailleMax                  octets au plus par PUT (facultatif)
 */
function synchro(collection, adaptateur){
  const etat = {phase:'repos', attente:0, refuses:0, message:'', derniere:null};
  const abonnes = new Set();
  let enCours = null, encore = false, minuterie = null, periodique = null, actif = false;

  const publier = () => abonnes.forEach(f => { try { f({...etat}); } catch(e){ console.error(e); } });
  async function recompter(phase, message = ''){
    etat.attente = await adaptateur.compter().catch(() => etat.attente);
    etat.refuses = adaptateur.compterRefuses ? await adaptateur.compterRefuses().catch(() => 0) : 0;
    etat.phase = phase === 'ok' && etat.refuses ? 'conflit' : phase;
    etat.message = message;
    publier();
  }

  async function pousser(){
    // Un élément à la fois : un dessin peut peser des dizaines de Mo.
    for (const id of await adaptateur.enAttente()){
      const el = await adaptateur.preparer(id);
      if (!el) continue;
      const chemin = `/${collection}/${encodeURIComponent(el.id)}`;
      try {
        if (el.supprime){
          await api('DELETE', chemin);
          await adaptateur.supprime(el);
        } else {
          const texte = JSON.stringify(el.corps);
          if (adaptateur.tailleMax && texte.length > adaptateur.tailleMax){
            await adaptateur.refuse(el, new ErreurApi('Trop volumineux pour être synchronisé.', {status:413}));
            continue;
          }
          await adaptateur.envoye(el, await api('PUT', chemin, texte, {delai:180000}));
        }
      } catch(e){
        if (!estRefus(e)) throw e;
        await adaptateur.refuse(el, e);
      }
    }
  }

  async function tirer(){
    let depuis = Number(LS.lire('curseur.' + collection)) || 0;
    for (let tour = 0; tour < 1000; tour++){
      const page = await api('GET', `/${collection}?depuis=${depuis}`);
      await adaptateur.appliquer(page.elements || []);
      const curseur = Number(page.curseur) || 0, avance = curseur > depuis;
      if (avance){ depuis = curseur; LS.ecrire('curseur.' + collection, depuis); }
      // Sans avance, la suite serait la même page : on s'arrête, le prochain tour la reprendra.
      if (!page.suite || !avance) break;
    }
  }

  async function tour(){
    if (!connecte()){ etat.phase = 'deconnecte'; publier(); return; }
    try { if (adaptateur.avant) await adaptateur.avant(); } catch(e){ console.error(e); }
    etat.phase = 'sync'; publier();
    try {
      await pousser();
      await tirer();
      etat.derniere = Date.now();
      await recompter('ok');
    } catch(e){
      const horsLigne = e.reseau || e.status >= 500 || e.status === 408 || e.status === 429;
      if (!horsLigne) console.warn('Synchro', collection, e);
      await recompter(horsLigne ? 'horsligne' : 'erreur', e.message || '');
    }
  }

  const s = {
    adaptateur,
    etat: () => ({...etat}),
    surEtat(f){ abonnes.add(f); f({...etat}); return () => abonnes.delete(f); },
    /** Un tour (pousser puis tirer). Un appel pendant un tour en demande un autre à la suite. */
    lancer(){
      if (enCours){ encore = true; return enCours; }
      enCours = (async () => { do { encore = false; await tour(); } while (encore); })()
        .finally(() => { enCours = null; });
      return enCours;
    },
    /** Après une modification locale : un tour dans ms millisecondes, repoussé à chaque appel. */
    planifier(ms = 2000){
      clearTimeout(minuterie);
      if (actif) minuterie = setTimeout(() => s.lancer(), ms);
      else recompter(etat.phase);
    },
    demarrer(){
      if (!actif){
        actif = true;
        periodique = setInterval(() => { if (!document.hidden) s.lancer(); }, PERIODE_SYNCHRO);
      }
      return s.lancer();
    },
    arreter(){ actif = false; clearInterval(periodique); clearTimeout(minuterie); periodique = null; },
    actif: () => actif,
    recompter: () => recompter(etat.phase)
  };
  synchros.set(collection, s);
  return s;
}

addEventListener('online', () => synchros.forEach(s => s.actif() && s.lancer()));
document.addEventListener('visibilitychange', () => { if (!document.hidden) synchros.forEach(s => s.actif() && s.lancer()); });

window.Session = {
  configurer(o){ opt = {prefixe:'app.', ...o}; },
  configure: () => !!(CONFIG.authBase && CONFIG.apiBase),
  session, connecte, connecter, deconnecter, changerMotDePasse, assurerProprietaire, rafraichir, api, synchro,
  utilisateur: () => { const s = session(); return s && s.user; },
  dernierCourriel: () => LS.lire('email') || '',
  proprietaire: () => LS.lire('proprietaire'),
  doitChangerMotDePasse: () => { const s = session(); return !!(s && s.mustChangePassword); },
  /** Démarre la synchro de toutes les collections (après connexion). */
  demarrer: () => Promise.all([...synchros.values()].map(s => s.demarrer())),
  surSession: f => ecouteurs.session.add(f),
  surExpiration: f => ecouteurs.expiree.add(f),
  ErreurApi
};
})();
