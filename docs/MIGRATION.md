# Moving The Card Place into one repository

The rule for the whole move: nothing that works today stops working. Each old part stays live until
its replacement has been proven, and every switch can be undone.

## Who deploys what today

| Part | Source of the live version | How it goes out |
| --- | --- | --- |
| Website, `theideaplace.github.io/TheWorkBench/thecardplace/` | TheWorkBench, `thecardplace/` | TheWorkBench `publish-guide.yml`, on a push to main |
| Five online rooms (`hearts-room`, `euchre-room`, `spades-room`, `cribbage-room`, `sheephead-room` on Cloudflare) | TheWorkBench, `thecardplace/` | TheWorkBench `deploy-*-room.yml`, on a push to main |
| iPhone and iPad app, 1.0 build 6 | TheWorkBench when it was built; the same files are in `ios/` here | By hand on a Mac, `ios/scripts/release-testflight.sh` |
| Windows app, 1.0.0 | This repository | A `v*` tag, `release.yml` |

## What moved

`web/` is TheWorkBench's `thecardplace/`, and `ios/` is `thecardplace/ios/`, both with their
history. Issue and pull request numbers in those commit messages name TheWorkBench. The Windows
history, releases and `v1.0.0` tag are unchanged.

## Until the switch-over

- The `deploy-*-room.yml` workflows here are locked: they don't run on a push, and the deploy job
  needs the `ROOM_DEPLOYS` repository variable. Only one repository may deploy a room.
- Links a player sees (bug reports, the privacy page, the App Store listing) still name the live
  addresses on TheWorkBench.
- An urgent fix to the live web games goes to TheWorkBench first, since that is what deploys, and
  then here.
- `v*` tags are Windows releases only. iOS versions are in `ios/project.yml`.

## Changes that go live at the switch-over

These are in `web/` here and not in the live games yet:

- Hearts and Spades report an engine fault as `fatal`, so an online table stops and says so instead
  of carrying on with a broken game.
- The Sheephead computer players go through the same checked door as everybody else's.
- Hearts uses the Windows app's wording for its review sentences, its status line and the end of a
  hand. "Cards played" adds what has gone by suit, the end of a hand adds the running scores, and
  the end of a game says who reached the target. This also corrects "Who is here", which called
  every person "you", and the queen of spades in "Cards played".
- Spades, Euchre, Cribbage and Sheephead use the Windows app's wording in the same way.
- Sheephead tells a secret partner that they are the partner, counts 12 trump at a table of four, and
  tells a picker who holds the jack of diamonds that they are alone during the bury. The live game
  gets all three wrong. The picker hears "From the blind" and the two cards, and "You buried" and the
  points now comes after the line everybody hears. Both are in the log. The prompt to bury says
  "choose Bury", and the reasons a move is refused are clearer.
- A new target score in Cribbage waits for the next game. In the live game it applies from the next
  hand, and can give the game to the wrong player.
- Euchre files the last hand of a game under that game. A table that was saved between two games by
  the old code skips one game number, and nothing else about it is wrong.
- The keyboard is never left nowhere. In the live games a played card, a bid, a pass or a throw to
  the crib drops focus to the top of the page while the others play. Now it goes to the next card in
  the hand, and after the last card to the button that deals the next hand, when that appears. The
  "move focus on my turn" setting doesn't change this, and nobody who is somewhere is moved.
  `web/shared/js/focus.js` does it for every game.
- In Euchre, Cribbage and Sheephead the card being read keeps focus while the others play. So that
  it isn't read out again after every play, a card in Euchre and Sheephead now says "not your turn
  yet" rather than naming who is to play. The heading and W still name them.
- A held key is one press in every game. In the live Euchre, Cribbage and Sheephead, holding Enter, N
  or a number can play several cards.
- Enter on a card in Cribbage that can't be played yet says why. In the live game it does nothing.
- In Euchre and Cribbage, going from the keyboard help to the rules stays at the rules.
- Cards chosen to pass, bury, put back or throw stay chosen if an online table refuses the move.

## The switch-over

1. Publish the site from here to `theideaplace.github.io/TheCardPlace/`. It is the same origin, so
   saved settings carry over and the rooms accept it. Bring back the check in
   `web/shared/tests/wiring.js` that the publishing workflow covers every game. TheWorkBench's copy
   has it. Without it, a game can merge with every test passing and never reach the site.
   Script addresses have no version, so a browser may mix an old page with new scripts, and every
   game needs its new `words.js`. The new address has nothing cached. If the old address is ever
   updated in place, add a version to the script addresses first. Update the rooms with the site: a
   new page on an old room can't read the last count in Cribbage, and never says how many points were
   buried in Sheephead.
2. Check every page there, and a real online table in each of the five games.
   With JAWS and NVDA, in Hearts and Spades, stay on the card that will be chosen for you and press N
   until your turn comes. The card should be read again. That has not been heard yet. In all five
   games, at a timed pace, listen to what is said right after a bid, a pass and a played card, and
   whether the move to the deal button interrupts reading after the last card.
3. Turn off the room deploys in TheWorkBench, then turn them on here. This repository needs:
   - the `CLOUDFLARE_API_TOKEN` secret
   - the `CLOUDFLARE_ACCOUNT_ID` and `CLOUDFLARE_SUBDOMAIN` variables. Without the subdomain, the
     checks after a deploy are skipped and the run still passes.
   - the `ROOM_DEPLOYS` variable set to `on`
   - the commented-out `push` trigger restored in all five `deploy-*-room.yml` workflows
4. Replace TheWorkBench's pages with ones that forward to the new addresses, keeping the query and
   fragment. Update `404.html` there, and the older forwarder in `kellylford/kellylford.github.io`.
5. Change the in-game links, `LIVE` in `web/shared/tests/wiring.js`, and the store listing
   addresses.
6. Remove the source from TheWorkBench.

To go back: publish TheWorkBench's site again from the commit before step 4, and swap the room
deploys back. The rooms keep their names, addresses and stored tables throughout, so no table is
lost either way.
