/* Plays one seeded game through SH.Host and answers with a fingerprint of it.
 *
 * Node, the Windows app's tests (Jint) and the iOS app's tests (JavaScriptCore)
 * all run THIS file against the same recorded answers in games.json, so a
 * difference between JavaScript engines shows up as a game that came out
 * differently. Every seat's events go into the fingerprint after every move, so
 * it covers the words as well as the cards.
 */
(function (global) {
  'use strict';
  var H = global.SH.Host;

  function mix(h, s) {
    for (var i = 0; i < s.length; i++) h = (Math.imul(h, 31) + s.charCodeAt(i)) | 0;
    return h;
  }

  global.playConformanceGame = function (caseJson) {
    var c = JSON.parse(caseJson), names = [], who = [], i;
    for (i = 0; i < c.seats; i++) { names.push('Player ' + (i + 1)); who.push('bot'); }
    var config = { names: names };
    for (var k in c.config) config[k] = c.config[k];

    H.useSeed(c.seed);
    H.create(JSON.stringify(config), JSON.stringify(who));
    var h = 7, moves = 0, hands = 1, heard = [];
    for (i = 0; i < c.seats; i++) heard.push(-1);

    function must(result) {
      var r = JSON.parse(result);
      if (!r.ok) throw new Error('refused: ' + r.reason);
    }
    function listen() {
      for (var s = 0; s < c.seats; s++) {
        var got = JSON.parse(H.events(s, heard[s]));
        heard[s] = got.next;
        if (got.events.length) h = mix(h, JSON.stringify(got.events));
      }
    }

    must(H.apply(0, '{"type":"start"}'));
    listen();
    for (;;) {
      if (++moves > 5000) throw new Error('the game did not finish');
      if (H.seatToAct() >= 0) H.botMove();
      else if (H.canDeal() && hands < c.hands) { hands++; must(H.apply(0, '{"type":"nextHand"}')); }
      else break;
      listen();
    }
    for (i = 0; i < c.seats; i++) h = mix(h, H.view(i));

    /* Saving and loading must lose nothing. */
    var saved = H.save();
    H.load(saved);
    if (H.save() !== saved) throw new Error('a saved game did not come back the same');
    h = mix(h, saved);
    return JSON.stringify({ moves: moves, hands: hands, fingerprint: h });
  };
})(typeof window !== 'undefined' ? window : globalThis);
