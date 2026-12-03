// Sets the theme before first paint; src/shared/lib/theme.ts keeps it afterwards.
// A separate file, not an inline script: the production CSP allows scripts from 'self' only.
;(() => {
  let t
  try {
    t = localStorage.getItem('tidysense.theme')
  } catch {
    // Storage may be unavailable; fall back to the system preference.
  }
  if (t !== 'light' && t !== 'dark') t = matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light'
  document.documentElement.dataset.theme = t
  if (t === 'dark') document.querySelector('meta[name="theme-color"]')?.setAttribute('content', '#0f1720')
  // Vite rewrites the preload URLs to the same hashed URLs used by PhotoHero.
  // Only the resolved theme's link matches, so the other image is not downloaded.
  document.querySelector('link[data-hero-theme="' + t + '"]')?.setAttribute('media', 'all')
})()
