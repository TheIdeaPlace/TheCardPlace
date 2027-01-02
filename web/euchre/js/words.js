/* Euchre - the sentences a player asks for.
 *
 * What is in my hand, what is trump, what has been played: the answers behind
 * the review keys, the status line and the turn prompt. This is the one copy.
 * The web page calls it directly and the Windows and iOS apps through host.js.
 *
 * Every function takes a VIEW (view.js), never the table's own state, so a
 * sentence can't say anything the seat asking isn't entitled to know. Nothing
 * here changes anything.
 *
 * `plain` leaves out what each card counts as, for a player who has turned the
 * fuller announcements off on the web page.
 */
(function (global) {
  'use strict';
  var SH = global.SH = global.SH || {};
  var C = SH.Cards, G = SH.Game;

  var NUMBERS = ['no', 'one', 'two', 'three', 'four', 'five', 'six'];
  var PLACES = ['', 'one place', 'two places', 'three places'];

  function seatName(v, i) { return v.players[i] ? v.players[i].name : 'the table'; }
  /* "Ruth is", or "You are" for a player whose name is You. */
  function be(v, i) { return seatName(v, i) + (v.players[i] ? G.vb(v, i, ' is', ' are') : ' is'); }
  function suit(s) { return C.SUIT_NAME[s]; }
  function lower(s) { return C.SUIT_NAME[s].toLowerCase(); }
  function cap(s) { return s.charAt(0).toUpperCase() + s.slice(1); }
  function count(n, one, many) { return (NUMBERS[n] || n) + ' ' + (n === 1 ? one : many); }
  function list(items) {
    if (items.length < 2) return items.join('');
    return items.slice(0, -1).join(', ') + ' and ' + items[items.length - 1];
  }
  function card(v, c, plain) { return plain ? C.name(c) : C.describe(c, v.trump); }
  function trickNumber(v) { return Math.min(G.HAND_SIZE, v.trickLog.length + 1); }
  function tricksOf(v, team) {
    return v.players.reduce(function (n, p, i) { return n + (G.teamOf(i) === team ? p.tricksWon : 0); }, 0);
  }
  function roles(v, i, seat) {
    return G.roleTags(v, i, seat).map(function (r) { return ', ' + r; }).join('');
  }

  /* Grouped by trump and then by suit, with the bowers named. Every card is
   * read out in full: shortening some of them changes the pattern half way
   * through the sentence and makes it harder to follow. */
  function grouped(cards, trump) {
    var groups = [];
    C.sortHand(cards, trump).forEach(function (c) {
      var s = C.effSuit(c, trump), last = groups[groups.length - 1];
      if (!last || last.suit !== s) groups.push(last = { suit: s, cards: [] });
      var bower = C.bower(c, trump);
      last.cards.push(C.name(c) + (bower ? ', the ' + bower + ' bower' : ''));
    });
    return groups.map(function (g) {
      return (trump && g.suit === trump ? 'Trump' : suit(g.suit)) + ': ' + g.cards.join(', ');
    }).join('. ');
  }

  /* During the bidding this says what the hand would be worth, because that is
   * the question a bid turns on, and working it out from cards heard one at a
   * time is a memory exercise somebody looking at them doesn't have. */
  function hand(v, seat) {
    var cards = v.players[seat].hand;
    if (!cards.length) return 'Your hand is empty.';

    if (v.phase === 'bid1') {
      var up = C.name(v.upcard), t = v.upcard.s;
      var mine = cards.filter(function (c) { return C.isTrump(c, t); });
      var rest = cards.filter(function (c) { return !C.isTrump(c, t); });
      return 'With ' + lower(t) + ' as trump you would hold ' + count(mine.length, 'trump', 'trump') + '. ' +
        (mine.length ? grouped(mine, t) + '. ' : '') +
        (rest.length ? 'The rest: ' + grouped(rest, t) + '.' : 'Nothing else.') +
        (v.dealer === seat ? ' You are the dealer, so the ' + up + ' would come to you and you would put a card back.'
          : v.dealer === G.partnerOf(seat) ? ' Your partner is dealing, so the ' + up + ' would go to them.'
          : ' ' + be(v, v.dealer) + ' dealing, so the ' + up + ' would go to the other side.');
    }

    if (v.phase === 'bid2') {
      return 'Your hand: ' + grouped(cards, null) + '. ' + suit(v.deniedSuit) + ' cannot be named. ' +
        'Trump you would hold: ' + C.SUITS.filter(function (s) { return s !== v.deniedSuit; }).map(function (s) {
          return lower(s) + ' ' + cards.filter(function (c) { return C.isTrump(c, s); }).length;
        }).join(', ') + '.';
    }

    /* The dealer's sixth card comes first: it is the one they have to act on. */
    return (v.phase === 'discard' && v.dealer === seat ? 'You took the ' + C.name(v.upcard) + '. ' : '') +
      'Your hand, ' + count(cards.length, 'card', 'cards') + '. ' + grouped(cards, v.trump) + '.' +
      (v.sittingOut === seat ? ' These are out of play this hand — ' + be(v, v.maker) + ' playing alone.' : '');
  }

  function winning(v, plain) {
    var led = C.effSuit(v.trick[0].card, v.trump);
    var best = v.trick[G.trickWinnerIndex(v.trick, v.trump)];
    return (led === v.trump ? 'Trump' : suit(led)) + ' led. ' + be(v, best.player) +
      ' winning with the ' + card(v, best.card, plain) + '.';
  }

  function trick(v, seat, plain) {
    var head = 'Trick ' + trickNumber(v) + ' of ' + G.HAND_SIZE + '. ';
    if (!v.trick.length) return head + 'Nothing played yet. ' + seatName(v, v.turn) + ' to lead.';
    return head + v.trick.map(function (t) {
      return seatName(v, t.player) + ', ' + card(v, t.card, plain);
    }).join('. ') + '. ' + winning(v, plain);
  }

  function lastTrick(v) {
    if (!v.lastTrick) return 'No trick has been completed yet this hand.';
    return 'Trick ' + v.lastTrick.number + '. ' + v.lastTrick.plays.map(function (t) {
      return seatName(v, t.player) + ', ' + C.name(t.card);
    }).join('. ') + '. ' + seatName(v, v.lastTrick.winner) + ' took it.';
  }

  /* Tricks belong to a side in euchre, not to a player, and the side's count is
   * what decides the hand. */
  function scores(v, seat) {
    var us = G.teamOf(seat), them = 1 - us;
    var out = 'Tricks this hand: you and ' + seatName(v, G.partnerOf(seat)) + ' ' + tricksOf(v, us) + ', ' +
      G.sideWords(v, them) + ' ' + tricksOf(v, them) + '. Game ' + v.gameNumber + ' to ' + G.targetOf(v) +
      ': you ' + v.scores[us] + ', them ' + v.scores[them] + '.';
    if (v.gamesWon[0] || v.gamesWon[1]) {
      out += ' Games won: you ' + v.gamesWon[us] + ', them ' + v.gamesWon[them] + '.';
    }
    if (v.maker < 0 || v.phase === 'handOver') return out;
    var makers = G.teamOf(v.maker), need = 3 - tricksOf(v, makers);
    if (makers === us) {
      return out + (need > 0 ? ' You need ' + count(need, 'more trick', 'more tricks') + ' to make it.'
        : ' You have made it.');
    }
    return out + (need > 0 ? ' They need ' + count(need, 'more trick', 'more tricks') + '; ' +
      count(3 - tricksOf(v, us), 'more trick', 'more tricks') + ' euchres them.' : ' They have made it.');
  }

  /* Only passes can be here: anything else ends the round. */
  function passed(v, round) {
    var seats = v.bidLog.filter(function (b) { return b.action === 'pass' && b.round === round; })
      .map(function (b) { return b.player; });
    var names = seats.map(function (i) { return seatName(v, i); });
    if (!names.length) return 'Nobody has bid yet this round.';
    return names.join(', ') + (names.length === 1 ? G.vb(v, seats[0], ' has', ' have') : ' have') + ' passed.';
  }

  /* Trump, who made it, who is with whom and who is sitting out. */
  function trump(v, seat) {
    var partner = G.partnerOf(seat);
    var out = 'Your partner is ' + seatName(v, partner) + ', in seat ' + (partner + 1) + '. ';
    if (v.phase === 'bid1') {
      return out + 'The upcard is the ' + C.name(v.upcard) + ', so ' + lower(v.upcard.s) + ' are on offer. ' +
        be(v, v.dealer) + ' dealing. ' + passed(v, 1);
    }
    if (v.phase === 'bid2') {
      return out + 'The ' + C.name(v.upcard) + ' was turned down, so ' + lower(v.deniedSuit) +
        ' cannot be named. ' + be(v, v.dealer) + ' dealing' +
        (v.config.stickTheDealer ? ' and must name a suit if it reaches them' : '') + '. ' + passed(v, 2);
    }
    if (v.maker < 0) return out + 'Nobody has made trump yet.';
    return out + suit(v.trump) + ' are trump, made by ' + (v.maker === seat ? 'you' : seatName(v, v.maker)) +
      (G.teamOf(v.maker) === G.teamOf(seat) ? ', on your side' : ', against you') + '. ' +
      'The right bower is the Jack of ' + suit(v.trump) +
      ' and the left bower is the Jack of ' + suit(C.SAME_COLOUR[v.trump]) + '. ' +
      (v.alone ? (v.maker === seat ? 'You are' : be(v, v.maker)) + ' playing alone, so ' +
        (v.sittingOut === seat ? 'you are' : be(v, v.sittingOut)) + ' sitting this hand out. ' : '') +
      'The upcard was the ' + C.name(v.upcard) +
      (v.upcardStatus === 'turnedDown' ? ', turned down.' : ', taken by ' + seatName(v, v.dealer) + '.');
  }

  /* What has been played, and never what has not. Working out what is still to
   * come is the game, and a key that does it takes the skill away from whoever
   * presses it. */
  function cardsPlayed(v) {
    if (!v.upcard) return 'No hand has been dealt yet, so there is nothing to count.';
    if (!v.trump) {
      return 'Trump has not been decided yet, so there is nothing to count. The upcard is the ' +
        C.name(v.upcard) + '.';
    }
    /* `played` already has the cards of the trick on the table. */
    function gone(s) { return v.played.filter(function (c) { return C.effSuit(c, v.trump) === s; }).length; }
    return 'Trump played: ' + gone(v.trump) + ' of 7. ' +
      C.SUITS.filter(function (s) { return s !== v.trump; }).map(function (s) {
        return suit(s) + ': ' + count(gone(s), 'card', 'cards') + ' played. ';
      }).join('') + 'The upcard was the ' + C.name(v.upcard) + '.';
  }

  function biddingOrder(v, seat) {
    var round = v.phase === 'bid1' ? 1 : 2, said = {};
    v.bidLog.forEach(function (b) { if (b.action === 'pass' && b.round === round) said[b.player] = 'passed'; });
    return 'Bidding order, starting to the dealer\'s left. ' + v.players.map(function (p, k) {
      var i = (v.dealer + 1 + k) % G.SEATS;
      return (k + 1) + ', ' + seatName(v, i) + roles(v, i, seat) + ', ' +
        (said[i] || (i === v.turn ? 'deciding now' : 'still to decide'));
    }).join('. ') + '.';
  }

  /* Where everyone comes in this trick. Whether the maker plays before or after
   * you changes what is safe to lead. */
  function playOrder(v, seat) {
    if (v.phase === 'bid1' || v.phase === 'bid2') return biddingOrder(v, seat);
    if (v.phase !== 'play' && v.phase !== 'handOver') {
      return 'Seating order: ' + v.players.map(function (p, i) { return p.name + roles(v, i, seat); }).join(', ') + '.';
    }
    var playing = v.phase === 'play', played = {}, order = [];
    v.trick.forEach(function (t) { played[t.player] = t.card; });
    for (var i = v.trick.length ? v.trick[0].player : v.leader; order.length < G.activeCount(v); i = G.nextActive(v, i)) {
      order.push(i);
    }
    var out = 'Play order for this trick, starting with the lead. ' + order.map(function (p, k) {
      return (k + 1) + ', ' + seatName(v, p) + roles(v, p, seat) +
        (!playing ? '' : played[p] ? ', played the ' + C.name(played[p]) : ', to play');
    }).join('. ') + '.';
    if (v.sittingOut >= 0) {
      out += ' ' + (v.sittingOut === seat ? 'You are' : be(v, v.sittingOut)) +
        ' sitting out, so there are only three cards to this trick.';
    }
    var me = order.indexOf(seat), maker = order.indexOf(v.maker);
    if (me < 0) return out;
    if (me === 0) out += ' You lead.';
    else if (me === order.length - 1) out += ' You play last.';
    if (maker >= 0 && maker !== me) {
      out += ' The maker plays ' + PLACES[Math.abs(maker - me)] + (maker > me ? ' after you.' : ' before you.');
    }
    if (playing && !played[seat]) {
      var after = order.slice(me + 1).map(function (p) { return seatName(v, p); });
      out += after.length ? ' ' + after.length + (after.length === 1 ? ' player plays' : ' players play') +
        ' after you: ' + after.join(', ') + '.' : ' Nobody plays after you.';
    }
    return out;
  }

  /* Each chair, and whose move it is. `waited` is how many seconds the table has
   * been waiting, where somebody is counting: silence at an online table could be
   * a player thinking or a player gone. */
  function seats(v, seat, waited) {
    var out = v.players.map(function (p, i) {
      return 'Seat ' + (i + 1) + ', ' + p.name + ', ' +
        (p.occupant === 'human' ? (i === seat ? 'you' : 'a person')
          : p.occupant === 'away' ? 'away, played by the computer' : 'the computer') +
        (i === G.partnerOf(seat) ? ', your partner' : '') +
        (G.teamOf(i) === G.teamOf(seat) ? '' : ', against you') + '.';
    }).join(' ');
    var next = G.seatToAct(v);
    if (next >= 0) {
      return out + ' ' + (next === seat ? 'It is your turn' : 'Waiting for ' + seatName(v, next)) +
        (waited >= 3 ? ', for ' + waited + ' seconds now' : '') + '.';
    }
    if (v.gameOver) return out + ' The game is over.';
    return out + (v.phase === 'handOver' ? ' The hand is over; the table is waiting for somebody to deal.' : '');
  }

  function who(v, seat, waited) {
    var alone = v.players.every(function (p, i) { return i === seat || p.occupant === 'bot'; });
    return (alone ? 'You are playing against the computer. ' : '') +
      'Your partner is ' + seatName(v, G.partnerOf(seat)) + '. ' + seats(v, seat, waited);
  }

  /* Who won the hand, and how. */
  function result(v, seat) {
    var r = v.result;
    if (!r) return '';
    if (r.thrownIn) return 'Everybody passed twice, so the hand was thrown in. Nobody scored.';
    var us = G.teamOf(seat), ours = G.teamOf(r.maker) === us;
    var head = (r.maker === seat ? 'You' : seatName(v, r.maker)) + ' made ' + lower(r.trump) +
      (r.alone ? ', alone' : '') + ' and took ' + count(r.made, 'trick', 'tricks') + '. ';
    if (r.euchred) {
      return head + (ours ? 'You were euchred — two points against you.' : 'Euchred — two points to you.');
    }
    /* Capitalized: some voices read a lower case start as the same sentence. */
    return head + cap(count(r.deltas[ours ? us : 1 - us], 'point', 'points')) + (ours ? ' to you.' : ' to them.');
  }

  /* What became of the upcard, once the hand is over. */
  function upcard(v) {
    if (!v.dealt) return '';
    var up = C.get(v.dealt.upcard);
    if (v.result && v.result.thrownIn) {
      return 'Nobody took the ' + C.name(up) + ' and nobody named a suit, so the hand was thrown in.';
    }
    if (v.upcardStatus === 'turnedDown') {
      return 'The ' + C.name(up) + ' was turned down, so ' + lower(up.s) + ' could not be named. ' +
        seatName(v, v.maker) + ' named ' + lower(v.trump) + ' instead.';
    }
    return seatName(v, v.dealer) + ' took the ' + C.name(up) + ' and put back the ' + C.name(v.discard) + '.';
  }

  /* Everything that was face down. Empty while a hand is being played. */
  function reveal(v) {
    if (!v.dealt) return '';
    function name(c) { return C.describe(c, v.trump); }
    return upcard(v) + ' Upcard: ' + name(C.get(v.dealt.upcard)) + '.' +
      (v.discard ? ' Put back: ' + name(v.discard) + '.' : '') +
      ' Kitty: ' + list(v.kitty.map(name)) + '.';
  }

  function status(v, seat) {
    var mine = G.seatToAct(v) === seat, waiting = 'Waiting for ' + seatName(v, v.turn) + '.';
    switch (v.phase) {
      case 'bid1':
        return 'Bidding, round one. The upcard is the ' + C.name(v.upcard) + '. ' +
          (mine ? 'Your turn: order it up or pass?' : waiting);
      case 'bid2':
        return 'Bidding, round two. ' + suit(v.deniedSuit) + ' turned down. ' +
          (mine ? 'Your turn: name a suit or pass?' : waiting);
      case 'discard':
        return mine ? 'You took the upcard. Put one card back.'
          : seatName(v, v.dealer) + ' took the upcard and ' + G.vb(v, v.dealer, 'is', 'are') + ' putting a card back.';
      case 'play':
        return suit(v.trump) + ' are trump — trick ' + trickNumber(v) + ' of ' + G.HAND_SIZE + ' — ' +
          (v.sittingOut === seat ? 'you are sitting out this hand.'
            : mine ? 'your turn to play.' : seatName(v, v.turn) + ' to play.');
      case 'handOver':
        var us = G.teamOf(seat), won = v.gameWinner;
        return 'Hand ' + v.handNumber + ' complete. ' + (v.gameOver
          ? 'Game over — ' + G.sideWords(v, won) + ' win, ' + v.scores[won] + ' to ' + v.scores[1 - won] + '.'
          : 'Score ' + v.scores[us] + ' to ' + v.scores[1 - us] + '.');
    }
    return 'No hand has been dealt yet.';
  }

  /* What the table says when it becomes a seat's move. Empty when it isn't. */
  function prompt(v, seat, plain) {
    if (v.phase === 'handOver') return v.gameOver ? 'Choose Start a new game.' : 'Choose Deal next hand.';
    if (v.phase === 'play' && v.sittingOut === seat) {
      return 'You are sitting out this hand while ' + seatName(v, v.maker) + ' plays alone.';
    }
    if (G.seatToAct(v) !== seat) return '';
    if (v.phase === 'bid1') {
      return 'Your turn to bid. The upcard is the ' + C.name(v.upcard) + '. Order it up to make ' +
        lower(v.upcard.s) + ' trump, or pass.';
    }
    if (v.phase === 'bid2') {
      return 'Your turn to bid. ' + suit(v.deniedSuit) + ' were turned down. Name another suit, or pass.';
    }
    if (v.phase === 'discard') return 'You took the upcard. Choose one card to put back.';
    if (!v.trick.length) return 'Your lead. Trick ' + trickNumber(v) + ' of ' + G.HAND_SIZE + '.';
    return 'Your turn to play. ' + winning(v, plain);
  }

  /* What to lead or follow. */
  function hint(v) {
    if (v.phase !== 'play') return '';
    if (!v.trick.length) return 'Lead any card from your hand. ' + suit(v.trump) + ' are trump.';
    var led = C.effSuit(v.trick[0].card, v.trump);
    return led === v.trump
      ? 'Trump was led. Follow with trump if you have any — including the left bower, the Jack of ' +
        suit(C.SAME_COLOUR[v.trump]) + '.'
      : 'Follow ' + lower(led) + ' if you can.';
  }

  /* Said once, as the game opens. */
  function opening(v, seat) {
    var others = [0, 1, 2, 3].filter(function (i) { return G.teamOf(i) !== G.teamOf(seat); });
    return 'Euchre to ' + G.targetOf(v) + ' points. You are in seat ' + (seat + 1) + '; ' +
      be(v, G.partnerOf(seat)) + ' your partner, across the table. ' +
      seatName(v, others[0]) + ' and ' + seatName(v, others[1]) + ' are against you.';
  }

  SH.Words = {
    hand: hand,
    trick: trick,
    lastTrick: lastTrick,
    scores: scores,
    trump: trump,
    cardsPlayed: cardsPlayed,
    playOrder: playOrder,
    seats: seats,
    who: who,
    result: result,
    upcard: upcard,
    reveal: reveal,
    status: status,
    prompt: prompt,
    hint: hint,
    opening: opening
  };
})(typeof window !== 'undefined' ? window : globalThis);
