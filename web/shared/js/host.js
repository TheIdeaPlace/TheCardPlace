/* The rules, for a program that is not a web page.
 *
 * The Windows and iOS apps run the same cards.js, game.js, ai.js and view.js
 * the browser and the online rooms run, each inside a small JavaScript engine.
 * This is the door between them: one table, text in and text out. Everything
 * crosses as JSON, so no native code ever holds a live JavaScript object, and
 * anything that gets through here would also survive a socket.
 *
 * It decides nothing. Rules belong in game.js; if something here starts to know
 * what a trick is, it is in the wrong file.
 */
(function (global) {
  'use strict';
  var SH = global.SH = global.SH || {};
  var G = SH.Game, AI = SH.AI, V = SH.View;
  var state = null;

  function table() {
    if (!state) throw new Error('no table has been made');
    return state;
  }
  function text(value) { return JSON.stringify(value === undefined ? null : value); }

  /* Some engines take a generator and some call Math.random. Replacing
   * Math.random covers both, and is safe because nothing else shares this
   * JavaScript engine. `next` is the app's own source, from 0 up to but not
   * including 1. */
  function useRandom(next) { Math.random = function () { return next(); }; }

  /* Repeatable games for tests and demos, never for play: the same seed gives
   * the same cards on every platform. This is mulberry32. */
  function useSeed(seed) {
    var a = seed >>> 0;
    Math.random = function () {
      a = (a + 0x6D2B79F5) >>> 0;
      var t = a;
      t = Math.imul(t ^ (t >>> 15), t | 1);
      t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
      return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    };
  }

  SH.Host = {
    useRandom: useRandom,
    useSeed: useSeed,

    /* occupants: 'human', 'bot' or 'away' for each seat; left out, the engine's
     * own default (a person in seat 0) stands. */
    create: function (configJson, occupantsJson) {
      state = G.createGame(JSON.parse(configJson));
      var who = occupantsJson ? JSON.parse(occupantsJson) : null;
      if (who) state.players.forEach(function (p, i) { if (who[i]) p.occupant = who[i]; });
    },
    save: function () { return text(table()); },
    load: function (json) { state = JSON.parse(json); },

    seatToAct: function () { return G.seatToAct(table()); },
    canDeal: function () { return !!G.canDeal(table()); },
    apply: function (seat, actionJson) { return text(G.applyAction(table(), seat, JSON.parse(actionJson))); },
    /* Plays one computer move and answers with the seat that moved. */
    botMove: function () { return AI.act(table()); },

    /* What one seat may see and hear. A screen should draw from these. */
    view: function (seat) { return text(V.forSeat(table(), seat)); },
    /* What happened after `since` (-1 for everything), and where to ask from next
     * time. The position comes from the state because some engines strip event
     * ids on delivery, and a caller left to guess would hear the whole log again
     * after every move. */
    events: function (seat, since) {
      var all = table().events, next = since;
      for (var i = all.length - 1; i >= 0; i--) {
        if (all[i].id <= since) break;
        if (all[i].audience === undefined || all[i].audience === seat) { next = all[i].id; break; }
      }
      return text({ events: next === since ? [] : G.eventsFor(state, seat, since), next: next });
    }
  };
})(typeof window !== 'undefined' ? window : globalThis);
