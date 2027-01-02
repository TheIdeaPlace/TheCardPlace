/* Spades - the sentences a player asks for.
 *
 * What is in my hand, what we promised, what has been played: the answers
 * behind the review keys, and the status line. This is the one copy. The web
 * page calls it directly and the Windows and iOS apps through host.js.
 *
 * Every function takes a VIEW (view.js), never the table's own state, so a
 * sentence can't say anything the seat asking isn't entitled to know. Nothing
 * here changes anything.
 */
(function (global) {
  'use strict';
  var SH = global.SH = global.SH || {};
  var C = SH.Cards, G = SH.Game;

  function seatName(v, i) { return v.players[i] ? v.players[i].name : 'seat ' + i; }
  function count(n, thing) { return n + ' ' + thing + (n === 1 ? '' : 's'); }
  function list(items) {
    if (items.length < 2) return items.join('');
    return items.slice(0, -1).join(', ') + ' and ' + items[items.length - 1];
  }
  function bidWord(b) { return b === null ? 'still to bid' : b === 0 ? 'nil' : String(b); }
  function plays(v, trick) {
    return trick.map(function (t) {
      return seatName(v, t.seat) + ' played the ' + C.name(t.card);
    }).join(', ');
  }
  function tricksOf(v, team) {
    return v.players.reduce(function (n, p) { return n + (p.team === team ? p.tricks : 0); }, 0);
  }

  /* The trump suit is named once, rather than "trump" after each of five
   * spades: thirteen card names is a lot to listen to already. */
  function hand(v, seat) {
    var cards = C.sortHand(v.players[seat].hand);
    if (!cards.length) return 'Your hand is empty.';
    var parts = [], spades = 0;
    C.SUITS.forEach(function (s) {
      var ranks = cards.filter(function (c) { return c.s === s; })
        .map(function (c) { return C.RANK_NAME[c.r]; });
      if (!ranks.length) return;
      if (s === C.TRUMP) spades = ranks.length;
      parts.push(C.SUIT_NAME[s] + (s === C.TRUMP ? ' (trump)' : '') + ': ' + list(ranks));
    });
    return parts.join('. ') + '. ' + (spades ? count(spades, 'spade') + '.' : 'No spades.');
  }

  function trick(v) {
    if (!v.trick.length) return 'Nothing has been played to this trick yet.';
    return plays(v, v.trick) + '. ' + C.SUIT_NAME[v.trick[0].card.s] + ' were led. ' +
      seatName(v, G.trickWinner(v.trick).seat) + ' is winning it.';
  }

  function lastTrick(v) {
    if (!v.lastTrick) return 'No trick has been completed yet.';
    return plays(v, v.lastTrick.cards) + '. ' + seatName(v, v.lastTrick.winner) + ' took it.';
  }

  function scores(v) {
    return [0, 1].map(function (t) {
      return G.teamName(v, t) + ' ' + v.scores[t] + ' with ' + count(v.bags[t], 'bag');
    }).join(', ') + '. Playing to ' + G.targetOf(v) + '.';
  }

  /* The most useful sentence in this game: what each pair promised, what they
   * have, and so what is still needed. Tricks past the contract are said as
   * bags, because that is what they are. Your own side comes first. */
  function contract(v, seat) {
    var said = v.players.filter(function (p) { return p.bid !== null; });
    if (v.phase === 'idle' || !said.length) return 'Nobody has bid yet.';
    if (v.phase === 'bidding') {
      return said.map(function (p) { return p.name + ' ' + bidWord(p.bid); }).join(', ') + '.';
    }
    var lines = [0, 1].map(function (t) {
      var bid = G.contractOf(v, t), took = tricksOf(v, t), need = bid - took;
      return G.teamName(v, t) + ' bid ' + bid + ', took ' + took + ' — ' +
        (need > 0 ? need + ' more ' + (need === 1 ? 'trick' : 'tricks') + ' needed'
          : need === 0 ? 'made it exactly'
          : -need + ' over, ' + count(-need, 'bag') + ' so far');
    });
    if (G.teamOf(seat) === 1) lines.reverse();
    return lines.join('. ') + '.' + v.players.filter(function (p) { return p.bid === 0; })
      .map(function (p) {
        return ' ' + p.name + ' bid nil and has ' +
          (p.tricks ? 'taken ' + count(p.tricks, 'trick') : 'not taken a trick') + '.';
      }).join('');
  }

  /* What has gone, whether spades can be led yet, and the highest card of each
   * suit that is in neither your hand nor the cards played. */
  function cardsPlayed(v, seat) {
    var out = count(v.tricksPlayed, 'trick') + ' played, ' + (G.HAND - v.tricksPlayed) +
      ' to go. Spades ' + (v.spadesBroken ? 'are broken.' : 'have not been broken.');
    /* A room that hasn't been updated yet doesn't send the cards played. Say
     * less then, rather than guess. */
    if (!v.played) return out;

    var spades = v.played.filter(C.isTrump).length;
    out += spades ? ' ' + count(spades, 'spade') + ' gone.' : ' No spades have gone.';

    var seen = {}, highest = [];
    v.played.concat(v.players[seat].hand).forEach(function (c) { seen[c.id] = true; });
    C.SUITS.forEach(function (s) {
      var top = C.newDeck().filter(function (c) { return c.s === s && !seen[c.id]; })[0];
      if (top) highest.push(C.name(top));
    });
    return out + (highest.length ? ' Highest still out: ' + list(highest) + '.' : '');
  }

  function playOrder(v) {
    var from = v.trick.length ? v.trick[0].seat : v.leader;
    return 'Play goes ' + v.players.map(function (p, i) {
      return seatName(v, (from + i) % v.players.length);
    }).join(', then ') + '.';
  }

  /* Who is here, and who is with whom. */
  function who(v, seat) {
    return [0, 1].map(function (t) {
      return v.players.filter(function (p) { return p.team === t; }).map(function (p) {
        return p.name + ' (' + (p.occupant === 'human' ? 'a person' : 'computer') + ')';
      }).join(' and ') + (t === G.teamOf(seat) ? ', your side' : '');
    }).join('. Against: ') + '.';
  }

  /* During play the contract goes with the turn, because it is the number a
   * player needs while choosing a card. */
  function status(v, seat) {
    if (v.phase === 'idle') return 'Ready to start.';
    if (v.phase === 'bidding') {
      if (v.turn !== seat) return 'Waiting for ' + seatName(v, v.turn) + ' to bid.';
      var partner = v.players[G.partnerOf(seat)];
      return 'Your bid. How many tricks will you take? ' + (partner.bid === null
        ? 'Your partner has not bid yet.'
        : partner.name + ' bid ' + bidWord(partner.bid) + '.');
    }
    if (v.phase === 'play') {
      var team = G.teamOf(seat), need = G.contractOf(v, team) - tricksOf(v, team);
      var tail = need > 0 ? ' You need ' + need + ' more.'
        : need === 0 ? ' Your contract is made.'
        : ' ' + count(-need, 'bag') + ' over.';
      if (v.turn !== seat) return 'Waiting for ' + seatName(v, v.turn) + '.' + tail;
      return 'Your turn. ' + (v.trick.length
        ? C.SUIT_NAME[v.trick[0].card.s] + ' were led.'
        : 'You lead.') + tail;
    }
    if (v.phase === 'handOver') return 'Hand ' + v.dealNumber + ' is over. ' + scores(v);
    if (v.winner < 0) return 'The game is over.';
    return G.teamName(v, v.winner) + ' win, ' + v.scores[v.winner] + ' to ' +
      v.scores[1 - v.winner] + '.';
  }

  SH.Words = {
    hand: hand,
    trick: trick,
    lastTrick: lastTrick,
    scores: scores,
    contract: contract,
    cardsPlayed: cardsPlayed,
    playOrder: playOrder,
    who: who,
    status: status
  };
})(typeof window !== 'undefined' ? window : globalThis);
