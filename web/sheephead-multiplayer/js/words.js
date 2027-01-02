/* Sheephead - the sentences a player asks for.
 *
 * What is in my hand, who is the picker, what has been played: the answers
 * behind the review keys, the status line and the turn prompt. This is the one
 * copy. The web page calls it directly and the Windows and iOS apps through
 * host.js.
 *
 * Every function takes a VIEW (view.js), never the table's own state, so a
 * sentence can't say anything the seat asking isn't entitled to know. Nothing
 * here changes anything.
 *
 * `plain` leaves out trump and point values, for a player who has turned them
 * off on the web page.
 */
(function (global) {
  'use strict';
  var SH = global.SH = global.SH || {};
  var C = SH.Cards, G = SH.Game;

  var NUMBERS = { 3: 'Three', 4: 'Four', 5: 'Five', 6: 'Six' };
  var PLACES = ['', 'one place', 'two places', 'three places', 'four places', 'five places'];

  function nameOf(v, i) { return v.players[i].name; }
  /* "Ruth is", or "You are" for a player whose name is You. */
  function be(v, i) { return nameOf(v, i) + G.vb(v, i, ' is', ' are'); }
  function size(v) { return v.players.length; }
  function spec(v) { return G.DEAL[size(v)]; }
  function count(n, what) { return n + ' ' + what + (n === 1 ? '' : 's'); }
  function names(cards, between) { return cards.map(C.name).join(between || ', '); }
  function namesOfIds(ids) { return names(ids.map(C.get)); }
  function roles(v, i, seat) {
    return G.roleTags(v, i, seat).map(function (r) { return ', ' + r; }).join('');
  }

  /* Counted from the seat's own remaining cards. */
  function trickNumber(v, seat) {
    var d = spec(v), played = v.trick.some(function (t) { return t.player === seat; });
    return Math.min(d.hand, d.hand - v.players[seat].hand.length + (played ? 0 : 1));
  }

  /* Every card is read out in full, both groups the same way: shortening some of
   * them changes the pattern half way through the sentence. */
  function hand(v, seat, plain) {
    var cards = C.sortHand(v.players[seat].hand);
    if (!cards.length) return 'Your hand is empty.';
    var trump = cards.filter(C.isTrump);
    var fail = cards.filter(function (c) { return !C.isTrump(c); });
    var holds = spec(v).partner && G.holdsPartnerCard(v, seat);

    /* Just after picking, what came from the blind is what the picker needs first. */
    return (v.phase === 'bury' && v.picker === seat && v.pickedUp.length
      ? 'From the blind: ' + namesOfIds(v.pickedUp) + '. Then your hand. ' : '') +
      'Your hand, ' + count(cards.length, 'card') + '. ' +
      (trump.length ? 'Trump: ' + names(trump) : 'No trump') + '. ' +
      (fail.length ? 'Non-trump: ' + names(fail) : 'No non-trump cards') + '.' +
      (plain ? '' : ' Worth ' + C.sumPoints(cards) + ' points.') +
      (holds ? ' You hold the Jack of Diamonds, ' + G.partnerCardMeaning(v, seat) + '.' : '');
  }

  function winning(v) {
    if (!v.trick.length) return 'Nothing played to this trick yet.';
    var led = C.effSuit(v.trick[0].card), best = v.trick[G.trickWinnerIndex(v.trick)];
    return (led === 'T' ? 'Trump' : C.SUIT_NAME[led]) + ' led. ' +
      be(v, best.player) + ' winning with ' + C.name(best.card) + '. ' +
      count(C.sumPoints(v.trick.map(function (t) { return t.card; })), 'point') + ' in the trick so far.';
  }

  function trick(v, seat, plain) {
    var head = 'Trick ' + trickNumber(v, seat) + ' of ' + spec(v).hand + '. ';
    if (!v.trick.length) return head + 'Nothing played yet. ' + nameOf(v, v.turn) + ' to lead.';
    return head + v.trick.map(function (t) {
      return nameOf(v, t.player) + ', ' + (plain ? C.name(t.card) : C.describe(t.card));
    }).join('. ') + '. ' + winning(v);
  }

  function lastTrick(v) {
    var lt = v.lastTrick;
    if (!lt) return 'No trick has been completed yet this hand.';
    return 'Last trick. ' + lt.plays.map(function (t) {
      return nameOf(v, t.player) + ', ' + C.name(t.card);
    }).join('. ') + '. ' + nameOf(v, lt.winner) + ' took it for ' + lt.points + ' points.';
  }

  function scores(v, seat) {
    return 'This hand: ' + v.players.map(function (p) {
      return p.name + ' ' + p.points + ', ' + count(p.tricksWon, 'trick');
    }).join('. ') + '.' +
      (v.picker === seat && v.buried.length ? ' You buried ' + C.sumPoints(v.buried) + ' points.' : '') +
      ' Running score: ' + v.players.map(function (p) { return p.name + ' ' + p.score; }).join(', ') + '.';
  }

  /* Who picked, and what this seat may know about the partner. */
  function picker(v, seat) {
    if (v.phase === 'idle') return 'The hand has not been dealt.';
    if (v.phase === 'pick') return 'Nobody has picked yet. ' + be(v, v.turn) + ' deciding.';
    if (v.isLeaster) {
      return 'Leaster. There is no picker; everyone plays for themselves and the fewest points wins. ' +
        'You must take at least one trick to be eligible.';
    }
    var out = v.picker === seat ? 'You are the picker.' : be(v, v.picker) + ' the picker.';
    if (!spec(v).partner) return out + ' With ' + size(v) + ' players the picker always plays alone.';

    if (v.partnerRevealed) {
      if (v.alone) return out + ' The picker is playing alone.';
      return out + ' ' + (v.partner === seat ? 'You are' : be(v, v.partner)) + ' the partner.';
    }
    if (v.picker === seat) {
      /* `alone` is not settled until the bury, but the picker has seen the card
       * by then, and keeping it or burying it comes to the same thing. */
      return out + (v.alone || G.holdsPartnerCard(v, seat)
        ? ' You have the Jack of Diamonds yourself, so you are playing alone. Nobody else knows that yet.'
        : ' Somebody else holds the Jack of Diamonds and is your secret partner.');
    }
    if (G.holdsPartnerCard(v, seat)) {
      return out + ' You hold the Jack of Diamonds, so you are the secret partner. Nobody else knows yet.';
    }
    return out + ' The Jack of Diamonds has not been played, so the partner is still unknown — ' +
      'and the picker may be holding it and playing alone.';
  }

  /* What has been played, and no more. Naming the highest trump still out is the
   * skill the game is made of. */
  function cardsPlayed(v) {
    var left = spec(v).exclude;
    var trumps = C.TRUMP_ORDER.filter(function (id) { return left.indexOf(id) < 0; }).length;
    return 'Trump played: ' + v.played.filter(C.isTrump).length + ' of ' + trumps + '. ' +
      C.FAIL_SUITS.map(function (s) {
        return C.SUIT_NAME[s] + ': ' + v.played.filter(function (c) { return C.effSuit(c) === s; }).length + ' of 6 played.';
      }).join(' ');
  }

  /* Where everyone sits in the running order. Whether the picker plays before or
   * after you changes what it is safe to lead. */
  function playOrder(v, seat) {
    var n = size(v), k, i, lines = [];
    if (v.phase === 'pick') {
      var decided = {};
      v.pickLog.forEach(function (e) { decided[e.player] = e.action; });
      for (k = 0; k < n; k++) {
        i = (v.dealer + 1 + k) % n;
        lines.push((k + 1) + ', ' + nameOf(v, i) + roles(v, i, seat) + ', ' +
          (decided[i] === 'pass' ? 'passed' : decided[i] === 'pick' ? 'picked'
            : i === v.turn ? 'deciding now' : 'still to decide'));
      }
      return 'Picking order, starting to the dealer\'s left. ' + lines.join('. ') + '.';
    }
    if (v.phase !== 'play' && v.phase !== 'handOver') {
      return 'Seating order: ' + v.players.map(function (p) { return p.name; }).join(', ') + '.';
    }

    var first = v.trick.length ? v.trick[0].player : v.leader;
    var playedBy = {}, youAt = (seat - first + n) % n;
    v.trick.forEach(function (t) { playedBy[t.player] = t.card; });
    for (k = 0; k < n; k++) {
      i = (first + k) % n;
      lines.push((k + 1) + ', ' + nameOf(v, i) + roles(v, i, seat) +
        (v.phase !== 'play' ? '' : playedBy[i] ? ', played ' + C.name(playedBy[i]) : ', to play'));
    }
    var out = 'Play order for this trick, starting with the lead. ' + lines.join('. ') + '.';
    if (youAt === 0) out += ' You lead.';
    else if (youAt === n - 1) out += ' You play last.';

    if (!v.isLeaster && v.picker >= 0) {
      var delta = (v.picker - first + n) % n - youAt;
      out += delta === 0 ? ' You are the picker.'
        : ' The picker plays ' + PLACES[Math.abs(delta)] + (delta > 0 ? ' after you.' : ' before you.');
    }
    if (v.phase === 'play' && !playedBy[seat]) {
      var after = [];
      for (k = youAt + 1; k < n; k++) after.push(nameOf(v, (first + k) % n));
      out += after.length ? ' ' + after.length + (after.length === 1 ? ' player plays' : ' players play') +
        ' after you: ' + after.join(', ') + '.' : ' Nobody plays after you.';
    }
    return out;
  }

  function who(v, seat) {
    var d = spec(v), list = v.players.map(function (p, i) {
      return p.name + (i === seat ? ' (you)' : '') + (i === v.dealer ? ', dealer' : '');
    });
    return NUMBERS[size(v)] + ' players: ' + G.list(list) + '. ' + count(d.hand, 'card') + ' each and ' +
      count(d.blind, 'card') + ' in the blind.' +
      (d.partner ? ' The Jack of Diamonds names the picker\'s partner.' : ' The picker always plays alone.');
  }

  /* The outcome in one line. Empty until the hand is over. */
  function result(v, seat) {
    var r = v.result;
    if (!r) return '';
    if (r.leaster) {
      return nameOf(v, r.winners[0]) + G.vb(v, r.winners[0], ' wins', ' win') + ' the leaster with the fewest points.';
    }
    /* One player takes a singular verb and two take a plural. */
    var does = r.pickerWins ? ' win' : ' lose';
    return nameOf(v, v.picker) + (v.alone
      ? does + G.vb(v, v.picker, 's', '') + ' alone'
      : ' and ' + nameOf(v, v.partner) + does) + ' — ' + r.label + '.';
  }

  /* The blind and the bury, once the hand is over. Empty until then. `plain`
   * leaves out the cards, for the web page, which shows them as cards. */
  function reveal(v, seat, plain) {
    if (v.phase !== 'handOver' || !v.dealt) return '';
    var blind = v.dealt.blind.map(C.get), last = v.trickLog[v.trickLog.length - 1];
    if (v.isLeaster) {
      return 'Nobody picked, so the blind was worth ' + C.sumPoints(blind) + ' to ' +
        nameOf(v, last.winner) + ' with the last trick.' + (plain ? '' : ' Blind: ' + names(blind) + '.');
    }
    return 'The blind, and what ' + nameOf(v, v.picker) + ' buried (' + C.sumPoints(v.buried) +
      ' points, counted for the picker\'s team).' +
      (plain ? '' : ' Blind: ' + names(blind) + '. Buried: ' + names(v.buried) + '.');
  }

  /* Why a card in the hand can't be chosen right now. Never "not your turn" when
   * it is: while deciding on the blind the cards are there to be read. */
  function idle(v, seat) {
    switch (v.phase) {
      case 'pick':
        return v.turn === seat ? 'for review while you decide whether to pick'
          : 'for review, ' + be(v, v.turn) + ' deciding whether to pick';
      case 'bury':
        return v.picker === seat ? 'for review while you choose what to bury'
          : 'for review, ' + be(v, v.picker) + ' burying';
      case 'play': return 'not your turn, ' + be(v, v.turn) + ' to play';
      case 'handOver': return 'the hand is over';
    }
    return 'not playable right now';
  }

  /* What this seat should do now. Empty when there is nothing for it to do. */
  function prompt(v, seat) {
    var d = spec(v);
    switch (v.phase) {
      case 'handOver': return 'Choose Deal next hand.';
      case 'pick':
        return v.turn === seat ? 'Your turn. Pick up the blind of ' + d.blind + ' cards, or pass?' : '';
      case 'bury':
        return v.picker === seat ? 'You picked. Choose ' + d.blind + ' cards to bury, then choose Bury.' : '';
      case 'play':
        if (v.turn !== seat) return '';
        return v.trick.length ? 'Your turn to play. ' + winning(v)
          : 'Your lead. Trick ' + trickNumber(v, seat) + ' of ' + d.hand + '.';
    }
    return '';
  }

  /* One sentence for the status line. */
  function status(v, seat) {
    var d = spec(v);
    switch (v.phase) {
      case 'idle': return 'Ready to start.';
      case 'pick':
        return v.turn === seat ? 'Your turn: pick up the blind (' + d.blind + ' cards) or pass?'
          : 'Waiting for ' + nameOf(v, v.turn) + ' to pick or pass.';
      case 'bury':
        return v.picker === seat ? 'You picked. Bury ' + d.blind + ' cards.'
          : nameOf(v, v.picker) + ' picked and' + G.vb(v, v.picker, ' is', ' are') + ' burying.';
      case 'play':
        return 'Trick ' + trickNumber(v, seat) + ' of ' + d.hand + ' — ' +
          (v.turn === seat ? 'your turn to play.' : nameOf(v, v.turn) + ' to play.');
    }
    return 'Hand ' + v.handNumber + ' complete.';
  }

  SH.Words = {
    hand: hand,
    trick: trick,
    lastTrick: lastTrick,
    scores: scores,
    picker: picker,
    cardsPlayed: cardsPlayed,
    playOrder: playOrder,
    who: who,
    result: result,
    reveal: reveal,
    idle: idle,
    prompt: prompt,
    status: status
  };
})(typeof window !== 'undefined' ? window : globalThis);
