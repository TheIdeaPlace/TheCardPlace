/* Plays one seeded game through SH.Host and answers with a fingerprint of it.
 *
 * Node, the Windows app's tests (Jint) and the iOS app's tests (JavaScriptCore)
 * all run THIS file against the same recorded answers in games.json, so a
 * difference between JavaScript engines shows up as a game that came out
 * differently. After every move the fingerprint takes in who moved, what every
 * seat heard, what every seat can see, every review sentence and what the next
 * seat may do. Along the
 * way it tries moves that must be refused, and takes in the reasons.
 */
(function (global) {
  'use strict';
  var H = global.SH.Host;
  /* Held here because in Node's vm every look at a global is slow, and this is
   * used once per character. */
  var imul = Math.imul;

  function mix(h, s) {
    for (var i = 0; i < s.length; i++) h = (imul(h, 31) + s.charCodeAt(i)) | 0;
    return h;
  }

  global.playConformanceGame = function (caseJson) {
    var c = JSON.parse(caseJson), names = [], who = [], i;
    for (i = 0; i < c.seats; i++) { names.push('Player ' + (i + 1)); who.push('bot'); }
    var config = { names: names };
    /* Sorted, because a saved game keeps its settings in the order they were
     * given, and a caller that parsed the case may not have kept it. */
    Object.keys(c.config).sort().forEach(function (k) { config[k] = c.config[k]; });

    H.useSeed(c.seed);
    H.create(JSON.stringify(config), JSON.stringify(who));
    var h = 7, moves = 0, hands = 1, refusals = 0, heard = [];
    for (i = 0; i < c.seats; i++) heard.push(-1);

    function must(result) {
      var r = JSON.parse(result);
      if (!r.ok) throw new Error('refused: ' + r.reason);
    }
    function mustNot(seat, action) {
      var answer = H.apply(seat, JSON.stringify(action)), r = JSON.parse(answer);
      if (r.ok || r.fatal) throw new Error('not refused: ' + JSON.stringify(action) + ' ' + answer);
      h = mix(h, answer);
      refusals++;
    }
    var words = JSON.parse(H.words());
    function look() {
      for (var s = 0; s < c.seats; s++) {
        var got = JSON.parse(H.events(s, heard[s]));
        heard[s] = got.next;
        if (got.events.length) h = mix(h, JSON.stringify(got.events));
        h = mix(h, H.view(s));
        for (var w = 0; w < words.length; w++) h = mix(h, H.say(words[w], s));
      }
    }

    must(H.apply(0, '{"type":"start"}'));
    look();
    for (;;) {
      if (++moves > 5000) throw new Error('the game did not finish');
      var seat = H.seatToAct();
      if (seat >= 0) {
        var legal = H.legal(seat), l = JSON.parse(legal), cannot = Object.keys(l.refusals);
        h = mix(h, legal);
        if (cannot.length) mustNot(seat, { type: 'play', card: cannot[0] });
        if (l.cards.length) mustNot((seat + 1) % c.seats, { type: 'play', card: l.cards[0] });
        var moved = H.botMove();
        if (moved !== seat) throw new Error('seat ' + seat + ' was to move and ' + moved + ' did');
      } else if (H.canDeal() && !H.isOver() && hands < c.hands) {
        hands++;
        must(H.apply(0, '{"type":"nextHand"}'));
      } else break;
      look();
    }
    for (i = 0; i < c.seats; i++) h = mix(h, H.transcript(i));

    /* Saving and loading must lose nothing. */
    var saved = H.save();
    H.load(saved);
    if (H.save() !== saved) throw new Error('a saved game did not come back the same');
    h = mix(h, saved);
    return JSON.stringify({ moves: moves, hands: hands, refusals: refusals, over: H.isOver(), fingerprint: h });
  };
})(typeof window !== 'undefined' ? window : globalThis);
