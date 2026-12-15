/* Start Launcher website — small progressive enhancements. No dependencies, no network requests. */
(function () {
  "use strict";

  var root = document.documentElement;
  var THEME_KEY = "sl-theme";
  var darkQuery = window.matchMedia ? window.matchMedia("(prefers-color-scheme: dark)") : null;

  function storedTheme() {
    try {
      var t = localStorage.getItem(THEME_KEY);
      return t === "light" || t === "dark" ? t : null;
    } catch (e) {
      return null;
    }
  }

  function effectiveTheme() {
    var t = root.getAttribute("data-theme");
    if (t === "light" || t === "dark") return t;
    return darkQuery && darkQuery.matches ? "dark" : "light";
  }

  // <picture> sources use (prefers-color-scheme: dark). When the visitor forces a theme,
  // rewrite their media queries so the screenshots match the page theme.
  function syncPictures() {
    var forced = root.getAttribute("data-theme");
    var sources = document.querySelectorAll("picture source[data-theme-source]");
    for (var i = 0; i < sources.length; i++) {
      var s = sources[i];
      if (!s.hasAttribute("data-media")) s.setAttribute("data-media", s.getAttribute("media") || "");
      if (forced === "dark") s.setAttribute("media", "all");
      else if (forced === "light") s.setAttribute("media", "not all");
      else s.setAttribute("media", s.getAttribute("data-media"));
    }
  }

  function updateToggleLabels() {
    var next = effectiveTheme() === "dark" ? "light" : "dark";
    var buttons = document.querySelectorAll(".theme-toggle");
    for (var i = 0; i < buttons.length; i++) {
      buttons[i].setAttribute("aria-label", "Switch to " + next + " theme");
      buttons[i].setAttribute("title", "Switch to " + next + " theme");
    }
  }

  function applyTheme(theme) {
    if (theme) root.setAttribute("data-theme", theme);
    else root.removeAttribute("data-theme");
    syncPictures();
    updateToggleLabels();
  }

  applyTheme(storedTheme());

  if (darkQuery) {
    var onSystemChange = function () { if (!storedTheme()) applyTheme(null); };
    if (darkQuery.addEventListener) darkQuery.addEventListener("change", onSystemChange);
    else if (darkQuery.addListener) darkQuery.addListener(onSystemChange);
  }

  document.addEventListener("click", function (e) {
    var btn = e.target.closest ? e.target.closest(".theme-toggle") : null;
    if (!btn) return;
    var next = effectiveTheme() === "dark" ? "light" : "dark";
    // If the choice equals the system theme, forget it so the site follows the system again.
    var system = darkQuery && darkQuery.matches ? "dark" : "light";
    try {
      if (next === system) localStorage.removeItem(THEME_KEY);
      else localStorage.setItem(THEME_KEY, next);
    } catch (err) { /* storage unavailable: theme applies to this page view only */ }
    applyTheme(next === system ? null : next);
  });

  // ---------- Mobile navigation ----------
  var navToggle = document.querySelector(".nav-toggle");
  var nav = document.getElementById("site-nav");
  if (navToggle && nav) {
    var closeNav = function () {
      nav.classList.remove("is-open");
      navToggle.setAttribute("aria-expanded", "false");
    };
    navToggle.addEventListener("click", function () {
      var open = nav.classList.toggle("is-open");
      navToggle.setAttribute("aria-expanded", open ? "true" : "false");
    });
    document.addEventListener("keydown", function (e) {
      if (e.key === "Escape" && nav.classList.contains("is-open")) {
        closeNav();
        navToggle.focus();
      }
    });
    nav.addEventListener("click", function (e) {
      if (e.target.closest && e.target.closest("a")) closeNav();
    });
  }

  // ---------- Hero examples ----------
  // Each example flies in from the top, stays for SHOW ms, then flies out downwards while the
  // next one comes in. Pauses while hovered/focused or while the tab is hidden, and stops on
  // the first example after MAX_CYCLES rounds so nothing moves forever.
  var rotator = document.querySelector(".rotator");
  var rotItems = rotator ? rotator.querySelectorAll(".rot-item") : [];
  if (rotItems.length > 1) {
    var calm = window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    var SHOW = calm ? 4500 : 2800; // time an example stays fully visible
    var OUT = 450;                 // matches the .is-out transition in styles.css
    var GAP = 120;                 // the next example starts this long after the old one leaves
    var MAX_CYCLES = 3;
    var current = 0, cycles = 0, timer = null, held = false, done = false;

    var show = function (el) {
      el.classList.remove("is-out");
      void el.offsetWidth; // restart from the top position
      el.classList.add("is-in");
    };
    var reset = function (el) {
      // jump back to the start position (above) without animating
      el.style.transition = "none";
      el.classList.remove("is-out");
      void el.offsetWidth;
      el.style.transition = "";
    };
    var schedule = function () {
      clearTimeout(timer);
      if (!held && !done && !document.hidden) timer = setTimeout(advance, SHOW);
    };
    var advance = function () {
      var old = rotItems[current];
      current = (current + 1) % rotItems.length;
      if (current === 0 && ++cycles >= MAX_CYCLES) done = true;
      var next = rotItems[current];
      old.classList.remove("is-in");
      old.classList.add("is-out");
      setTimeout(function () { reset(old); }, OUT + 50);
      setTimeout(function () { show(next); schedule(); }, GAP);
    };

    // Let the first example fly in too.
    requestAnimationFrame(function () { requestAnimationFrame(function () { show(rotItems[0]); schedule(); }); });

    var hold = function () { held = true; clearTimeout(timer); };
    var release = function () { held = false; schedule(); };
    rotator.addEventListener("mouseenter", hold);
    rotator.addEventListener("mouseleave", release);
    rotator.addEventListener("focusin", hold);
    rotator.addEventListener("focusout", release);
    document.addEventListener("visibilitychange", function () {
      if (document.hidden) clearTimeout(timer); else schedule();
    });
  }

  // ---------- Scroll story (home page) ----------
  // The step whose top has passed the middle of the viewport is the current one. Its index
  // decides which layers of the sticky stage are shown (see .story-stage in styles.css).
  // --enter tilts the stage up as the story scrolls in; --fill drives the step rail.
  var story = document.querySelector(".story");
  if (story) {
    var steps = story.querySelectorAll(".story-step");
    var grid = story.querySelector(".story-grid");
    var stage = story.querySelector(".story-stage");
    var rail = story.querySelectorAll(".stage-rail li");
    var layer = function (name) { return story.querySelector(".layer-" + name); };
    var L = { main: layer("main"), editor: layer("editor"), templates: layer("templates"), search: layer("search"), scene: layer("scene") };
    // which layers each step shows; "behind" = visible but pushed back
    var SCENES = [
      { main: "shown" },
      { main: "behind", editor: "shown" },
      { main: "behind", templates: "shown" },
      { search: "shown" },
      { scene: "shown" }
    ];
    var still = window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    var currentStep = -1, ticking = false;

    var setStep = function (n) {
      currentStep = n;
      story.setAttribute("data-step", String(n));
      for (var i = 0; i < steps.length; i++) steps[i].classList.toggle("is-active", i === n);
      for (var i2 = 0; i2 < rail.length; i2++) rail[i2].classList.toggle("is-current", i2 === n);
      var scene = SCENES[n] || {};
      for (var k in L) {
        if (!L[k]) continue;
        L[k].classList.toggle("is-shown", scene[k] === "shown");
        L[k].classList.toggle("is-behind", scene[k] === "behind");
      }
    };

    var update = function () {
      ticking = false;
      var vh = window.innerHeight;
      var line = vh * 0.5, active = 0, frac = 0;
      for (var i = 0; i < steps.length; i++) {
        var r = steps[i].getBoundingClientRect();
        if (r.top < line) { active = i; frac = Math.min(1, (line - r.top) / Math.max(1, r.height)); }
      }
      if (active !== currentStep) setStep(active);
      for (var j = 0; j < rail.length; j++) {
        rail[j].style.setProperty("--fill", j < active ? "1" : j === active ? frac.toFixed(3) : "0");
      }
      if (stage && grid && !still) {
        var top = grid.getBoundingClientRect().top - 69;
        var enter = 1 - Math.max(0, Math.min(1, top / (vh * 0.6)));
        stage.style.setProperty("--enter", enter.toFixed(3));
      }
    };
    var request = function () {
      if (!ticking) { ticking = true; requestAnimationFrame(update); }
    };
    setStep(0);
    update();
    window.addEventListener("scroll", request, { passive: true });
    window.addEventListener("resize", request);
  }

  // ---------- Full-screen snaps (home page, wide screens) ----------
  // The hero, the demo video, the features and the closing screen each fill (at least) a screen.
  // Scrolling between them glides a whole screen at a time: hero -> story start, then
  // last story step -> video -> features -> closing, and back up the same way. A panel taller
  // than the screen scrolls normally until its end is in view. Inside the story it is normal too.
  var hero = document.querySelector(".home .hero");
  var storyEl = document.getElementById("how-it-works");
  if (hero && storyEl && window.matchMedia) {
    var wide = window.matchMedia("(min-width: 960px)");
    var calm = window.matchMedia("(prefers-reduced-motion: reduce)");
    var storySteps = storyEl.querySelectorAll(".story-step");
    var header = document.querySelector(".site-header");
    // consecutive full-screen panels after the story; the last story step is the first one
    var chain = [storySteps[storySteps.length - 1], document.getElementById("demo"),
      document.getElementById("features"), document.getElementById("closing")].filter(Boolean);
    var glideUntil = 0;
    var gliding = function () { return Date.now() < glideUntil; };
    var headerH = function () { return header ? header.offsetHeight : 0; };
    // scroll position at which el's top meets the bottom of the sticky header
    var topOf = function (el) {
      return Math.round(el.getBoundingClientRect().top + window.scrollY - headerH());
    };
    var glide = function (y) {
      glideUntil = Date.now() + (calm.matches ? 50 : 900);
      window.scrollTo({ top: y, behavior: calm.matches ? "auto" : "smooth" });
    };
    // returns true when it handled the scroll
    var snap = function (down) {
      if (!wide.matches) return false;
      var y = window.scrollY, story = topOf(storyEl), screenH = window.innerHeight - headerH();
      if (down && y < story - 4) { glide(story); return true; }
      if (!down && y > 0 && y <= story + 4) { glide(0); return true; }
      for (var i = 0; i + 1 < chain.length; i++) {
        var a = topOf(chain[i]), b = topOf(chain[i + 1]);
        if (down && y >= a - 4 && y < b - 4 && y + screenH >= b - 4) { glide(b); return true; }
        var back = Math.max(a, b - screenH); // where A's end fills the screen
        if (!down && y > back + 4 && y <= b + 4) { glide(back); return true; }
      }
      return false;
    };
    window.addEventListener("wheel", function (e) {
      if (e.ctrlKey || Math.abs(e.deltaY) < Math.abs(e.deltaX)) return;
      // swallow the wheel while gliding, and the trackpad's inertia right after it
      if (gliding()) { e.preventDefault(); glideUntil = Math.max(glideUntil, Date.now() + 180); return; }
      if (e.deltaY !== 0 && snap(e.deltaY > 0)) e.preventDefault();
    }, { passive: false });
    window.addEventListener("keydown", function (e) {
      var t = e.target;
      if (e.altKey || e.ctrlKey || e.metaKey || (t && (t.isContentEditable || /^(INPUT|TEXTAREA|SELECT|BUTTON|VIDEO)$/.test(t.tagName)))) return;
      var down = e.key === "PageDown" || e.key === "ArrowDown" || (e.key === " " && !e.shiftKey);
      var up = e.key === "PageUp" || e.key === "ArrowUp" || (e.key === " " && e.shiftKey);
      if ((down || up) && (gliding() || snap(down))) e.preventDefault();
    });
  }

  // ---------- Full-screen demo video (home page) ----------
  // Plays muted and looped while at least 40% of it is on screen, pauses when it leaves.
  // With reduced motion it waits for the Play button. Pause is remembered for the page view.
  var demoVideo = document.querySelector(".demo-video");
  var demoToggle = document.querySelector(".demo-toggle");
  if (demoVideo && demoToggle && "IntersectionObserver" in window) {
    var userPaused = !!(window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches);
    var inView = false;
    var label = demoToggle.querySelector("span");
    var syncToggle = function () {
      var paused = demoVideo.paused;
      demoToggle.classList.toggle("is-paused", paused);
      label.textContent = paused ? "Play" : "Pause";
    };
    var tryPlay = function () {
      var p = demoVideo.play();
      if (p && p.catch) p.catch(function () { syncToggle(); });
    };
    demoToggle.hidden = false;
    syncToggle();
    demoVideo.addEventListener("play", syncToggle);
    demoVideo.addEventListener("pause", syncToggle);
    demoToggle.addEventListener("click", function () {
      if (demoVideo.paused) { userPaused = false; tryPlay(); }
      else { userPaused = true; demoVideo.pause(); }
    });
    new IntersectionObserver(function (entries) {
      inView = entries[0].isIntersecting;
      if (inView && !userPaused) tryPlay();
      else if (!inView && !demoVideo.paused) demoVideo.pause();
    }, { threshold: 0.4 }).observe(demoVideo);
    // the lightbox plays the same file with sound controls; stop the background copy meanwhile
    var watch = document.querySelector(".demo-watch");
    if (watch) watch.addEventListener("click", function () { if (!demoVideo.paused) demoVideo.pause(); });
    document.addEventListener("close", function (e) {
      if (e.target.classList && e.target.classList.contains("lightbox-video") && inView && !userPaused) tryPlay();
    }, true);
  }

  // ---------- Reveal on scroll ----------
  var reveals = document.querySelectorAll(".reveal");
  if (reveals.length) {
    if ("IntersectionObserver" in window) {
      var io = new IntersectionObserver(function (entries) {
        for (var i = 0; i < entries.length; i++) {
          if (entries[i].isIntersecting) {
            entries[i].target.classList.add("is-visible");
            io.unobserve(entries[i].target);
          }
        }
      }, { rootMargin: "0px 0px -8% 0px" });
      for (var r = 0; r < reveals.length; r++) io.observe(reveals[r]);
    } else {
      for (var r2 = 0; r2 < reveals.length; r2++) reveals[r2].classList.add("is-visible");
    }
  }

  // ---------- Screenshot lightbox ----------
  // Screenshots are links to the image file (no-JS fallback). With JS they open in a modal
  // <dialog> instead, using the image that is currently shown (light or dark).
  var shotLinks = document.querySelectorAll("a.shot-link");
  if (shotLinks.length && typeof HTMLDialogElement === "function") {
    var box = document.createElement("dialog");
    box.className = "lightbox";
    box.setAttribute("aria-label", "Screenshot");
    box.innerHTML =
      '<button class="lightbox-close" type="button" aria-label="Close">' +
      '<svg aria-hidden="true" focusable="false" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"><path d="M6 6l12 12M18 6L6 18"/></svg>' +
      "</button><img alt=\"\">";
    document.body.appendChild(box);
    var boxImg = box.querySelector("img");

    // Fit the image to the window, enlarging small screenshots up to 1.6x.
    var fit = function () {
      var nw = boxImg.naturalWidth, nh = boxImg.naturalHeight;
      if (!nw || !nh) return;
      var scale = Math.min((window.innerWidth - 48) / nw, (window.innerHeight - 48) / nh, 1.6);
      boxImg.style.width = Math.round(nw * scale) + "px";
    };
    boxImg.addEventListener("load", fit);
    window.addEventListener("resize", function () { if (box.open) fit(); });

    var openShot = function (e) {
      if (e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return; // let "open in new tab" work
      var img = this.querySelector("img");
      if (!img) return;
      e.preventDefault();
      boxImg.src = img.currentSrc || img.src;
      boxImg.alt = img.alt;
      box.showModal();
    };
    for (var s = 0; s < shotLinks.length; s++) shotLinks[s].addEventListener("click", openShot);

    // Any click (image, backdrop or the button) closes it; Esc is handled by <dialog>.
    box.addEventListener("click", function () { box.close(); });
    box.addEventListener("close", function () { boxImg.removeAttribute("src"); });
  }

  // ---------- Demo video lightbox ----------
  // The tile links to the mp4 (no-JS fallback). With JS it opens the video in a modal <dialog>.
  var videoTiles = document.querySelectorAll("a[data-video-lightbox]");
  if (videoTiles.length && typeof HTMLDialogElement === "function") {
    var vbox = document.createElement("dialog");
    vbox.className = "lightbox lightbox-video";
    vbox.setAttribute("aria-label", "Demo video");
    vbox.innerHTML =
      '<button class="lightbox-close" type="button" aria-label="Close">' +
      '<svg aria-hidden="true" focusable="false" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"><path d="M6 6l12 12M18 6L6 18"/></svg>' +
      '</button><video controls playsinline preload="none"></video>';
    document.body.appendChild(vbox);
    var vboxVideo = vbox.querySelector("video");

    // On phones and tablets the video goes straight to fullscreen, locked to landscape where the
    // browser allows it (Android Chrome). iPhone Safari has no element fullscreen and no
    // orientation lock: without `playsinline` it plays in its native fullscreen player, which
    // turns with the device.
    var isTouch = !!(window.matchMedia && window.matchMedia("(hover: none) and (pointer: coarse)").matches);
    if (isTouch) vboxVideo.removeAttribute("playsinline");
    var fsElement = function () { return document.fullscreenElement || document.webkitFullscreenElement; };
    var enterFullscreen = function () {
      var req = vboxVideo.requestFullscreen || vboxVideo.webkitRequestFullscreen;
      if (!req) return; // iPhone: handled by the missing playsinline
      try {
        var p = req.call(vboxVideo);
        var lock = function () {
          if (screen.orientation && screen.orientation.lock) {
            return screen.orientation.lock("landscape").catch(function () {});
          }
        };
        if (p && p.then) p.then(lock).catch(function () {}); else lock();
      } catch (err) { /* fullscreen refused: the dialog still shows the video */ }
    };
    var onFullscreenExit = function () {
      if (!fsElement() && vbox.open) vbox.close();
    };
    document.addEventListener("fullscreenchange", onFullscreenExit);
    document.addEventListener("webkitfullscreenchange", onFullscreenExit);
    vboxVideo.addEventListener("webkitendfullscreen", function () { if (vbox.open) vbox.close(); });

    var openVideo = function (e) {
      if (e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
      e.preventDefault();
      var img = this.querySelector("img");
      if (img) vboxVideo.poster = img.currentSrc || img.src;
      vboxVideo.src = this.getAttribute("href");
      vbox.showModal();
      if (isTouch) enterFullscreen(); // must run inside the tap, before any await
      var p = vboxVideo.play();
      if (p && p.catch) p.catch(function () {});
    };
    for (var v = 0; v < videoTiles.length; v++) videoTiles[v].addEventListener("click", openVideo);

    // Clicks on the backdrop or the close button close it; clicks on the video use its controls.
    vbox.addEventListener("click", function (e) { if (e.target !== vboxVideo) vbox.close(); });
    vbox.addEventListener("close", function () {
      if (screen.orientation && screen.orientation.unlock) {
        try { screen.orientation.unlock(); } catch (err) { /* not locked */ }
      }
      if (fsElement()) {
        var exit = document.exitFullscreen || document.webkitExitFullscreen;
        if (exit) { var q = exit.call(document); if (q && q.catch) q.catch(function () {}); }
      }
      vboxVideo.pause();
      vboxVideo.removeAttribute("src");
      vboxVideo.load();
    });
  }
})();
