/* Keeping the keyboard somewhere, in every game.
 *
 * A card that is played is taken off the page, and so is a button whose moment
 * has passed. If the keyboard was on it, the browser leaves the keyboard
 * nowhere: no key does anything but Tab, and Tab starts from the top of the
 * page. That can happen after any change to the table, so it is not repaired in
 * the places that make the changes. It is watched for here, once, and put right
 * after the page has settled.
 *
 * ONLY WHEN FOCUS HAS BEEN LOST. Lost means nothing has focus AND the last
 * thing that had it can't have it any more. Somebody who went to the log, or
 * clicked on nothing, chose that, and is left there. So this works whether or
 * not the player asked for focus to move on their turn: that setting is about
 * moving a player who is somewhere, and this one is nowhere.
 *
 * The page's own focus calls come first. This looks after the script that
 * changed the page has finished, so it only sees what they left undone.
 *
 *   Focus.keep({ home: fn, busy: fn, hand: node, actions: node, log: node })
 *     home() is the control the game would put a lost player on, or null when
 *     there is nothing yet. Null is asked again at the next change. busy() is
 *     whether the others are playing with no pause, so our turn is a moment away.
 *     It also makes a held key one press, since it moves focus under the key.
 *   Focus.placed()        is focus where this put it, and not moved since?
 *   Focus.keepCards(...)  redraw a hand without destroying the cards still in it
 *   Focus.heldCard(...)   where the card with focus is in the new hand, or -1
 */
(function (global) {
  'use strict';
  var SH = global.SH = global.SH || {};
  var doc = global.document;

  var last = null;       // what had focus, not counting anything in a dialog
  var put = null;        // what this file last gave focus to, until it moves
  var lost = false;      // it went, and nothing has had focus since
  var game = null;
  var queued = false;
  var patience = 0;      // running while the others are moving

  function usable(n) {
    if (!n || !n.isConnected || n.disabled) return false;
    if (n.closest('dialog:not([open])')) return false;
    return n.checkVisibility ? n.checkVisibility({ visibilityProperty: true })
      : !n.closest('[hidden]');
  }

  /* A control that has been hidden keeps focus until the next paint. */
  function nowhere() {
    var a = doc.activeElement;
    return !a || a === doc.body || !usable(a);
  }

  function inDialog() { return !!doc.querySelector('dialog[open]'); }

  /* The same control, drawn again or usable again: it is where the player was. */
  function twin(n) {
    if (usable(n)) return n;
    var t = n.id && doc.getElementById(n.id);
    if (usable(t)) return t;
    /* The log drops its oldest entry, which is the last one. */
    if (n.keptIn === game.log) return game.log.lastElementChild;
    if (n.tagName !== 'BUTTON' || n.dataset.id || !n.keptIn) return null;
    var all = n.keptIn.querySelectorAll('button');
    for (var i = 0; i < all.length; i++) {
      if (all[i].textContent === n.textContent && usable(all[i])) return all[i];
    }
    return null;
  }

  function check(waitedEnough) {
    queued = false;
    if (!last || !nowhere()) return;
    /* Remembered, because the control may come back: a button that was off while
     * a table was being made has still dropped whoever pressed it. */
    if (!usable(last)) lost = true;
    if (!lost || inDialog()) return;
    /* A move has been sent and not answered. The control for it may be about to
     * go for good, or to be wanted again if the table says no. */
    if (SH.Table.pending()) return;
    /* With no pause between the others' moves, our turn is next, and one move of
     * focus says so. If it hasn't come in half a second it may never: a
     * computer player has failed, say. */
    if (game.busy() && !waitedEnough) {
      patience = patience || setTimeout(function () { patience = 0; check(true); }, 500);
      return;
    }
    var to = twin(last) || game.home();
    if (!usable(to)) return;
    to.focus();
    if (doc.activeElement === to) put = to;
  }

  function soon() {
    if (queued) return;
    queued = true;
    Promise.resolve().then(function () { check(); });
  }

  function keep(opts) {
    game = opts;
    doc.addEventListener('focusin', function (e) {
      put = null;
      lost = false;
      clearTimeout(patience);
      patience = 0;
      if (e.target.closest('dialog')) return;
      last = e.target;
      /* A removed button can't say where it was. */
      [game.actions, game.log].forEach(function (box) {
        if (box.contains(last)) last.keptIn = box;
      });
    });
    /* A held key is one press. Focus goes from a card that is played to the next
     * one, or to the button that deals, and a key that repeats would use that
     * too, and play out the hand. */
    doc.addEventListener('keydown', function (e) {
      if (!e.repeat || e.ctrlKey || e.altKey || e.metaKey) return;
      var t = e.target;
      if (/^(INPUT|SELECT|TEXTAREA)$/.test(t.tagName)) return;
      var acts = /^[nN0-9]$/.test(e.key) || (e.key === 'Enter' &&
        (game.hand.contains(t) || game.actions.contains(t) || t.id === 'tool-next'));
      if (!acts) return;
      e.preventDefault();
      e.stopPropagation();
    }, true);
    doc.addEventListener('focusout', function (e) {
      if (e.relatedTarget) return;
      /* Left by the player, or taken off the page? Only known afterwards. */
      Promise.resolve().then(function () {
        if (last && usable(last) && nowhere() && !inDialog()) { last = null; put = null; }
      });
    });
    new global.MutationObserver(soon).observe(doc.body, {
      childList: true, subtree: true, attributes: true,
      attributeFilter: ['open', 'hidden', 'disabled', 'class', 'style']
    });
    /* An answer may change nothing on the page. */
    SH.Table.onChange(soon);
  }

  function placed() { return !!put && doc.activeElement === put; }

  /* Brings the hand up to date, keeping the button of every card still in it. A
   * rebuilt button loses focus, and the table changes each time anybody plays,
   * so a player reading their cards would be dropped out of them every time. */
  function keepCards(box, fresh) {
    var old = {}, ids = {};
    fresh.forEach(function (b) { ids[b.dataset.id] = true; });
    Array.prototype.slice.call(box.children).forEach(function (n) {
      if (n.dataset.id && ids[n.dataset.id]) old[n.dataset.id] = n;
      else box.removeChild(n);
    });
    var reading = box.contains(doc.activeElement) ? doc.activeElement : null;
    fresh.forEach(function (b, i) {
      var was = old[b.dataset.id];
      if (was) {
        Array.prototype.slice.call(was.attributes).forEach(function (a) {
          if (!b.hasAttribute(a.name)) was.removeAttribute(a.name);
        });
        Array.prototype.slice.call(b.attributes).forEach(function (a) {
          if (was.getAttribute(a.name) !== a.value) was.setAttribute(a.name, a.value);
        });
        if (was.innerHTML !== b.innerHTML) was.innerHTML = b.innerHTML;
        b = was;
      }
      if (box.children[i] === b) return;
      /* Sorting the hand again must not move the card being read: a button that
       * is moved loses focus too. What is ahead of it goes round it. */
      if (b === reading) while (box.children[i] !== b) box.appendChild(box.children[i]);
      else box.insertBefore(b, box.children[i] || null);
    });
  }

  /* Cards come and go ahead of the one being read, so its place changes. */
  function heldCard(box, hand) {
    var a = doc.activeElement;
    if (!a || !box.contains(a)) return -1;
    for (var i = 0; i < hand.length; i++) if (hand[i].id === a.dataset.id) return i;
    return -1;
  }

  SH.Focus = { keep: keep, placed: placed, keepCards: keepCards, heldCard: heldCard };
})(typeof window !== 'undefined' ? window : globalThis);
