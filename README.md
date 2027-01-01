# The Card Place

Hearts, Euchre, Spades, Cribbage and Sheephead for the web, Windows, iPhone and iPad.

| Where | What | Guide |
| --- | --- | --- |
| [`web/`](web) | The browser games, and the servers for playing with other people | [web/TESTING.md](web/TESTING.md) |
| [`ios/`](ios) | The iPhone and iPad app (SwiftUI) | [ios/README.md](ios/README.md) |
| [`src/`](src), [`tests/`](tests), [`build/`](build) | The Windows app (WPF) | [docs/WINDOWS.md](docs/WINDOWS.md) |
| [`docs/`](docs) | Guides, release notes and Store text | |

Get the games from [The Idea Place projects page](https://theideaplace.net/projects/).

## Tests

GitHub runs the tests for whatever a pull request touches:

- `card-games-tests.yml`: the browser games and the shared online code
- `ios-tests.yml`: the Swift engines, and the app on a simulator
- `tests.yml`: the Windows engines and the app itself

All three also play the recorded games in `web/shared/tests/conformance/games.json` with the shared
rules, and must get the same result. [docs/SHARED-RULES.md](docs/SHARED-RULES.md) explains why.

## Where things are going

[Issue #7](https://github.com/TheIdeaPlace/TheCardPlace/issues/7) is the plan: one repository, then
one set of rules for every platform, then games between people on any of them.
[docs/MIGRATION.md](docs/MIGRATION.md) says what has moved, what is still live somewhere else, and
who deploys what today.
