// Service worker de Plans : l'app fonctionne hors ligne une fois ouverte une première fois.
// Stratégie « stale-while-revalidate » : on sert la copie en cache tout de suite et on la met
// à jour en arrière-plan, donc une nouvelle version arrive au lancement suivant.
// Exceptions : config.js (adresses des services) en réseau d'abord, la copie en cache seulement
// hors ligne ; et jamais d'interception vers une autre origine (Auth, Plan.Api) ni des non-GET.
// Changer VERSION quand la liste SHELL change.
const VERSION = 'plans-v4';
const SHELL = [
  './',
  'index.html',
  'styles.css',
  'config.js',
  'session.js',
  'app.js',
  'manifest.webmanifest',
  'icons/icon.svg',
  'icons/icon-192.png',
  'icons/icon-512.png',
  'icons/maskable-512.png',
  'icons/apple-touch-icon.png'
];
const NETWORK_FIRST = ['config.js'];

self.addEventListener('install', e => {
  e.waitUntil(caches.open(VERSION).then(c => c.addAll(SHELL)).then(() => self.skipWaiting()));
});

self.addEventListener('activate', e => {
  e.waitUntil(
    caches.keys()
      .then(keys => Promise.all(keys.filter(k => k !== VERSION).map(k => caches.delete(k))))
      .then(() => self.clients.claim())
  );
});

self.addEventListener('fetch', e => {
  const req = e.request, url = new URL(req.url);
  if (req.method !== 'GET' || url.origin !== location.origin) return;
  const scope = new URL(self.registration.scope);
  const path = url.pathname.startsWith(scope.pathname) ? url.pathname.slice(scope.pathname.length) : url.pathname;
  if (NETWORK_FIRST.includes(path)){
    e.respondWith(caches.open(VERSION).then(cache =>
      fetch(req, {cache:'no-store'}).then(res => {
        if (res.ok) cache.put(path, res.clone());
        return res;
      }).catch(() => cache.match(path).then(hit => hit || Response.error()))
    ));
    return;
  }
  e.respondWith(caches.open(VERSION).then(async cache => {
    // une navigation (avec ?param ou non) retombe sur la page de l'app
    const key = req.mode === 'navigate' ? 'index.html' : req;
    const cached = await cache.match(key, {ignoreSearch: req.mode === 'navigate'});
    const fresh = fetch(req).then(res => {
      if (res.ok) cache.put(key, res.clone());
      return res;
    }).catch(() => cached);
    if (cached){ e.waitUntil(fresh); return cached; }
    return fresh;
  }));
});
