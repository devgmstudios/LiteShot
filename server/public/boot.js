// Runs before the page paints: lets the CSS hold cards back until they rise into view.
document.documentElement.classList.add('js');

// Google Tag Manager (GTM-T867KJTX): visit counts for securescreenshot.com. It lives in a file rather than inline
// so every page's Content-Security-Policy can keep refusing inline scripts, and it loads only once the page has
// finished, so it never slows the page down. The app never loads it, and neither does file.securescreenshot.com,
// where shared screenshots open.
window.dataLayer = window.dataLayer || [];
function gtag() { dataLayer.push(arguments); }
gtag('js', new Date());
addEventListener('load', () => {
  const add = () => {
    const s = document.createElement('script');
    s.async = true;
    s.src = 'https://www.googletagmanager.com/gtm.js?id=GTM-T867KJTX';
    document.head.append(s);
  };
  if ('requestIdleCallback' in window) requestIdleCallback(add, { timeout: 2000 }); else setTimeout(add, 0);
});
