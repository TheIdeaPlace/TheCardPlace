/* Cribbage - the sentences a player asks for.
 *
 * What is in my hand, what is the count, how far have I to go: the answers
 * behind the review keys, the status line and the turn prompt. This is the one
 * copy. The web page calls it directly and the Windows and iOS apps through
 * host.js.
 *
 * Every function takes a VIEW (view.js), never the table's own state, so a
 * sentence can't say anything the seat asking isn't entitled to know. Nothing
 * here changes anything.
 *
 * `plain` leaves out what each card would make and score. The web page asks for
 * that always: there, working it out is left to the player. The apps read it out.
 */
(function (global) {
  'use strict';
  var SH = global.SH = global.SH || {};
  var C = SH.Cards, G = SH.Game;

  var STAGES = ['the non-dealer’s hand', 'the dealer’s hand', 'the crib'];

  function opponent(v, seat) { return v.players[G.other(seat)].name; }
  function nameFor(v, seat, i) {
    if (i < 0 || !v.players[i]) return 'nobody';
    return i === seat ? 'you' : v.players[i].name;
  }
  function cap(s) { return s ? s.charAt(0).toUpperCase() + s.slice(1) : s; }
  function list(items) {
    if (items.length < 2) return items.join('');
    return items.slice(0, -1).join(', ') + ' and ' + items[items.length - 1];
  }
  function sortedNames(cards) { return C.listNames(C.sortHand(cards)); }
  function over(v) { return v.phase === 'roundOver' || v.phase === 'gameOver'; }
  function whoseCrib(v, seat) { return v.dealer === seat ? 'your own crib' : opponent(v, seat) + '’s crib'; }
  function theCount(v) { return 'The count is ' + v.count + '.'; }

  function hand(v, seat, plain) {
    var me = v.players[seat];
    if (!me.hand.length) {
      return me.kept.length ? 'You have played all four. You kept ' + sortedNames(me.kept) + '.' : 'Your hand is empty.';
    }
    var sorted = C.sortHand(me.hand);
    var lead = 'Your ' + G.numWord(sorted.length) + (sorted.length === 1 ? ' card: ' : ' cards: ');

    if (v.phase === 'play') {
      return theCount(v) + ' ' + lead + sorted.map(function (c) {
        /* Which of them is too big to play is a rule, so that is always said. */
        if (v.count + C.value(c) > 31) return C.name(c) + ', too big to play';
        if (plain) return C.name(c);
        var got = G.pointsForPlay(v, c);
        return C.name(c) + ', worth ' + G.numWord(C.value(c)) + ', makes ' + G.numWord(got.count) +
          (v.turn === seat && got.total ? ', and scores ' + got.parts.join(' and ') : '');
      }).join('. ') + '.';
    }

    var msg = lead + sorted.map(C.describe).join(', ') + '.';
    if (v.phase === 'discard' && !me.hasDiscarded) msg += ' Two of them go to ' + whoseCrib(v, seat) + '.';
    if (v.starter) msg += ' The starter is the ' + C.describe(v.starter) + '.';
    return msg;
  }

  /* The count, what is down in this run, and on your turn whether you must say go. */
  function play(v, seat, plain) {
    if (v.phase !== 'play' && !v.pile.length) return 'The play has not started yet.';
    var run = v.pile.slice(v.runStart);
    if (!run.length) {
      return theCount(v) + (v.pile.length ? ' Nothing down since the count reset. ' : ' ') + nameFor(v, seat, v.turn) + ' to lead.';
    }
    var msg = theCount(v) + ' Down this run: ' + run.map(function (e) {
      return nameFor(v, seat, e.player) + ' the ' + C.name(e.card);
    }).join(', then ') + '.';

    if (v.phase === 'play' && v.turn === seat) {
      var legal = G.legalPlays(v, seat);
      if (!legal.length) return msg + ' Nothing in your hand fits under thirty-one, so you must say go.';
      var scoring = plain ? [] : C.sortHand(legal).map(function (c) {
        return { card: c, got: G.pointsForPlay(v, c) };
      }).filter(function (x) { return x.got.total; }).map(function (x) {
        return x.got.parts.join(' and ') + ' with the ' + C.name(x.card);
      });
      if (scoring.length) msg += ' You could score ' + list(scoring) + '.';
    }
    return msg;
  }

  function lastCount(v) { return v.lastCount || 'Nothing has been counted yet.'; }

  function scores(v, seat) {
    var target = G.targetOf(v), them = G.other(seat), name = opponent(v, seat);
    function toGo(i) { return G.numWord(Math.max(0, target - v.players[i].score)); }
    return 'You ' + v.players[seat].score + ', ' + name + ' ' + v.players[them].score + ', playing to ' + target + '. ' +
      'You need ' + toGo(seat) + ' more; ' + name + ' needs ' + toGo(them) + '.' +
      (v.gamesWon[0] || v.gamesWon[1]
        ? ' Games won: you ' + v.gamesWon[seat] + ', ' + name + ' ' + v.gamesWon[them] + '.' : '');
  }

  /* Who dealt, whose crib it is, and the starter. */
  function crib(v, seat) {
    if (v.dealer < 0) return 'Nobody has dealt yet. Cut for deal to begin.';
    var msg = (v.dealer === seat ? 'You dealt, so it is your crib.' : opponent(v, seat) + ' dealt, so the crib is theirs.') +
      (v.starter ? ' The starter is the ' + C.describe(v.starter) + '.' : ' The starter has not been turned yet.');
    if (v.phase === 'discard') {
      msg += v.players[seat].hasDiscarded
        ? ' Your two are in the crib; waiting for ' + opponent(v, seat) + '.' : ' You still have to throw two.';
    }
    if (v.phase === 'count') msg += ' Counting: ' + STAGES[v.countStage] + ' next.';
    if (v.crib.length) msg += ' The crib was ' + sortedNames(v.crib) + '.';
    return msg;
  }

  /* What has been played this hand, in order, with the count reset marked: the
   * cards both players watched land. Nothing is worked out from them. */
  function cardsPlayed(v, seat) {
    if (!v.pile.length) {
      return v.phase === 'play' ? 'Nothing has been played yet this hand.' : 'The play has not started yet.';
    }
    return 'Played this hand: ' + v.pile.map(function (e, i) {
      return (i === v.runStart && i > 0 ? 'the count reset, then ' : '') + nameFor(v, seat, e.player) + ' the ' + C.name(e.card);
    }).join(', ') + '. ' + theCount(v);
  }

  /* Who leads, and who counts first. */
  function playOrder(v, seat) {
    if (v.dealer < 0) return 'Nobody has dealt yet. The lower cut deals first and takes the first crib.';
    var first = G.other(v.dealer), dealer = nameFor(v, seat, v.dealer), leader = nameFor(v, seat, first);
    var mine = v.dealer === seat;
    return cap(dealer) + ' dealt, so ' + leader + (mine ? ' leads' : ' lead') + ' the play and ' +
      dealer + (mine ? ' answer' : ' answers') + '. At the count, ' + leader + (mine ? ' counts' : ' count') +
      ' first, then ' + dealer + ', then ' + (mine ? 'your' : dealer + '’s') + ' crib.';
  }

  /* The headline between hands: each count's total, or who won. Empty before that. */
  function result(v, seat) {
    if (v.phase === 'gameOver') return winner(v, seat) + (v.result && v.result.skunk ? ' — a ' + v.result.skunk + '.' : '.');
    if (!over(v)) return '';
    return v.countResults.map(function (c) {
      return (c.who === seat ? 'your ' : opponent(v, seat) + '’s ') + c.kind + ' ' + c.result.total;
    }).join(', ') + '.';
  }

  function winner(v, seat) {
    var w = v.gameWinner;
    return (w === seat ? 'You win' : opponent(v, seat) + ' wins') + ', ' +
      v.players[w].score + ' to ' + v.players[G.other(w)].score;
  }

  /* Why a card in the hand can't be chosen right now. */
  function idle(v, seat) {
    if (v.phase === 'cutForDeal') return 'for review, nothing is dealt yet';
    if (v.phase === 'discard') return 'for review, your throw is already in';
    if (v.phase === 'play') return 'for review, ' + opponent(v, seat) + ' is to play';
    if (v.phase === 'count') return 'for review while the hands are counted';
    return 'not playable right now';
  }

  /* What this seat should do now. Empty when there is nothing for it to do. */
  function prompt(v, seat) {
    switch (v.phase) {
      case 'idle': return 'Start the game to cut for deal.';
      case 'cutForDeal': return 'Cut for deal. The lower card deals.';
      case 'discard':
        return v.players[seat].hasDiscarded ? '' : 'Choose two cards to throw to ' + whoseCrib(v, seat) + '.';
      case 'play':
        if (v.turn !== seat) return '';
        return G.legalPlays(v, seat).length ? 'Your turn. ' + theCount(v) : 'You cannot play. Say go.';
      case 'count':
        if (v.turn !== seat) return '';
        return v.countStage === 2 ? 'Your crib to count. Turn it over.' : 'Your hand to count.';
      case 'roundOver': return 'Deal the next hand.';
      case 'gameOver': return 'Start a new game, or deal to play another.';
    }
    return '';
  }

  /* One sentence for the status line. */
  function status(v, seat) {
    var name = opponent(v, seat);
    switch (v.phase) {
      case 'idle': return 'Cribbage, playing to ' + G.targetOf(v) + '. Start the game to cut for deal.';
      case 'cutForDeal':
        return 'Cut for deal — the lower card deals and takes the first crib.' +
          (v.cutForDeal && v.cutForDeal.tie ? ' That was a tie; cut again.' : '');
      case 'discard':
        return v.players[seat].hasDiscarded ? 'Your two are in the crib. Waiting for ' + name + '.'
          : 'Throw two cards to ' + (v.dealer === seat ? 'your crib.' : name + '’s crib.');
      case 'play': return 'The count is ' + v.count + ' — ' + (v.turn === seat ? 'your turn.' : name + ' to play.');
      case 'count':
        return 'Counting: ' + STAGES[v.countStage] + (v.turn === seat ? ' — yours to count.' : ' — ' + name + ' is counting.');
      case 'roundOver':
        return 'Hand ' + v.handNumber + ' complete. You ' + v.players[seat].score + ', ' +
          name + ' ' + v.players[G.other(seat)].score + '.';
      case 'gameOver': return winner(v, seat) + '.';
    }
    return '';
  }

  SH.Words = {
    hand: hand,
    play: play,
    lastCount: lastCount,
    scores: scores,
    crib: crib,
    cardsPlayed: cardsPlayed,
    playOrder: playOrder,
    result: result,
    idle: idle,
    prompt: prompt,
    status: status
  };
})(typeof window !== 'undefined' ? window : globalThis);
