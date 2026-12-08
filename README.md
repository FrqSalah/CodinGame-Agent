# CodinGame Agent — Mad Pod Racing farm

> **Status**: in production · **Last updated**: 2026-12-08

An autonomous loop that keeps improving a bot for the CodinGame multiplayer game
[Mad Pod Racing](https://www.codingame.com/multiplayer/bot-programming/mad-pod-racing).
AI agents propose and write changes, an existing game engine plays the candidate against the
current champion, a statistical test decides, and real CodinGame games confirm before anything
is submitted to the leaderboard.

Core principle: **an AI never decides whether a bot is better.** It proposes; a calculation
(sequential probability ratio test, then real games) decides.

Since the farm started, the account went from Silver (around 89,700th worldwide) to the Legend
league, around 100th out of about 236,000 players (best: 98th, on 2026-11-19).

## Architecture

```mermaid
flowchart TB
    PC["Developer PC<br/>push to main"] --> CI["GitHub CI<br/>Docker image, tests, deploy branch"]
    CI --> TIMER

    subgraph VPS["VPS (4 cores)"]
        subgraph FARM["farm container"]
            LOOP["Trial loop and agents"]
            ENGINE["robostac engine and bots"]
            DB[("Journal matches.db")]
            PAGE["Status page :18890"]
        end
        ASPIRE["Aspire dashboard :18888"]
        OTEL["Host metrics collector"]
        TIMER["Deploy timer<br/>follows the deploy branch"]
        TS["Tailscale serve"]
    end

    LOOP --> CG["CodinGame API<br/>test games, submissions, ranking"]
    LOOP --> AG["Antigravity CLI<br/>Gemini models"]
    LOOP -. "backup" .-> OR["OpenRouter API<br/>Muse Ember, DeepSeek"]
    DEV["Your devices<br/>on the tailnet"] --> TS
    TS --> PAGE
    TS --> ASPIRE
    FARM -. OpenTelemetry .-> ASPIRE
    OTEL -. OpenTelemetry .-> ASPIRE
```

Everything runs in Docker Compose on a single VPS:

| Container | Role |
| :--- | :--- |
| `farm` | The trial loop, the local game engine, the journal, the status page and the hourly ranking record |
| `dashboard` | Standalone .NET Aspire dashboard: logs, traces and `farm.*` metrics |
| `vps` | OpenTelemetry Collector (`hostmetrics`): CPU, load, memory and disks of the machine |

Nothing listens on the Internet. The status page and the dashboard only listen on the VPS and are
published on a private [Tailscale](https://tailscale.com) network with `tailscale serve`, so they
open from the owner's devices only.

## One trial

```mermaid
flowchart LR
    T["Thinker<br/>one idea"] --> C["Coder<br/>rewrites the bot"]
    C --> B["Build<br/>g++, up to 2 fixes"]
    B --> L["Lab<br/>quick games, fix bugs"]
    L --> D["Local duel<br/>SPRT vs champion"]
    D --> N["Bench<br/>best former champions"]
    N --> R["Confirmation<br/>real players on CodinGame"]
    R --> K["New champion<br/>submitted"]
    K --> S["Real score<br/>rollback if worse"]
```

1. **Thinker** (Antigravity, Gemini 4 Hydrogen XHigh): reads the official rules, the engine notes, a
   strategy sheet, the champion's source and the history of past trials, and writes one idea in
   a short note. A note without an idea or a known target, or over the word limit, is asked
   again once with what is wrong; a second refusal ends the trial (`NOTE_REFUSEE`).
2. **Coder** (Antigravity, Gemini 4 Hydrogen Medium): applies the note to the C++ bot, in one pass.
3. **Build**: `g++ -std=c++20`; compile errors go back to the coder up to twice.
4. **Lab**: the farm plays 40 quick games of the candidate against the champion. A fault or a
   win rate below 45 % goes back to the coder as `LAB.md`, so it can fix a bug in its
   implementation before the expensive judge (at most twice). The agent still runs no command:
   the farm plays the games.
5. **Local duel**: candidate against champion with the
   [robostac referee](https://github.com/robostac/coders-strike-back-referee), each map played
   from both seats, in parallel, until Wald's SPRT reaches a verdict (H0: 0 Elo, H1: 40 Elo,
   alpha = beta = 0.05), at most 600 games. A duel that reaches this cap while the candidate
   leads gets a second round with a lower bar (H1: 20 Elo, about 53 % of wins), up to 3,000
   games: near the top, gains are small and need many games to be proven.
6. **Bench**: beating the champion is not enough. Candidate and champion play the same 40 games
   against each of the 3 former champions with the best real scores (`banc.anciens_champions`),
   and the candidate is rejected when it does clearly worse, game by game (sign test,
   `banc.alpha`). Without it, a candidate can pass by exploiting the latest champion only: in
   November, nine candidates kept on local duels did 40 against 46 against real players. The
   champion's games are kept, so each champion plays them once.
7. **Confirmation on CodinGame**: the real engine, compiler and time limits. Candidate and
   champion each play 8 games against 8 real players ranked up to 60 places above us, on the
   exact same maps. The candidate is rejected on a fault, or when it does clearly worse than the
   champion: on the games only one of them wins, a candidate as good would do that badly at most
   20 % of the time (sign test, `api.confirmation_alpha`; 5 % before 2026-12-01). One or two games
   apart prove nothing on 64 games; the real score has the last word (step 9). Opponents are picked by a fixed rule,
   not by an AI. Real players are the only opponents that do not play like our own bots, so the
   farm spends on them up to 128 of the 600 test games CodinGame allows a day (24 before
   2026-11-26), waiting when a shorter window is used up.
8. **Promotion**: the candidate becomes champion and is submitted to the leaderboard, unless the
   champion changed during the trial (a rollback, a rejudge kept meanwhile): beating the former
   one says nothing about the new one, so the candidate is rejected, to be rejudged.
9. **Real score**: once the submission is fully ranked, its score is stored with the champion.
   If it is lower by more than 1 point than the best of the previous champion and of those
   promoted in the 3 days before it, the new champion is withdrawn and that best one is
   resubmitted. Comparing with the best stops a slow slide of champions each a little below the
   one before. A bot withdrawn once is never restored. The agents see real scores and
   withdrawals in their history.

### Loss analysis

The thinker is told why the champion loses, not only how often. A CodinGame game log holds the
map and every line both players wrote, but not the pods. The farm replays the game on the local
engine, which has the same physics: the engine gives back the position and speed of the 4 pods at
every turn, for any bot, without changing it. Locally the engine relay gives the same directly.

- **Collisions** are found without simulating the race: the next state of a pod that hits nothing
  follows from its state and command (rotation, thrust, rounding, friction). A pod far from that
  prediction collided. On real games the gap is clean: within a few units, or hundreds.
- **Measures** per game and per team: collisions suffered by the runner, collisions between the
  team's own pods, the runner's turns per checkpoint on collision-free stretches, the final gap.
- **One cause per lost game**, by a fixed rule in this order: fault, blocking battle lost, slower
  runner, narrow finish, other. Thresholds live in `pipeline.json` (`analyse`).
- The thinker and the fresh look get `LOSSES.md` (causes, averages of won and lost games, the
  clearest example of each cause). The thinker names the cause it targets; the history shows, for
  each trial, the duel's measures candidate against champion; the lab tells the coder the same.
- The farm replays up to 30 new ranked games of the champion every hour; the status page shows
  the causes of its real losses and how many real games were measured in the last 24 hours.

A trial ends early on an agent failure, a build failure, a fault (crash, timeout or invalid move)
or a rejection. After 6 trials without a new champion, a **fresh look** agent (Gemini 4 Hydrogen
XHigh) reviews the whole history and writes a new direction for the thinker. When Antigravity's
quota is used up, each role falls back through OpenRouter to Meta's Muse Ember 1.1 (free), then to
DeepSeek V4.1 Flash (about $0.04 a trial). The backups are chosen by strength, not price: a free
model too weak to write a working bot is left out, and when no model of a chain is available the
farm waits rather than run one.

### Models and fallback

Each role uses the strongest model of its chain first (`modele`, then `secours`). A model that
hits its quota or becomes unavailable is set aside for `agents.blocage_minutes`, recorded on disk
so it survives restarts, and the call moves to the next model. An unfinished answer (cut at the
output token limit or stopped by the time limit) is asked once more of the same model, then of the
next one, without blocking the first one. A provider error (an OpenRouter server error, or an error
inside its answer) is asked once more of the same model before the model is set aside.
Antigravity's exit code proves nothing: the farm reads its JSON status and checks what was
actually produced. The journal records the model that really answered.

A model written `openrouter:<id>` (or `openrouter:<id>@<effort>` for the reasoning effort) is
called through the [OpenRouter](https://openrouter.ai) API instead of Antigravity. There is no
agent then: the farm sends the task and every document in one call, and the model gives back the
whole file it must write; the farm writes only a file already in the work folder. The API key is
read by the farm itself (`/opt/codingame-farm/secrets/openrouter_key`, root only), never by the
agent or bot users. Without a key, or with a refused one, the call fails without setting the
model aside, so a key added later is used at the next trial. Every call is capped at
`agents.*.jetons_max` output tokens, reasoning included.

## Repository layout

```
src/CodinGame.Core/             config, journal, CodinGame API client, engine relay, duel, SPRT,
                                agents, trial, farm loop, status page
src/CodinGame.Cli/              the `farm` command
src/CodinGame.ServiceDefaults/  OpenTelemetry export to the Aspire dashboard
src/CodinGame.AppHost/          local run with the Aspire dashboard
tests/CodinGame.Tests/          unit tests; real games run inside the Docker image
pipelines/mad-pod-racing/       configuration, agent prompts, rules notes, starting bots
deploy/                         Docker Compose, container entrypoint, deploy timer
.Agent/                         design documents (PIPELINE_SPEC.md is the reference)
```

Adding another game means adding a folder under `pipelines/` with its configuration, prompts,
starting bot and a `cg-brutaltester`-compatible engine command. No farm code to write.

## Commands

```
farm servir                       continuous loop (the container's default), status page, ranking record
farm essai [pipeline]             a single trial
farm verifier [pipeline]          prerequisites check (token present, API, engine, Antigravity, models)
farm bilan [pipeline]             journal summary
farm duel <a> <b> [n]             local duel between two bot sources
farm rejuger <trial>              re-judge the candidate of a past trial (same champion: from its duel games)
farm juger <source> <idea> [note] judge a bot written outside the farm, same steps and thresholds
farm banc                         measure the champion against the local bench (former champions, outside bots)
farm page <file.html>             write the status page to a file
```

Development:

```
dotnet build CodinGame.sln
dotnet test --solution CodinGame.sln
dotnet run --project src/CodinGame.AppHost
```

## Configuration

`pipelines/<game>/pipeline.json` is the seed shipped in the image. The live copy under the data
folder on the VPS overrides it, is read again at every trial, and can be edited without
rebuilding. Unknown keys are rejected with the faulty field named. A value never changed by hand
follows the seed: when a new version changes a default, the live value still at the former
default takes the new one (the seed last applied is kept next to the live file,
`pipeline.defauts.json`). Main sections:

| Section | Holds |
| :--- | :--- |
| `agents` | Tool, model, fallback chain, time limit and output cap (OpenRouter) of each role |
| `arene` | Engine command, parallelism, time limits, SPRT parameters |
| `api` | Confirmation (games per opponent, number of real players, rank span, deficit threshold), automatic submission, ranking record interval, rollback threshold and window |
| `laboratoire` | Coder's lab: quick games, revision threshold, maximum revisions |
| `analyse` | Loss analysis: collision threshold, cause thresholds, ranked games read per hour |
| `boucle` | Trials per day, rejections before a fresh look, retries, pauses, the thinker's word limit |
| `contexte` | How much history the agents see |
| `banc` | Local bench: number of former champions, games per opponent, rejection threshold, optional outside bots (none by default: they no longer separated our versions) |

## Data

`matches.db` (SQLite) is the source of truth: every trial with its idea, note, verdict and tokens
per role, every local and CodinGame game, every champion, the source of every bot ever tried,
the fresh-look directions, the hourly ranking and the measures of every analysed game. Results
are never taken from anywhere else.

## Security

- The CodinGame token is never printed, pasted or committed. On the VPS it is a root-owned,
  read-only file that neither the agents nor the bots can read.
- Agents run as a dedicated `agent` user, in a folder holding only what they must read and the
  one file they may write; command execution and URL fetching are denied.
- Every bot, ours or other players', runs as a dedicated `bot` user without access to secrets.
- No secret lives in the image or the repository.
- Code from elsewhere only runs with the owner's explicit approval.

## Deployment

A push to `main` triggers the CI, which builds the Docker image (compiling and running the tests,
real engine games included) and, if everything passes, moves the `deploy` branch. A systemd timer
on the VPS checks that branch every 2 minutes, rebuilds and restarts the farm. The trial a restart
interrupts goes on when the farm starts again: its candidate is judged from the duel games already
journaled, in the round it was in. Only a trial stopped before its candidate was written is lost.
`git reset --hard` is never used, in code or in deployment.

## Third-party software

- Game engine: [robostac/coders-strike-back-referee](https://github.com/robostac/coders-strike-back-referee)
  (MIT), pinned to a commit and built in the image.
- Optional outside bots for the local bench: published Legend bots (GPL-3) and
  [inoryy/csb-ai-starter](https://github.com/inoryy/csb-ai-starter) (MIT), pinned and built in the
  image, never copied into this repository.
- Antigravity CLI for the agents, OpenRouter as their backup, .NET 10, SQLite, .NET Aspire 13.6,
  OpenTelemetry Collector Contrib.

## Roadmap

- More measures for the agents (real win rate by rank band, simulations per turn, judge
  resolution) and automatic alerts.
- Decisions to approve from the status page (judge settings, larger work items).
- A "work item" mode letting a large change mature over several trials before being judged.
- A small population of scored variants instead of a single champion, to accumulate small gains.
