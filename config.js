// Adresses des services, vues par le navigateur. Versionné avec les adresses locales
// (Auth :5201, Plan.Api :5204) ; sur Vercel, outils/config.mjs réécrit ce fichier depuis
// AUTH_BASE et API_BASE. Le service worker le sert en réseau d'abord.
window.CONFIG = {
  authBase: 'http://localhost:5201/api/v1',
  apiBase: 'http://localhost:5204/api/v1'
};
