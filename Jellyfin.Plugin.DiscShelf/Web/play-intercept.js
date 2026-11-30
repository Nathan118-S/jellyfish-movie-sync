/*
 * Disc Shelf - "Rent this disc" when Play is pressed.
 *
 * Loaded into Jellyfin's web app (also used by the desktop and Android/iOS apps) as a
 * "pre-play interceptor" plugin, the same mechanism as the built-in "Are you still watching?" prompt.
 * Before anything plays, it asks the server whether the item is a shelf disc. If it is, playback of the
 * stand-in title card is cancelled and a pop-up offers to rent the disc instead.
 *
 * It also takes over the Trailer button (for YouTube trailers) with a sturdier player: the server says which
 * trailers YouTube will actually embed, the embed sends the referrer YouTube requires, and viewers can switch
 * between trailers or open one on YouTube instead of getting Jellyfin's generic "Playback Error".
 */
(function () {
    'use strict';

    var STYLE_ID = 'discShelfRentStyle';
    var CSS = [
        '.dsr-backdrop{position:fixed;inset:0;z-index:100000;background:rgba(0,0,0,.72);display:flex;align-items:center;justify-content:center;padding:1rem;animation:dsrIn .15s ease-out}',
        '@keyframes dsrIn{from{opacity:0}to{opacity:1}}',
        '.dsr-dialog{background:#202020;color:#eee;border-radius:.6rem;max-width:640px;width:100%;max-height:calc(100vh - 2rem);overflow:auto;box-shadow:0 20px 60px rgba(0,0,0,.6);display:grid;grid-template-columns:170px 1fr;gap:1.4rem;padding:1.4rem;font-family:inherit}',
        '.dsr-poster{width:100%;aspect-ratio:2/3;object-fit:cover;border-radius:.35rem;background:#333;display:block}',
        '.dsr-body{display:flex;flex-direction:column;gap:.55rem;min-width:0}',
        '.dsr-kicker{font-size:.8rem;letter-spacing:.08em;text-transform:uppercase;color:#00a4dc;font-weight:700}',
        '.dsr-title{font-size:1.45rem;font-weight:700;line-height:1.2;margin:0}',
        '.dsr-meta{color:#aaa;font-size:.92rem}',
        '.dsr-pill{align-self:flex-start;display:inline-flex;align-items:center;gap:.4em;padding:.25em .75em;border-radius:999px;font-size:.85rem;font-weight:600;background:#2c2c2c}',
        '.dsr-pill:before{content:"";width:.5em;height:.5em;border-radius:50%;background:currentColor}',
        '.dsr-ok{color:#3fb950}.dsr-out{color:#e3a008}.dsr-mine{color:#00a4dc}.dsr-late{color:#f85149}',
        '.dsr-terms{background:#2a2a2a;border-radius:.4rem;padding:.75rem .9rem;font-size:.92rem;line-height:1.45}',
        '.dsr-terms b{display:block;font-size:1.02rem;margin-bottom:.2rem}',
        '.dsr-terms .dsr-sub{color:#aaa;white-space:pre-wrap}',
        '.dsr-note{width:100%;box-sizing:border-box;padding:.55rem .65rem;border-radius:.3rem;border:1px solid #3a3a3a;background:#2a2a2a;color:#eee;font:inherit;font-size:.92rem}',
        '.dsr-note:focus{outline:none;border-color:#00a4dc}',
        '.dsr-actions{display:flex;flex-wrap:wrap;gap:.6rem;margin-top:.3rem;align-items:center}',
        '.dsr-btn{font:inherit;font-weight:600;border:0;border-radius:.3rem;padding:.65rem 1.3rem;cursor:pointer;background:#00a4dc;color:#fff}',
        '.dsr-btn:focus{outline:3px solid rgba(0,164,220,.5);outline-offset:2px}',
        '.dsr-btn.dsr-2{background:#333;color:#eee}',
        '.dsr-btn:disabled{opacity:.55;cursor:default}',
        '.dsr-link{color:#aaa;font-size:.88rem;margin-left:auto}',
        '.dsr-msg{padding:.6rem .8rem;border-radius:.35rem;font-size:.92rem;background:rgba(63,185,80,.14);border:1px solid rgba(63,185,80,.4)}',
        '.dsr-msg.dsr-err{background:rgba(248,81,73,.14);border-color:rgba(248,81,73,.4)}',
        '@media (max-width:560px){.dsr-dialog{grid-template-columns:1fr;padding:1.1rem}.dsr-poster{display:none}}',
        '.dst-backdrop{position:fixed;inset:0;z-index:100001;background:#000;display:flex;flex-direction:column;color:#eee;animation:dsrIn .15s ease-out}',
        '.dst-bar{display:flex;align-items:center;gap:.6rem;padding:.6rem 1rem;background:rgba(20,20,20,.95);flex-wrap:wrap}',
        '.dst-title{flex:1 1 12rem;min-width:0;font-weight:600;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}',
        '.dst-title small{display:block;font-weight:400;color:#aaa;font-size:.82rem}',
        '.dst-bar .dsr-btn{padding:.45rem .9rem;font-size:.9rem}',
        '.dst-stage{flex:1;display:flex;align-items:center;justify-content:center;min-height:0;padding:0 1rem 1rem}',
        '.dst-frame{width:100%;max-width:calc((100vh - 7rem) * 16 / 9);aspect-ratio:16/9;border:0;background:#111;border-radius:.3rem}',
        '.dst-note{color:#aaa;font-size:.82rem;padding:0 1rem .8rem;text-align:center}'
    ].join('\n');

    function addStyle() {
        if (!document.getElementById(STYLE_ID)) {
            var s = document.createElement('style');
            s.id = STYLE_ID;
            s.textContent = CSS;
            document.head.appendChild(s);
        }
    }

    function el(tag, props, children) {
        var n = document.createElement(tag);
        Object.keys(props || {}).forEach(function (k) {
            if (k === 'text') { n.textContent = props[k]; }
            else if (k === 'className') { n.className = props[k]; }
            else if (k.indexOf('on') === 0) { n.addEventListener(k.substring(2), props[k]); }
            else { n.setAttribute(k, props[k]); }
        });
        (children || []).forEach(function (c) { if (c) { n.appendChild(c); } });
        return n;
    }

    function fmtDate(iso) {
        return new Date(iso).toLocaleDateString(undefined, { weekday: 'short', month: 'short', day: 'numeric' });
    }

    function money(t, v) {
        return v > 0 ? t.CurrencySymbol + Number(v).toFixed(2) : 'Free';
    }

    function runtime(min) {
        return min ? Math.floor(min / 60) + 'h ' + (min % 60) + 'm' : null;
    }

    function DiscShelfPlugin(deps) {
        this.name = 'Disc Shelf rentals';
        this.id = 'discshelfrent';
        this.type = 'preplayintercept';
        this.priority = -100;
        this.deps = deps || {};
        window.__discShelf = window.__discShelf || {};
        window.__discShelf.registered = true;
        this.installTrailerPlayer();
    }

    // Replace playbackManager.playTrailers for YouTube trailers; local trailer files still use Jellyfin's player.
    DiscShelfPlugin.prototype.installTrailerPlayer = function () {
        var self = this;
        var pm = this.deps.playbackManager;
        if (!pm || typeof pm.playTrailers !== 'function') {
            window.__discShelf.trailers = 'Jellyfin\'s web app didn\'t give the add-on its playback manager';
            return;
        }

        if (pm.__discShelfTrailers) {
            return;
        }

        window.__discShelf.trailers = true;

        var original = pm.playTrailers.bind(pm);
        pm.__discShelfTrailers = true;
        pm.playTrailers = function (item) {
            if (!item || !item.Id || item.LocalTrailerCount) {
                return original(item);
            }

            var apiClient = self.apiClient(item);
            return self.request(apiClient, 'GET', 'DiscShelf/Trailers/' + item.Id, null, 8000).then(function (list) {
                if (!list || !list.Enabled) {
                    return original(item);
                }

                self.showTrailers(item, list);
            }, function (err) {
                console.warn('[DiscShelf] trailer lookup failed, using Jellyfin\'s player', err);
                return original(item);
            });
        };
    };

    DiscShelfPlugin.prototype.showTrailers = function (item, list) {
        addStyle();
        var trailers = list.Trailers || [];
        var index = 0;
        var previousFocus = document.activeElement;
        var backdrop = el('div', { className: 'dst-backdrop', role: 'dialog', 'aria-modal': 'true', 'aria-label': 'Trailer' });
        var title = el('div', { className: 'dst-title' });
        var prev = el('button', { className: 'dsr-btn dsr-2', text: '‹ Previous', 'aria-label': 'Previous trailer' });
        var next = el('button', { className: 'dsr-btn dsr-2', text: 'Next ›', 'aria-label': 'Next trailer' });
        var open = el('a', { className: 'dsr-btn dsr-2', target: '_blank', rel: 'noopener', text: 'Open on YouTube', style: 'text-decoration:none' });
        var closeBtn = el('button', { className: 'dsr-btn', text: 'Close', 'aria-label': 'Close trailer' });
        var stage = el('div', { className: 'dst-stage' });
        var note = el('div', { className: 'dst-note' });
        backdrop.appendChild(el('div', { className: 'dst-bar' }, [title, prev, next, open, closeBtn]));
        backdrop.appendChild(stage);
        backdrop.appendChild(note);

        function close() {
            document.removeEventListener('keydown', onKey, true);
            backdrop.remove();
            if (previousFocus && previousFocus.focus) { previousFocus.focus(); }
        }

        function onKey(e) {
            if (e.key === 'Escape' || e.key === 'Backspace' || e.key === 'BrowserBack' || e.key === 'GoBack') {
                e.preventDefault();
                e.stopPropagation();
                close();
            }
        }

        function show(i) {
            index = i;
            var t = trailers[i];
            stage.innerHTML = '';
            title.textContent = '';
            title.appendChild(document.createTextNode((list.Title || item.Name || '') + ' - Trailer'));
            title.appendChild(el('small', { text: t.Name + (trailers.length > 1 ? '  (' + (i + 1) + ' of ' + trailers.length + ')' : '') }));
            var frame = document.createElement('iframe');
            // Jellyfin's page says "no-referrer"; YouTube refuses embeds without one (error 153), so allow
            // the origin (only) to be sent for this frame.
            frame.referrerPolicy = 'strict-origin-when-cross-origin';
            frame.setAttribute('allow', 'autoplay; encrypted-media; picture-in-picture; fullscreen');
            frame.setAttribute('allowfullscreen', '');
            frame.className = 'dst-frame';
            frame.title = t.Name;
            frame.src = 'https://www.youtube.com/embed/' + encodeURIComponent(t.Key) + '?autoplay=1&rel=0&playsinline=1&modestbranding=1';
            stage.appendChild(frame);
            open.href = t.Url;
            prev.disabled = i === 0;
            next.disabled = i >= trailers.length - 1;
            prev.style.display = next.style.display = trailers.length > 1 ? '' : 'none';
            note.textContent = 'If this one won\'t play, try ' + (trailers.length > 1 ? 'Next, or ' : '') + 'Open on YouTube.';
        }

        prev.addEventListener('click', function () { if (index > 0) { show(index - 1); } });
        next.addEventListener('click', function () { if (index < trailers.length - 1) { show(index + 1); } });
        closeBtn.addEventListener('click', close);
        document.addEventListener('keydown', onKey, true);

        if (!trailers.length) {
            title.textContent = (list.Title || item.Name || '') + ' - Trailer';
            prev.style.display = next.style.display = open.style.display = 'none';
            stage.appendChild(el('div', { className: 'dsr-terms', style: 'max-width:32rem' }, [
                el('b', { text: 'No playable trailer' }),
                el('div', { className: 'dsr-sub', text: list.Blocked
                    ? (list.Blocked === 1
                        ? 'This movie\'s trailer can\'t play here: YouTube has removed it or doesn\'t allow it outside youtube.com.'
                        : 'None of this movie\'s ' + list.Blocked + ' trailers can play here: YouTube has removed them or doesn\'t allow them outside youtube.com.')
                    : 'This movie has no YouTube trailer.' })
            ]));
        } else {
            show(0);
            if (list.Blocked) {
                note.textContent += ' (' + list.Blocked + ' trailer' + (list.Blocked === 1 ? ' was' : 's were') + ' skipped because YouTube won\'t play ' + (list.Blocked === 1 ? 'it' : 'them') + ' here.)';
            }
        }

        document.body.appendChild(backdrop);
        setTimeout(function () { closeBtn.focus(); }, 0);
    };

    DiscShelfPlugin.prototype.apiClient = function (item) {
        var sc = this.deps.ServerConnections || {};
        return (item && item.ServerId && sc.getApiClient && sc.getApiClient(item.ServerId))
            || (sc.currentApiClient && sc.currentApiClient())
            || window.ApiClient;
    };

    DiscShelfPlugin.prototype.request = function (apiClient, method, path, body, timeoutMs) {
        var ctrl = window.AbortController ? new AbortController() : null;
        var timer = ctrl && timeoutMs ? setTimeout(function () { ctrl.abort(); }, timeoutMs) : null;
        return fetch(apiClient.getUrl(path), {
            method: method,
            headers: { 'Content-Type': 'application/json', 'Authorization': 'MediaBrowser Token="' + apiClient.accessToken() + '"' },
            body: body ? JSON.stringify(body) : undefined,
            signal: ctrl ? ctrl.signal : undefined
        }).then(function (r) {
            if (timer) { clearTimeout(timer); }
            return r.text().then(function (t) {
                if (!r.ok) {
                    var m = t;
                    try { var j = JSON.parse(t); m = typeof j === 'string' ? j : (j.title || t); } catch (e) { /* plain text */ }
                    throw new Error(m || r.statusText);
                }
                return t ? JSON.parse(t) : null;
            });
        });
    };

    DiscShelfPlugin.prototype.intercept = function (options) {
        var self = this;
        var item = options && options.item;
        if (!item || item.Type !== 'Movie' || !item.Id) {
            return Promise.resolve();
        }

        var apiClient = this.apiClient(item);
        if (!apiClient) {
            return Promise.resolve();
        }

        // If the server can't be asked quickly, never block playback.
        return this.request(apiClient, 'GET', 'DiscShelf/Rentals/PlayCheck/' + item.Id, null, 4000).then(function (check) {
            if (!check || !check.Intercept) {
                return;
            }

            if (self.deps.loading) { self.deps.loading.hide(); }
            self.show(apiClient, item, check);
            // Cancel playback of the stand-in title card; the pop-up takes over.
            return Promise.reject();
        }, function (err) {
            console.warn('[DiscShelf] play check failed, playing normally', err);
        });
    };

    DiscShelfPlugin.prototype.show = function (apiClient, item, check) {
        var self = this;
        addStyle();
        var previousFocus = document.activeElement;
        var disc = check.Disc;
        var t = check.Terms;
        var backdrop = el('div', { className: 'dsr-backdrop', role: 'dialog', 'aria-modal': 'true', 'aria-label': 'Rent ' + disc.Title });
        var body = el('div', { className: 'dsr-body' });
        var dialog = el('div', { className: 'dsr-dialog' }, [
            el('img', { className: 'dsr-poster', alt: '', src: apiClient.getUrl('Items/' + item.Id + '/Images/Primary', { fillHeight: 480, quality: 90 }) }),
            body
        ]);
        backdrop.appendChild(dialog);

        function close() {
            document.removeEventListener('keydown', onKey, true);
            backdrop.remove();
            if (previousFocus && previousFocus.focus) { previousFocus.focus(); }
        }

        function onKey(e) {
            if (e.key === 'Escape' || e.key === 'Backspace' && e.target.tagName !== 'INPUT') {
                e.preventDefault();
                e.stopPropagation();
                close();
            }
        }

        backdrop.addEventListener('click', function (e) { if (e.target === backdrop) { close(); } });
        document.addEventListener('keydown', onKey, true);

        var rentPage = apiClient.getUrl('DiscShelf/RentPage', { itemId: item.Id });

        function header(pill) {
            return [
                el('div', { className: 'dsr-kicker', text: 'On disc' }),
                el('h2', { className: 'dsr-title', text: disc.Title + (disc.Year ? ' (' + disc.Year + ')' : '') }),
                el('div', { className: 'dsr-meta', text: [disc.Format, runtime(disc.RuntimeMinutes)].filter(Boolean).join(' · ') }),
                pill
            ];
        }

        function render(state, message) {
            body.innerHTML = '';
            var parts;
            var focusEl = null;

            if (disc.Digital) {
                var d = disc.Digital;
                var watch = d.WatchUrl
                    ? el('a', { className: 'dsr-btn', href: d.WatchUrl, target: '_blank', rel: 'noopener', text: 'Watch on ' + d.ServiceName, style: 'text-decoration:none', onclick: function () { setTimeout(close, 300); } })
                    : null;
                focusEl = watch || el('button', { className: 'dsr-btn', text: 'OK', onclick: close });
                parts = [
                    el('div', { className: 'dsr-kicker', text: 'Digital copy' }),
                    el('h2', { className: 'dsr-title', text: disc.Title + (disc.Year ? ' (' + disc.Year + ')' : '') }),
                    el('div', { className: 'dsr-meta', text: [runtime(disc.RuntimeMinutes)].filter(Boolean).join(' · ') }),
                    el('span', { className: 'dsr-pill dsr-mine', text: 'Streaming on ' + d.ServiceName }),
                    el('div', { className: 'dsr-terms' }, [
                        el('b', { text: 'This one is a digital copy - no disc to rent.' }),
                        el('div', { className: 'dsr-sub', text: d.WatchUrl ? 'Watch it on ' + d.ServiceName + '.' : 'Ask the owner how to watch it on ' + d.ServiceName + '.' })
                    ]),
                    el('div', { className: 'dsr-actions' }, [
                        watch,
                        el('button', { className: 'dsr-btn dsr-2', text: watch ? 'Not now' : 'Close', onclick: close })
                    ])
                ];
            } else if (state === 'rented') {
                var r = message;
                focusEl = el('button', { className: 'dsr-btn', text: 'Done', onclick: close });
                parts = header(el('span', { className: 'dsr-pill dsr-mine', text: 'Rented to you' })).concat([
                    el('div', { className: 'dsr-msg', text: 'It\'s yours until ' + fmtDate(r.DueAt) + '.' }),
                    el('div', { className: 'dsr-terms' }, [
                        el('b', { text: r.Price > 0 ? money(t, r.Price) + ' - pay when you pick it up' : 'No charge - just bring it back' }),
                        t.Instructions ? el('div', { className: 'dsr-sub', text: t.Instructions }) : null
                    ]),
                    el('div', { className: 'dsr-actions' }, [focusEl])
                ]);
            } else if (disc.MyRental) {
                var mine = disc.MyRental;
                var late = mine.IsOverdue;
                var giveBack = el('button', { className: 'dsr-btn dsr-2', text: 'I\'ve returned it' });
                giveBack.addEventListener('click', function () {
                    giveBack.disabled = true;
                    self.request(apiClient, 'POST', 'DiscShelf/Rentals/' + mine.Id + '/Return').then(function () {
                        disc.MyRental = null;
                        disc.Availability = 'Available';
                        render('available', { text: 'Thanks for bringing it back!' });
                    }).catch(function (e) { render('mine', { text: e.message, err: true }); });
                });
                focusEl = el('button', { className: 'dsr-btn', text: 'OK', onclick: close });
                parts = header(el('span', { className: 'dsr-pill ' + (late ? 'dsr-late' : 'dsr-mine'), text: (late ? 'Overdue - was due ' : 'You have it - due back ') + fmtDate(mine.DueAt) })).concat([
                    el('div', { className: 'dsr-terms' }, [
                        el('b', { text: 'You\'ve got this disc. Pop it in your player!' }),
                        el('div', { className: 'dsr-sub', text: late ? 'It was due back ' + fmtDate(mine.DueAt) + '. Please return it soon.' : 'Bring it back by ' + fmtDate(mine.DueAt) + '.' })
                    ]),
                    message ? el('div', { className: 'dsr-msg' + (message.err ? ' dsr-err' : ''), text: message.text }) : null,
                    el('div', { className: 'dsr-actions' }, [focusEl, giveBack])
                ]);
            } else if (disc.Availability === 'Out') {
                focusEl = el('button', { className: 'dsr-btn', text: 'OK', onclick: close });
                parts = header(el('span', { className: 'dsr-pill dsr-out', text: 'Rented out - due back ' + fmtDate(disc.DueAt) })).concat([
                    el('div', { className: 'dsr-terms' }, [
                        el('b', { text: 'Someone else is watching this one.' }),
                        el('div', { className: 'dsr-sub', text: 'It should be back by ' + fmtDate(disc.DueAt) + '.' })
                    ]),
                    el('div', { className: 'dsr-actions' }, [
                        focusEl,
                        el('a', { className: 'dsr-link', href: rentPage, target: '_blank', rel: 'noopener', text: 'See other discs' })
                    ])
                ]);
            } else {
                var note = el('input', { className: 'dsr-note', type: 'text', maxlength: '500', placeholder: 'Message for the owner (optional)', 'aria-label': 'Message for the owner' });
                var rent = el('button', { className: 'dsr-btn', text: 'Rent this disc' });
                rent.addEventListener('click', function () {
                    rent.disabled = true;
                    rent.textContent = 'Renting…';
                    self.request(apiClient, 'POST', 'DiscShelf/Rentals', { ItemId: item.Id, Note: note.value }).then(function (r) {
                        render('rented', r);
                    }).catch(function (e) {
                        render('available', { text: e.message, err: true });
                    });
                });
                note.addEventListener('keydown', function (e) { if (e.key === 'Enter') { rent.click(); } });
                focusEl = rent;
                parts = header(el('span', { className: 'dsr-pill dsr-ok', text: 'Available to rent' })).concat([
                    el('div', { className: 'dsr-terms' }, [
                        el('b', { text: 'Rent for ' + t.Days + ' day' + (t.Days === 1 ? '' : 's') + ' · ' + money(t, t.Price) }),
                        el('div', { className: 'dsr-sub', text: (t.Price > 0 ? 'Pay the owner when you pick it up.' : 'No charge - just bring it back.') + (t.Instructions ? '\n' + t.Instructions : '') })
                    ]),
                    note,
                    message ? el('div', { className: 'dsr-msg' + (message.err ? ' dsr-err' : ''), text: message.text }) : null,
                    el('div', { className: 'dsr-actions' }, [
                        rent,
                        el('button', { className: 'dsr-btn dsr-2', text: 'Not now', onclick: close }),
                        el('a', { className: 'dsr-link', href: rentPage, target: '_blank', rel: 'noopener', text: 'More options' })
                    ])
                ]);
            }

            parts.forEach(function (p) { if (p) { body.appendChild(p); } });
            if (focusEl) { setTimeout(function () { focusEl.focus(); }, 0); }
        }

        render(disc.MyRental ? 'mine' : (disc.Availability === 'Out' ? 'out' : 'available'));
        document.body.appendChild(backdrop);
    };

    // Jellyfin's web app loads plugins listed in config.json; names that exist on window are
    // loaded from here (an async function returning the plugin class).
    window.__discShelf = window.__discShelf || {};
    window.__discShelf.scriptLoaded = true;

    // The server builds the movie page's "Rent this disc" link from the address it was reached at, which is
    // wrong behind a reverse proxy that adds a path (https://example.com/jellyfin/). Open it relative to the
    // web app instead, which is always right.
    document.addEventListener('click', function (e) {
        var a = e.target && e.target.closest ? e.target.closest('a[href*="/DiscShelf/RentPage"]') : null;
        if (!a) { return; }
        var url = new URL(a.getAttribute('href'), location.href);
        var fixed = new URL('../DiscShelf/RentPage' + url.search, location.href.split('#')[0]);
        if (fixed.href !== url.href) {
            e.preventDefault();
            e.stopPropagation();
            window.open(fixed.href, '_blank', 'noopener');
        }
    }, true);

    window.DiscShelfPlugin = function () {
        return Promise.resolve(DiscShelfPlugin);
    };
})();
