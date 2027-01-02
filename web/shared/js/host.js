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
 *
 * ---- when something goes wrong ----
 *
 * apply answers {"ok":false,"reason":…} for an ordinary refusal: nothing
 * changed, and the reason can be shown. With "fatal":true as well, or if any
 * call here throws once a game is under way, a move may be half made. Drop the
 * table and load the last save; never save it or show the reason as a refusal.
 */
(function (global) {
  'use strict';
  var SH = global.SH = global.SH || {};
  var G = SH.Game, AI = SH.AI, V = SH.View, W = SH.Words;
  var state = null;
  var OCCUPANTS = ['human', 'bot', 'away'];

  function table() {
    if (!state) throw new Error('no table has been made');
    return state;
  }
  function text(value) { return JSON.stringify(value === undefined ? null : value); }
  function seatAt(s, seat) {
    if (!s.players[seat]) throw new Error('there is no seat ' + seat + ' at this table');
    return s.players[seat];
  }
  function checkOccupant(who) {
    if (OCCUPANTS.indexOf(who) < 0) throw new Error('"' + who + '" cannot sit at a table');
  }
  function newestId(s) { return s.events.length ? s.events[s.events.length - 1].id : -1; }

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

    /* ---- the table ---- */

    /* Makes the table without dealing. occupants has 'human', 'bot' or 'away'
     * for each seat; left out, the engine's default (a person in seat 0)
     * stands. config.match is what carries over from the game before, for a
     * game that keeps a record of games won; it is not one of the settings. Ask
     * for events from -1 afterwards. A failure leaves the table that was there. */
    create: function (configJson, occupantsJson) {
      var config = JSON.parse(configJson);
      var who = occupantsJson ? JSON.parse(occupantsJson) : null;
      var match = config.match;
      delete config.match;
      var made = G.createGame(config, match);
      if (!made.players.length) throw new Error('this game needs to be told how many players there are');
      if (made.players.some(function (p) { return typeof p.name !== 'string' || !p.name; })) {
        throw new Error('every seat needs a name');
      }
      if (who) {
        if (who.length !== made.players.length) throw new Error('occupants has to list every seat');
        who.forEach(checkOccupant);
        made.players.forEach(function (p, i) { p.occupant = who[i]; });
      }
      state = made;
    },
    save: function () { return text(table()); },

    /* Answers with where to ask for events from, so a game that comes back is
     * not read out from its first hand. A failure leaves the table that was
     * there. */
    load: function (json) {
      var back = JSON.parse(json);
      if (!back || typeof back.phase !== 'string' || !Array.isArray(back.events) ||
          !Array.isArray(back.players) || !back.players.length) {
        throw new Error('that is not a saved game');
      }
      state = back;
      return newestId(state);
    },

    /* Who is in a chair: a person leaves or comes back, or the computer takes over. */
    sit: function (seat, who) {
      checkOccupant(who);
      seatAt(table(), seat).occupant = who;
    },
    /* Changes some of the table's settings. When each one takes effect is up to
     * the engine: difficulty from the next computer move, most others from the
     * next hand or game. */
    configure: function (changesJson) {
      var changes = JSON.parse(changesJson), config = table().config;
      for (var k in changes) config[k] = changes[k];
    },

    /* ---- playing ---- */

    seatToAct: function () { return G.seatToAct(table()); },
    canDeal: function () { return !!G.canDeal(table()); },
    isOver: function () { return table().phase === 'gameOver' || !!state.gameOver; },
    apply: function (seat, actionJson) { return text(G.applyAction(table(), seat, JSON.parse(actionJson))); },

    /* Plays one computer move and answers with the seat that moved. Never plays
     * for a person: a timer that fires late would otherwise play their card. */
    botMove: function () {
      var seat = G.seatToAct(table());
      if (seat < 0) return -1;
      if (seatAt(state, seat).occupant === 'human') throw new Error('seat ' + seat + ' is a person’s to play');
      return AI.act(state);
    },

    /* What the computer would do in a seat, without doing it, as an action for
     * apply. null when the seat is not on move. An app that pauses before each
     * computer move asks here, waits, and then applies. Only for games whose
     * ai.js has decide. */
    decide: function (seat) {
      seatAt(table(), seat);
      return text(G.seatToAct(state) === seat ? AI.decide(state, seat) : null);
    },

    /* What a seat may do right now, in the engine's own words:
     *   cards     ids that may be played
     *   refusals  for every other card held, why not
     *   bids      the bids allowed, where the game has them
     * All empty when the seat is not on move. */
    legal: function (seat) {
      var s = table(), player = seatAt(s, seat), out = { cards: [], refusals: {}, bids: [] };
      if (G.seatToAct(s) !== seat) return text(out);
      if (G.legalBids) out.bids = G.legalBids(s, seat);
      if (s.phase === 'play') {
        var why = G.whyNot || G.illegalReason;
        out.cards = G.legalPlays(s, seat).map(function (c) { return c.id; });
        player.hand.forEach(function (c) {
          if (out.cards.indexOf(c.id) < 0) out.refusals[c.id] = why(s, seat, c.id);
        });
      }
      return text(out);
    },

    /* ---- what a seat may know ---- */

    /* A screen should draw from this, never from a save. */
    view: function (seat) { seatAt(table(), seat); return text(V.forSeat(state, seat)); },

    /* The review sentences and the status line, from words.js, where the game has
     * one. `words` lists their names. A sentence is made from the seat's view, so
     * it can't tell a seat more than it may see. */
    words: function () { return text(W ? Object.keys(W) : []); },
    say: function (which, seat) {
      if (!W || !Object.prototype.hasOwnProperty.call(W, which)) throw new Error('this game has no "' + which + '" sentence');
      seatAt(table(), seat);
      return W[which](V.forSeat(state, seat), seat);
    },

    /* What happened after `since` (-1 for everything), and where to ask from next
     * time. The position comes from the state because some engines strip event
     * ids on delivery, and a caller left to guess would hear the whole log again
     * after every move.
     *
     * Ids start again with each table, so a position kept from another one is
     * refused. Answering it with nothing would leave the game silent. */
    events: function (seat, since) {
      var all = table().events, next = since;
      seatAt(state, seat);
      if (since > newestId(state)) throw new Error('position ' + since + ' is not from this table');
      for (var i = all.length - 1; i >= 0; i--) {
        if (all[i].id <= since) break;
        if (all[i].audience === undefined || all[i].audience === seat) { next = all[i].id; break; }
      }
      return text({ events: next === since ? [] : G.eventsFor(state, seat, since), next: next });
    },

    /* The table's own voice, heard by everybody: somebody left, somebody is back. */
    note: function (words) { G.note(table(), words); },
    /* The written record of the last hand, or null where the game has none. */
    transcript: function (seat) { return text(G.transcript ? G.transcript(table(), seat) : null); }
  };
})(typeof window !== 'undefined' ? window : globalThis);
