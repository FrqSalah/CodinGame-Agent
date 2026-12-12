# Mad Pod Racing pipeline — design and state

> **Status**: in production on the VPS · **Last updated**: 2026-12-08
> This document describes what is built. It takes precedence over every other file in `.Agent/`.

## 1. What the pipeline does

An autonomous loop that improves a CodinGame bot, for a single game: Mad Pod Racing.

```
 LOSS ANALYSIS           ── why the champion loses its real games (LOSSES.md)
     │
 THINKER (Antigravity)   ── note: one idea, the cause it targets, what to change, why;
     │                      an unusable note is asked again once
     │
 CODER   (Antigravity)   ── applies the note to the C++ bot
     │
 BUILD (g++, C++20)      ── up to 2 returns to the coder on compile errors
     │
 LAB                     ── quick games vs the champion; a fault or a clear deficit goes back
     │                      to the coder, up to 2 times
 LOCAL DUEL              ── candidate vs champion with the robostac engine, until the SPRT verdict;
     │                      a candidate that leads at 600 games gets a second round, lower bar
     │
 BENCH                   ── candidate and champion vs the 3 former champions with the best real
     │                      scores, same games; rejected on a clear deficit (sign test)
     │
 CONFIRMATION            ── CodinGame test games vs 8 real players ranked above us, same maps
     │                      as the champion; rejected on a fault or a clear deficit (sign test)
 VERDICT                 ── GARDE (new champion, submitted) or JETE / FAUTE / NON_COMPILE / ECHEC_AGENT / NOTE_REFUSEE
     │
 JOURNAL (matches.db)    ──► read by the thinker at the next trial
     │
 FRESH LOOK (Antigravity) ── after 6 trials without promotion: a new direction
     │
 RANKING LOOP            ── hourly ranking; a champion that scores clearly lower than the
                            previous one on the real leaderboard is withdrawn and the previous
                            one is resubmitted
```

Principles: KISS, DRY, and **an AI never decides whether a bot is better**: a calculation (SPRT,
real games, real score) decides; the AI proposes.

## 2. Decisions

| Decision | Origin |
| :--- | :--- |
| One pipeline, one game (Mad Pod Racing), duplication later | User |
| Final goal: top 5 of the leaderboard | User |
| **Existing** local engine, not written by us: robostac/coders-strike-back-referee (MIT, checked by its author on 500 real games) | User |
| Agents: **Antigravity CLI**, with the user's subscription | User |
| Tool and model of each role in `pipeline.json`, read again at every trial, no rebuild | User |
| Automatic deployment to the VPS on every push to `main` validated by the CI | User |
| Monitoring with the Aspire dashboard; remote access through Tailscale only | User |
| Bot in C++ (4 of the top 5 players) | Proposed, accepted |
| Separate thinker and coder | User |
| Strongest model of each role first, automatic fallback remembered on disk | User, 2026-11-13 |
| Every new champion is submitted without waiting for the user | User, 2026-11-11 |
| Confirmation against real players instead of the saturated local bench | User, 2026-11-16 |
| Coder's lab and rollback on the real leaderboard | User, 2026-11-17 |
| Rollback to the best champion of the last 3 days; bench of the best former champions | User, 2026-11-25 |
| Everything pushed to the (public) repository is in English | User, 2026-11-16 |
| OpenRouter as the backup of Antigravity, after its models in each chain | User, 2026-12-05 |
| A provider error is asked again once; backups chosen by strength, free or not (Muse Ember 1.1 before DeepSeek) | User, 2026-12-08 |

## 3. Leagues

The robostac engine only simulates the full game with **two pods per player** (Gold and
Legend). The farm pauses itself in any other league. The account left Silver on 2026-11-11
thanks to `pipelines/mad-pod-racing/silver/Bot.cpp`, reached Legend the same day, and is around
110th of about 236,000 players on 2026-11-17.

## 4. Code

| Part | File | Role |
| :--- | :--- | :--- |
| Configuration | `Core/Config/PipelineConfig.cs` | Seed + live file merged; typos rejected, faulty field named; a value never changed by hand follows the seed |
| Journal | `Core/Data/Journal.cs` | SQLite: bot sources, trials, local and API games, champions (with submission and real score), fresh-look directions, hourly ranking |
| API client | `Core/CodinGameApi/CodinGameClient.cs` | Only access to CodinGame. Token read at every call, never logged. One test game at a time, limits read from the responses |
| Engine | `Core/Arena/RefereeGame.cs` | Relay to an existing engine with the `cg-brutaltester` protocol; enforces time limits |
| Bots | `Core/Arena/BotBuilder.cs`, `BotProcess.cs` | Build cached by source hash; process driven line by line, as the `bot` user |
| Duel | `Core/Arena/Duel.cs` | Seeds 1..N, each played from both seats, in parallel, until the verdict; resumed from its journaled games after a restart |
| Judge | `Core/Judging/Sprt.cs` | Wald's sequential test (H0: 0 Elo, H1: `elo1`) |
| Confirmation | `Core/Pipeline/Confirmation.cs` | Fixed rule picking real opponents above us; game-by-game comparison with the champion |
| Ranking loop | `Core/Pipeline/RankingCheck.cs` | Fixed rule withdrawing a champion that scores clearly lower than the previous one |
| Loss analysis | `Core/Analysis/RaceAnalysis.cs`, `LossReport.cs` | Turns of a real game replayed on the engine, or of a local game from the relay; collisions, pace, cause of a loss; LOSSES.md |
| Agents | `Core/Agents/AgentRunner.cs`, `FallbackAgentRunner.cs` | `agy -p`; JSON status read (the exit code proves nothing); duration bounded by us; separate `agent` user; model chain with fallback |
| OpenRouter | `Core/Agents/OpenRouterRunner.cs`, `AgentRouter.cs` | Models `openrouter:<id>[@effort]`: one API call made by the farm, documents in the prompt, the file comes back in the answer; only a file already in the folder is written; key read by the farm only |
| Trial | `Core/Pipeline/Trial.cs` | Chains the steps of §1 |
| Farm | `Core/Pipeline/Farm.cs` | Continuous loop, automatic pauses (login, quota, league, configuration), hourly ranking and rollback |
| Status page | `Core/Report/StatusPage.cs` | Script-free HTML: ranking over time, champion and real scores, trials, agents |
| Commands | `Cli/Program.cs` | `servir`, `essai`, `verifier`, `bilan`, `duel <a> <b> [n]`, `rejuger <trial>`, `juger <source> <idea> [note]`, `banc`, `page <file>` |
| Local launcher | `AppHost/` | Aspire: farm + dashboard on the development machine |

Adding a game: a folder in `pipelines/` with its configuration, prompts, starting bot and the
command of its `cg-brutaltester`-compatible engine. No code to write.

## 5. Pipeline folder

Seed (in the repository, shipped in the image): `pipelines/mad-pod-racing/`:
`pipeline.json`, `consignes.md` (user guidance), `moteur.md` (engine notes), `strategie.md`
(strategy sheet), `prompts/*.md`, `bot/Bot.cpp`, `silver/Bot.cpp`. Agent-facing texts are in
English.

Live data (on the VPS, under the data folder `pipelines/mad-pod-racing/`): `pipeline.json` and
`consignes.md` editable while running, `champion.cpp`, `regles.md` (official statement, in the
account's language), `orientation.md`, `matches.db`, `essais/NNNN/`, `cache/`. A
`prompts/<role>.md` file placed there replaces the shipped template. `pipeline.defauts.json`
holds the seed last applied: a live value still equal to it follows a new default; a value
changed by hand is kept. Without that file (first start), every live value counts as set by hand.

## 6. The coder's lab (2026-11-17)

The agents used to write blind: one pass, then the judge. Now, after each build, the farm plays
`laboratoire.parties` (40) quick games against the champion (same engine and limits, never
extended, not journaled). If the candidate faults or wins less than
`laboratoire.seuil_revision` (45%), the result goes back to the coder as `LAB.md`, which may
fix a bug in its implementation or keep its version unchanged; at most
`laboratoire.revisions_max` (2) times. A revision that does not compile is ignored. Only the
judge decides afterwards. The agent still runs no command: the farm plays the games, as the
`bot` user.

## 7. The ranking loop (2026-11-17, best recent champion since 2026-11-25)

Every `api.releve_classement_minutes` (60), the farm records the rank and score of the current
submission. When a submission is fully ranked (100%), its score is stored with the champion
that produced it. At every full reading, the current champion's real score is compared with the
best standing champion among the previous one and those promoted in the `api.retour_jours` (3)
days before it. If it is lower by more than `api.retour_si_baisse` (1.0 point), it is marked
withdrawn, that best champion becomes champion again and is resubmitted. The agents see the
real scores and the withdrawals in their history. Only the current champion can be withdrawn,
and a bot withdrawn once is never restored, so two former champions cannot take turns while the
whole leaderboard drifts. Scores older than the window are left out for the same reason;
`retour_jours` 0 compares with the previous champion only, `retour_si_baisse` 0 disables the rule.

## 8. Loss analysis (2026-11-19)

A CodinGame game log (`format=json`) holds the map (`map=` in the game options) and every line
both players wrote (`stdout`), not the pods. The farm replays it on the local engine, started on
that map (robostac's `###Validate`, 3 laps as on CodinGame), with two players that write the
recorded lines again: the engine relay then gives the 4 pods of every turn, for any bot. Locally,
the engine relay of the game gives the same. The engine sends angles from -180 to 180; they are
read as CodinGame's 0 to 359.

Checked on 2026-11-20: a real test game whose bot wrote its pods to standard error, replayed:
1,187 pod states out of 1,188 identical (the last one: angle 360 against 0), same measures. On
the 20 latest ranked games, 19 replayed to their last turn with a final gap consistent with the
result; one stopped 2 turns early (our pods 100 turns without a checkpoint: the engine counts that
limit slightly differently).

- Collision: a pod whose next state is more than `analyse.seuil_choc` (25) away from its
  no-collision prediction (rotation at most 18°, thrust, rounding, `× 0.85` truncated). Checked on
  a real game: 1,040 pod-turns within 10, 144 beyond 40, none between. It is paired with the
  nearest pod that also deviated, or else the nearest pod (a shielded pod barely moves).
- Runner: the team's pod that passed more checkpoints. Pace: its turns per checkpoint on stretches
  where it hit nothing.
- Cause of a lost game, first rule that applies: fault; blocking (our runner hit at least
  `ecart_chocs` (3) times more than theirs); speed (pace at least `ecart_cadence` (0.5) worse);
  finish (lost by at most `arrivee_serree` (1) checkpoint); other.
- Sources, all in the `analyses` table: every local duel game, every confirmation game, and up to
  `parties_classees_par_releve` (30) new ranked games of the champion per hourly ranking.
- The thinker and the fresh look get LOSSES.md (real games of the champion only). The thinker
  writes `TARGET:` (stored as `essais.cause_visee`); each trial stores its duel's measures,
  candidate against champion (`essais.mesures`), shown in HISTORY.md and in LAB.md. The status
  page shows the causes and the real games measured in the last 24 hours (zero shows in red).
- Until 2026-11-20 the bot wrote its pods to standard error (a "trace line"), read in the game
  logs; the current champion had none, so its real games stayed unmeasured. The replay made the
  line useless: it was removed from the coder's rules, the lab and the starting bot.

## 9. Deployment

- **CI** (`.github/workflows/ci.yml`): builds the image, which compiles and runs the tests, real
  engine games included. If everything passes, moves the `deploy` branch.
- **VPS**: a systemd timer (`codingame-farm-update.timer`) checks `deploy` every 2 minutes and
  rebuilds when it moved. No secret is stored on GitHub. The trial a restart interrupts goes on
  at the next start, under its number: if its candidate is written and the champion has not
  changed, it is judged again from its journaled duel games (in its second round if it was in
  it), without the thinker, the coder or the lab. A trial stopped earlier is closed
  `INTERROMPU`. Pushes are still grouped: each one costs the games in flight.
- **Containers** (`deploy/docker-compose.yml`): `farm`, `dashboard` (Aspire 13.6) and `vps`, an
  official OpenTelemetry collector sending the machine's state (CPU, load, memory, disks) every
  30 seconds.
- **Secrets**: CodinGame token read-only, owned by root, unreadable by the `agent` and `bot`
  users (checked); Antigravity login in the `agent` user's keyring, mounted from the VPS.
  Nothing in the image, nothing in the repository.
- **Remote access**: the status page (port 18890) and the dashboard (18888) only listen on the
  VPS. They are published on the user's private Tailscale network with `tailscale serve`
  (ports 8443 and 10000). Nothing is open on the Internet for the farm.

## 10. Operations

```
# Without Tailscale: SSH tunnel, then http://localhost:18890 (page) and http://localhost:18888 (dashboard)
ssh -L 18890:127.0.0.1:18890 -L 18888:127.0.0.1:18888 <vps>

# Antigravity login, once
ssh -t <vps> 'cd /opt/codingame-farm/repo && docker compose -f deploy/docker-compose.yml exec -it farm login-antigravity'

# State, summary
ssh <vps> 'cd /opt/codingame-farm/repo && docker compose -f deploy/docker-compose.yml exec farm dotnet /app/farm.dll verifier'
ssh <vps> 'cd /opt/codingame-farm/repo && docker compose -f deploy/docker-compose.yml exec farm dotnet /app/farm.dll bilan'
```

## 11. History

- **2026-11-11**: first real run, 27 trials, Silver to Gold, then Legend. Fixed: silent empty
  answers (a denied file read; now an explicit error), the 400-word thinker note, `bilan`
  closing the running trial. Token cost per trial reduced (documents inlined, single-write
  coder, bounded rejected-ideas list).
- **2026-11-12**: duels that reach their cap while the candidate leads are extended once
  (`arene.parties_prolongation`); idea extraction fixed.
- **2026-11-13**: model chain with fallback; local bench of outside bots (published Legend bots,
  GPL-3, and inoryy/csb-ai-starter, MIT, pinned, never copied here); bots isolated as the `bot`
  user; thrust 200 and a team-shared BOOST from the official rules (trial 100); `juger` command;
  hand-written full-simulation bot judged and kept (trial 103).
- **2026-11-14**: an unfinished answer retries with the next model; status page and hourly
  ranking; Tailscale access.
- **2026-11-16**: confirmation against real players; local bench emptied (saturated); ranking
  loop survives HTTP timeouts; agent prompts and documents in English.
- **2026-11-17**: coder's lab; ranking loop with rollback; real scores on the page and in the
  agents' history. Fixed: since the real-player confirmation (2026-11-16, 48 test games per
  candidate), the quota check compared that need with the 10-per-minute window and paused the
  farm for about 29 hours. Only windows large enough to hold the need count now, and test games
  wait for an empty short window to refill instead of failing.
- **2026-11-19**: the test game quota is checked when a candidate reaches the confirmation
  (waiting up to 6 hours), no longer before every trial; `farm verifier` shows every window;
  the status page shows the best rank ever held (fully ranked readings only); loss analysis
  (section 8).
- **2026-11-20**: the thinker's note starts at its last `IDEA:` label. Trial 189's thinker sent
  its draft first (the prompt's format quoted, a word count) and the idea was read as "one
  sentence."; the draft is now dropped before the idea, the target and the coder's note.
  Second round of the duel, in place of the extension: since 2026-11-18, candidates at 51 to 53%
  of wins over 600 games were rejected (trials 176, 179, 191) since the bar is 40 Elo (about
  56%). A duel at its cap without a verdict, whose candidate leads by a second test with a
  lower bar (`arene.elo1_prolongation`, 20 Elo, about 53%; `llr_prolongation` 0), goes on with
  that test up to `parties_prolongation` (3,000) games. A 52.7% candidate needs about 2,000
  games on average: with a 2,000 cap, it would be proven only half the time.
  The note is then checked: an idea label whose text is not copied from the prompt, a known
  target, at most `boucle.mots_note_max` words (also the limit the prompt states). A failing
  note is asked again once with its problems; a second failure ends the trial as
  `NOTE_REFUSEE` (no pause, not listed among the ideas tried), counted on the status page. On
  the 17 notes since the target line, only one (454 words) would have been asked again. Real
  games are replayed on the local engine for the loss analysis (section 8): every ranked game of
  any champion is measured, the trace line is gone.
- **2026-11-21**: second round checked on the VPS: trials 191 and 176 rejudged, both rejected
  (100 / 114; then 754 / 762 after a second round from 309 / 291 at 600): near ties, not small
  gains. Three games at once (`arene.parallele` 3): no timeout over 120 champion games, about
  330 games an hour instead of 220. A restart no longer loses the trial in progress: it resumes
  from its journaled duel games. A setting left at its default follows a new default (before,
  each changed default had to be edited by hand on the VPS).
- **2026-11-22**: the real-player confirmation rejects only a fault or a clear deficit (sign test
  on the games only one of the two wins, `api.confirmation_alpha` 0.05), approved by the user.
  Trial 202, better over 2,804 local games (52.4%, second round), had been rejected at 7 / 24
  against 8 / 24 (+3 / -4): a 50% chance result. The old rule ("more losses than the
  champion") rejected about 4 truly better candidates in 10 at that last step. A rejudge
  against the same champion goes on from the trial's duel games instead of replaying them.
  Trial 202, rejudged as trial 209: 13 / 24 against 17 / 24 (+2 / -6, 15% by chance), kept
  and submitted; its real score decides (rollback). A candidate is promoted only over the
  champion it was measured against: trial 208, started before 209 was kept, would otherwise
  have replaced it without facing it.
- **2026-11-23**: 3 of the 17 thinker runs on High since the last deploy were cut at the output
  token limit: instead of its 400-word note, the model wrote about 64,000 characters (a vague idea,
  then its reasoning), and the farm moved those trials to Medium. Antigravity's own retry then
  wrote a proper note, but the run still ended in error. An unfinished answer is now asked once
  more of the same model before the next one.
- **2026-11-25**: a slow slide on the real leaderboard. Champion 225 scored 41.77 (85th); the four
  champions after it each beat the one before locally (53 to 60%) but scored 41.00, 41.32, 41.41,
  then about 40.6 for the fourth. Each was within one point of the previous one, so the rollback
  never fired. It now compares with the best champion of the last 3 days (`api.retour_jours`),
  approved by the user, at every full reading. Their real-player confirmations were +4 / -4,
  +3 / -4, +3 / -4 and +4 / -7: likely candidates that learn to beat our own bot, not the field.
  The fourth finished at 41.16 (94th), within the new rule.
- **2026-11-26**: the bench comes back with our own former champions. Over the nine candidates
  kept on local duels since trial 162 (52 to 60%), real players gave 40 games to the candidates
  against 46 to their champions; the real score rose until champion 225 and then stalled. Candidate
  and champion now also play 40 games against each of the 3 former champions with the best real
  scores (`banc.anciens_champions`), chosen from the journal (their code is never published); the
  candidate is rejected only on a clear deficit (sign test, `banc.alpha`), no longer on one more
  loss. The champion's first bench also tells which cause it is: if it does not beat those former
  champions, candidates were going round in circles and the bench is the fix; if it beats them
  clearly, our bots all play alike, and more games against real players are the next lever.
  The same day, approved by the user: the real-player confirmation goes from 4 games against 6
  players to 8 against 8 (64 games per bot instead of 24). The farm used about 150 of the 600
  test games CodinGame allows a day; a confirmation now costs up to 128 and takes over an hour,
  paced by the 15-minute and 1-hour windows (30 and 80 games).
- **2026-11-27**: all agents move to Gemini 4 Hydrogen, at the user's request: Google's new fast
  model, which Google reports at 57% on Terminal-Bench 4.1 against 18.2% for Gemini 3.8 Flash.
  Thinker and fresh look on XHigh, its new highest level; coder on Medium. Gemini 3.8 Flash stays
  in every fallback chain, and Claude Opus 4.6 right after Hydrogen for the fresh look. Gemini 4
  Carbon, the frontier model, is not offered in the Antigravity CLI on this account. No trial
  had beaten champion 245 since 2026-11-25 (trials 246 to 268).
- **2026-11-28**: first benches of former champions. Champion 245 won 72% against 225, 70%
  against 209 and 50% against 213 locally, though it scored lower than 225 and 213 on the real
  leaderboard: local strength no longer carries over to real players (our bots play alike),
  more than candidates going round in circles. The first two trials with Gemini 4 Hydrogen
  reached the bench: trial 270 (78 / 120 against 77) was kept and scored 41.23 (90th); trial 271
  (90 / 120 against 78) was lost before its confirmation: 128 test games empty the 1-hour window
  (80 games), and a confirmation gave up after 16 minutes of waiting. It now waits up to 61.
- **2026-12-01**: `api.confirmation_alpha` goes from 0.05 to 0.2, approved by the user. Over the 8
  champions confirmed on 64 games per bot (trials 270 to 295), the margin of the confirmation
  follows the change of the real score from one champion to the next (correlation 0.81; 0.48 over
  all 16 confirmed and scored champions, the other 8 on 24 games). The two worst margins, trials
  291 (+7 / -12, 18% by chance) and 295 (+5 / -12, 7%), gave the two largest drops (-0.49 and
  -0.52) and had passed: 0.05 rejects only a much worse bot. 0.2 would have rejected these two of
  the 8; trial 295 had replaced the record champion 294 (42.44, 64th). The cost: up to 1 in 5
  candidates as good as the champion is now rejected at that step. To be reviewed: 8 champions
  are few, the threshold was picked after seeing them, and the score of one same bot moves by
  about 0.5. Weaker than it looked: an hour later champion 295 read 42.30 (70th), so its drop was
  -0.14, not -0.52; the correlation becomes 0.75, and 0.34 without trial 287 (+18 / -6, +1.22),
  which carries most of it. Champions 301 and 317 then passed (+1 and +1 net); none was rejected.
- **2026-12-05**: the farm stood still from 2026-12-04 11:20 UTC: the Antigravity account reached
  its weekly Gemini 4 Hydrogen quota ("Individual quota reached", reset after about 4 days), on
  all four levels, and Antigravity now offers Hydrogen only (Gemini 3.8 Flash, Claude and GPT-OSS
  left its list). First quota stop since the move to Hydrogen; users report weekly allowances
  roughly halved since the 2026-12-01 reset. Approved by the user: OpenRouter becomes the backup.
  Each chain keeps Hydrogen first, then DeepSeek V4.1 Flash (about $0.02 / $0.20 per million input
  / output tokens), then a free model (Nemotron 3 Ultra, 1,000 free requests a day once $10 of
  credit is bought). No agent there: the documents already sent inline to Antigravity go in one
  call, and a trial needs 3 or 4 calls instead of an agent's many turns (about 250,000 tokens a
  trial with Antigravity, for 68 KB of documents to the thinker and 38 KB to the coder). A weaker
  model cannot harm the bot: the duel, the bench and the real games judge its ideas. The journal
  now records the model that really answered, fallbacks included. The 128 KiB argument limit moves
  to the Antigravity runner: OpenRouter always gets the full prompt.
- **2026-12-08**: Hydrogen came back on 2026-12-05 at 23:46 UTC, long before the expected reset,
  and ran out again on 2026-12-07 at about 15:40 UTC. The key was added on 12-06; a test trial with
  DeepSeek first (407) wrote its note and a bot that built and played (rejected, 200 / 203).
  DeepSeek then ran trials 422 to 436 alone and trial 435 became champion (43.53, 72nd); 16 trials
  cost $0.63, about $0.04 each. On 12-08 at 16:05 two upstream errors (inside a 200 answer) set
  DeepSeek aside for 5 hours, and the free model took over: trials 437 to 439 lost all 25 lab
  games, often with code that did not build. Approved by the user: a provider error (a 5xx, or an
  error inside a 2xx answer) is asked once more of the same model before it is set aside; the free
  model leaves the chains, so with no model left the farm waits. The log line "backup model
  used" now appears only when the backup model succeeded. The same day, at the user's request,
  the strongest of the 15 free OpenRouter models was looked for. On the Artificial Analysis
  Intelligence Index: Gemini 4 Hydrogen XHigh 54, Meta Muse Ember 1.1 (Max) 41, DeepSeek V4.1
  Flash (Max) 32, Nemotron 3.5 Super VL 14, Nemotron 3 Ultra 12, Gemma 4 and the rest 6 or less.
  Muse Ember 1.1, free on OpenRouter since 2026-12-08 (served by Meta and Google, 1M context, about
  3 times faster than DeepSeek per task), goes between Hydrogen and DeepSeek in the three chains,
  at Max effort for the thinker and the fresh look. Being free, it may stop at any time: the chain
  then moves on to DeepSeek. As with any free model, its providers may keep the prompts.

## 12. Still unverified

- The size of the Antigravity quota: Google does not publish it. Measured: about 7.5 million
  tokens from 2026-12-01 11:00 UTC (7 days before the announced reset) to the stop on 12-04;
  about 8.7 million in the four days before, without a stop.
- How DeepSeek V4.1 Flash compares with Hydrogen: 1 champion in 16 trials (435), against 2 in the
  24 Hydrogen trials since 2026-12-05 (401, 417); too few to tell.
- Whether Muse Ember 1.1 writes notes and bots the judge keeps, and whether its Max effort is
  accepted through OpenRouter.
- How often the lab really changes a candidate, and whether rollbacks happen (first real runs
  pending).
- The cause thresholds of the loss analysis: initial values, to be set from the first real
  numbers (they are in `pipeline.json`, no rebuild needed).

## 13. Standing rules kept from the first design

The first design documents (a larger, multi-game design set aside on 2026-11-10) were removed on
2026-12-08; git history keeps them. These parts of them still apply.

- **CodinGame token.** Obtained by the OAuth device flow (the user approves in a browser; no
  account is ever created through the API). Kept in a file outside the repository, read at each
  call, never printed, pasted or committed. A `401` means the token is gone or invalid: redo the
  flow, never retry with the same token; a `403 insufficient-scope` asks for a new token with the
  scope in the `hint`. In a container the token is a read-only mounted file, never an environment
  variable (readable in `docker inspect`, crash dumps and telemetry), never in an image layer,
  never shown by a published dashboard. `.gitignore` and the git hooks cover a file or a literal
  value; they do not cover an image, an environment variable or a published port.
- **Conduct.** Never play arcade games (classic puzzles, Clash of Code, Coding Escape: the API
  answers `403 arcade-game`), and never write a solution for the user to paste. Act only for the
  user who approved the token, on the games they asked for; never change their IDE code,
  nickname, squad or teams unless asked. Respect the API limits and `Retry-After`.
- **Bot code.** A submission is one code string, so the bot is one file. The languages of a game
  are read from the API. Game logs are text only; only our bot's `stderr` is visible, and only in
  test games.
- **Game conventions.** A bot that times out, crashes or plays an invalid action is eliminated:
  holding the time limit matters more than playing better. The first turn usually has a longer
  limit. Each turn: read all the input, write exactly the expected lines, flush `stdout`. When the
  statement disagrees, the statement wins.
- **Antigravity CLI.** It exits with `0` when it refuses an action: read the JSON `status` and
  check what was produced. `--print-timeout` defaults to no limit: pass one, and keep the farm's
  own wall-clock kill as the authority. `permissions.allow` is only partly honoured headless:
  the real boundary is the file system, a work folder holding only what the agent may touch.
- **References.** The CodinGame agent skill and its online docs
  (`https://www.codingame.com/api/v1/docs/skill`, `.../docs/api`, `.../docs/leagues`,
  `.../docs/stub-generator`). Every API error is an RFC 9457 problem with a `hint`: read the hint
  before retrying.
