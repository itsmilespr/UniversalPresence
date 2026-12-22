/* ==========================================================================
   UniversalPresence — RESONANCE shared JavaScript
   No frameworks, no dependencies.
   ========================================================================== */

(function () {
  'use strict';

  var Resonance = window.Resonance || {};
  window.Resonance = Resonance;

  /* ---------- Mobile menu ---------- */
  Resonance.initMobileMenu = function () {
    var menuBtn = document.querySelector('.menu-toggle');
    var mobileNav = document.getElementById('mobileNav');
    if (!menuBtn || !mobileNav) return;

    menuBtn.addEventListener('click', function () {
      var open = mobileNav.classList.toggle('open');
      menuBtn.setAttribute('aria-expanded', open ? 'true' : 'false');
    });

    mobileNav.querySelectorAll('a').forEach(function (a) {
      a.addEventListener('click', function () {
        mobileNav.classList.remove('open');
        menuBtn.setAttribute('aria-expanded', 'false');
      });
    });

    document.addEventListener('keydown', function (e) {
      if (e.key === 'Escape' && mobileNav.classList.contains('open')) {
        mobileNav.classList.remove('open');
        menuBtn.setAttribute('aria-expanded', 'false');
        menuBtn.focus();
      }
    });
  };

  /* ---------- Version fetch ---------- */
  Resonance.fetchVersion = function () {
    fetch('https://api.github.com/repos/itsmilespr/UniversalPresence/releases/latest')
      .then(function (r) { return r.ok ? r.json() : null; })
      .then(function (data) {
        if (!data || !data.tag_name) return;
        var version = String(data.tag_name).replace(/^v/, '');
        if (!version) return;
        document.querySelectorAll('[data-version]').forEach(function (el) {
          el.textContent = 'v' + version;
        });
        document.querySelectorAll('[data-version-title]').forEach(function (el) {
          el.textContent = 'Universal Presence ' + version;
        });
      })
      .catch(function () {});
  };

  /* ---------- Copy buttons with aria-live ---------- */
  Resonance.initCopyButtons = function (selector) {
    var pres = document.querySelectorAll(selector || '.content pre');
    pres.forEach(function (pre) {
      if (pre.parentNode && pre.parentNode.classList && pre.parentNode.classList.contains('pre-wrap')) return;

      var wrap = document.createElement('div');
      wrap.className = 'pre-wrap';
      pre.parentNode.insertBefore(wrap, pre);
      wrap.appendChild(pre);

      var status = document.createElement('span');
      status.className = 'copy-status';
      status.setAttribute('aria-live', 'polite');
      status.setAttribute('role', 'status');
      wrap.appendChild(status);

      var btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'copy-btn';
      btn.textContent = 'Copy';
      btn.addEventListener('click', function () {
        if (!navigator.clipboard) {
          status.textContent = 'Not supported';
          status.classList.add('show');
          setTimeout(function () { status.classList.remove('show'); }, 1400);
          return;
        }
        navigator.clipboard.writeText(pre.textContent).then(function () {
          btn.textContent = 'Copied';
          status.textContent = 'Copied to clipboard';
          status.classList.add('show');
          setTimeout(function () {
            btn.textContent = 'Copy';
            status.classList.remove('show');
          }, 1400);
        }).catch(function () {
          status.textContent = 'Copy failed';
          status.classList.add('show');
          setTimeout(function () { status.classList.remove('show'); }, 1400);
        });
      });
      wrap.appendChild(btn);
    });
  };

  /* ---------- Showcase tabs ---------- */
  Resonance.initShowcaseTabs = function () {
    var tabs = Array.prototype.slice.call(document.querySelectorAll('.showcase-tab'));
    if (!tabs.length) return;
    tabs.forEach(function (btn, i) {
      if (!btn.hasAttribute('tabindex')) btn.setAttribute('tabindex', btn.classList.contains('active') ? '0' : '-1');
    });
    function activate(btn) {
      var id = btn.getAttribute('data-show');
      tabs.forEach(function (b) {
        b.classList.remove('active');
        b.setAttribute('aria-selected', 'false');
        b.setAttribute('tabindex', '-1');
      });
      document.querySelectorAll('.showcase-panel').forEach(function (p) { p.classList.remove('active'); });
      btn.classList.add('active');
      btn.setAttribute('aria-selected', 'true');
      btn.setAttribute('tabindex', '0');
      btn.focus();
      var panel = document.querySelector('.showcase-panel[data-panel="' + id + '"]');
      if (panel) panel.classList.add('active');
    }
    tabs.forEach(function (btn) {
      btn.addEventListener('click', function () { activate(btn); });
      btn.addEventListener('keydown', function (e) {
        var i = tabs.indexOf(btn);
        var target = null;
        if (e.key === 'ArrowRight') target = tabs[(i + 1) % tabs.length];
        else if (e.key === 'ArrowLeft') target = tabs[(i - 1 + tabs.length) % tabs.length];
        else if (e.key === 'Home') target = tabs[0];
        else if (e.key === 'End') target = tabs[tabs.length - 1];
        if (target) {
          e.preventDefault();
          activate(target);
        }
      });
    });
  };

  /* ---------- Demo tabs (hero preview) ---------- */
  Resonance.initDemoTabs = function (renderCallback) {
    var tabs = Array.prototype.slice.call(document.querySelectorAll('.demo-tab'));
    if (!tabs.length) return;
    tabs.forEach(function (btn) {
      if (!btn.hasAttribute('tabindex')) btn.setAttribute('tabindex', btn.classList.contains('active') ? '0' : '-1');
      if (!btn.hasAttribute('aria-selected')) btn.setAttribute('aria-selected', btn.classList.contains('active') ? 'true' : 'false');
    });
    function activate(btn) {
      tabs.forEach(function (b) {
        b.classList.remove('active');
        b.setAttribute('aria-selected', 'false');
        b.setAttribute('tabindex', '-1');
      });
      btn.classList.add('active');
      btn.setAttribute('aria-selected', 'true');
      btn.setAttribute('tabindex', '0');
      btn.focus();
      if (typeof renderCallback === 'function') renderCallback(Number(btn.getAttribute('data-demo')) || 0);
    }
    tabs.forEach(function (btn) {
      btn.addEventListener('click', function () { activate(btn); });
      btn.addEventListener('keydown', function (e) {
        var i = tabs.indexOf(btn);
        var target = null;
        if (e.key === 'ArrowRight') target = tabs[(i + 1) % tabs.length];
        else if (e.key === 'ArrowLeft') target = tabs[(i - 1 + tabs.length) % tabs.length];
        else if (e.key === 'Home') target = tabs[0];
        else if (e.key === 'End') target = tabs[tabs.length - 1];
        if (target) {
          e.preventDefault();
          activate(target);
        }
      });
    });
  };

  /* ---------- Reduced motion check ---------- */
  Resonance.prefersReducedMotion = function () {
    return window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  };

  /* ---------- Auto init common ---------- */
  document.addEventListener('DOMContentLoaded', function () {
    Resonance.initMobileMenu();
    Resonance.fetchVersion();
    Resonance.initShowcaseTabs();
  });
})();