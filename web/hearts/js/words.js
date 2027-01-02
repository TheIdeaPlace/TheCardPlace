/* Hearts - the sentences a player asks for.
 *
 * What is in my hand, what has been played, who is winning: the answers behind
 * the review keys, and the status line. They used to be written three times,
 * in ui.js and in the Windows and iOS apps, and the three drifted. This is the
 * one copy. The web page calls it directly and the apps through host.js.
 *
 * Every function takes a VIEW (view.js), never the table's own state, so a
 * sentence can't say anything the seat asking isn't entitled to know. Nothing
 * here changes anything.
 */
(function (global) {
  'use strict';
  var SH = global.SH = global.SH || {};
  var C = SH.Cards, G = SH.Game;

  var NUMBER = ['zero', 'one', 'two', 'three', 'four', 'five', 'six', 'seven',
    'eight', 'nine', 'ten', 'eleven', 'twelve', 'thirteen'];

  function seatName(v, i) { return v.players[i] ? v.players[i].name : 'seat ' + i; }
  function points(n) { return n + (n === 1 ? ' point' : ' points'); }
  function list(items) {
    if (items.length < 2) return items.join('');
    return items.slice(0, -1).join(', ') + ' and ' + items[items.length - 1];
  }
  /* "one club", "three clubs" */
  function suitCount(n, s) {
    var word = C.SUIT_NAME[s].toLowerCase();
    return NUMBER[n] + ' ' + (n === 1 ? word.slice(0, -1) : word);
  }
  function capital(text) { return text.charAt(0).toUpperCase() + text.slice(1); }
  function plays(v, trick) {
    return trick.map(function (t) {
      return seatName(v, t.seat) + ' played the ' + C.name(t.card);
    }).join(', ');
  }

  /* Grouped by suit rather than read as thirteen card names in a row, which
   * nobody can hold; four short lists is how a player thinks about a hand. */
  function hand(v, seat) {
    var cards = C.sortHand(v.players[seat].hand);
    if (!cards.length) return 'Your hand is empty.';
    var parts = [];
    C.SUITS.forEach(function (s) {
      var ranks = cards.filter(function (c) { return c.s === s; })
        .map(function (c) { return C.RANK_NAME[c.r]; });
      if (ranks.length) parts.push(capital(suitCount(ranks.length, s)) + ': ' + list(ranks) + '.');
    });
    return parts.join(' ');
  }

  function trick(v) {
    if (!v.trick.length) return 'Nothing has been played to this trick yet.';
    return plays(v, v.trick) + '. ' + C.SUIT_NAME[v.trick[0].card.s] + ' were led.';
  }

  /* The question a player asks most often after "what is in my hand": four
   * cards go past, and one was missed. */
  function lastTrick(v) {
    var lt = v.lastTrick;
    if (!lt) return 'No trick has been completed yet.';
    return plays(v, lt.cards) + '. ' + seatName(v, lt.winner) + ' took it' +
      (lt.points ? ' with ' + points(lt.points) : ', no points') + '.';
  }

  function scores(v) {
    return v.players.map(function (p) { return p.name + ' ' + p.score; }).join(', ') +
      '. Lowest wins.';
  }

  function pointsSoFar(v) {
    var holder = v.players.filter(function (p) { return p.hasQueen; })[0];
    var onTable = v.trick.some(function (t) { return t.card.id === 'QS'; });
    return 'This hand: ' + v.players.map(function (p) {
      return p.name + ' ' + points(p.takenPoints);
    }).join(', ') + '.' + (holder ? ' ' + holder.name + ' has the queen of spades.'
      : onTable ? ' The queen of spades is in this trick.'
      : ' The queen of spades has not been played.');
  }

  /* What has gone, and the facts that decide how the rest of the hand plays:
   * whether hearts are live, whether the queen is still out, and which of the
   * high hearts have gone. */
  function cardsPlayed(v) {
    /* A room that hasn't been updated yet doesn't send the cards taken. Say
     * less then, rather than count only the cards on the table. */
    var known = v.players.every(function (p) { return !!p.taken; });
    var gone = [], has = {};
    v.players.forEach(function (p) {
      gone = gone.concat(p.taken || []);
      if (p.hasQueen) has.QS = true;
    });
    gone = gone.concat(v.trick.map(function (t) { return t.card; }));
    gone.forEach(function (c) { has[c.id] = true; });

    var n = v.tricksPlayed;
    var out = n + (n === 1 ? ' trick' : ' tricks') + ' played, ' + (G.HAND - n) + ' to go.' +
      ' Hearts ' + (v.heartsBroken ? 'are broken.' : 'have not been broken.') +
      ' The queen of spades ' + (has.QS ? 'has gone.' : 'is still out.');

    if (!known) return out;
    if (gone.length) {
      var counts = [];
      C.SUITS.forEach(function (s) {
        var k = gone.filter(function (c) { return c.s === s; }).length;
        if (k) counts.push(suitCount(k, s));
      });
      out += ' Played so far: ' + list(counts) + '.';
    }

    function high(wanted) {
      return ['A', 'K', 'Q', 'J'].filter(function (r) { return !!has[r + 'H'] === wanted; })
        .map(function (r) { return C.RANK_NAME[r]; });
    }
    var went = high(true), left = high(false);
    if (!went.length) return out + ' None of the high hearts have gone.';
    if (!left.length) return out + ' All four high hearts have gone.';
    return out + ' Of the high hearts, the ' + list(went) + (went.length === 1 ? ' has' : ' have') +
      ' gone; the ' + list(left) + (left.length === 1 ? ' is' : ' are') + ' still out.';
  }

  function playOrder(v) {
    var from = v.trick.length ? v.trick[0].seat : v.leader;
    return 'Play goes ' + v.players.map(function (p, i) {
      return seatName(v, (from + i) % v.players.length);
    }).join(', then ') + '.';
  }

  function who(v, seat) {
    return v.players.map(function (p) {
      return p.name + ', ' + (p.index === seat ? 'you' :
        p.occupant === 'human' ? 'a person' : 'computer') + '.';
    }).join(' ');
  }

  function status(v, seat) {
    if (v.phase === 'idle') return 'Choose Start to deal the first hand.';
    if (v.phase === 'passing') {
      if (v.passedIn[seat]) {
        var waiting = v.passedIn.filter(function (p) { return !p; }).length;
        return 'You have passed. Waiting for ' + waiting + (waiting === 1 ? ' player.' : ' players.');
      }
      return 'Choose three cards to pass ' +
        (v.passDir === 'across' ? 'across' : 'to the ' + v.passDir) + '.';
    }
    if (v.phase === 'play') {
      if (v.turn !== seat) return 'Waiting for ' + seatName(v, v.turn) + '.';
      if (!v.trick.length) return 'Your turn. You lead.';
      return 'Your turn. ' + seatName(v, v.trick[0].seat) + ' led the ' + C.name(v.trick[0].card) + '.';
    }
    if (v.phase === 'handOver') return 'Hand ' + v.dealNumber + ' is over. ' + scores(v);
    if (v.winner >= 0) return seatName(v, v.winner) + ' wins with ' + v.players[v.winner].score + '.';
    var low = Math.min.apply(null, v.players.map(function (p) { return p.score; }));
    return 'The game is over. Tied on ' + low + ': ' + list(v.players.filter(function (p) {
      return p.score === low;
    }).map(function (p) { return p.name; })) + '.';
  }

  SH.Words = {
    hand: hand,
    trick: trick,
    lastTrick: lastTrick,
    scores: scores,
    pointsSoFar: pointsSoFar,
    cardsPlayed: cardsPlayed,
    playOrder: playOrder,
    who: who,
    status: status
  };
})(typeof window !== 'undefined' ? window : globalThis);
