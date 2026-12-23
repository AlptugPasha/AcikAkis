# Bu klasör chiaki-ng'nin değiştirilmiş bir kopyasıdır / Modified copy

Based on [chiaki-ng](https://github.com/chiaki-ng/chiaki-ng) 1.10.0, GNU AGPL-3.0 with OpenSSL exception (see `COPYING` and
`LICENSES/`). Modified for AçıkAkış on 2026-12-14. Not made or endorsed by the chiaki-ng developers or Sony.

- Applied the CouchSubs patches in `third-party/patches` (registration search port and retry, stream recovery, takion
  statistics and thread shutdown).
- `lib/src/feedback.c`, `lib/src/feedbacksender.c`, `lib/src/takion.c` and their headers: every controller button event is
  sent in its own history packet; the last packet is sent again after 20, 50, 100 and 200 ms.
- Removed on 2026-12-23, because the Windows library does not need them: GUI, CLI, Android, Switch and Steam Deck code,
  tests, documentation, artwork, and the test and manual folders of curl, nanopb, Jerasure and GF-Complete.
