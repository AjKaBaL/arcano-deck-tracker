# Arcano Deck Tracker

*[Leia em português](README.pt-BR.md)*

A native Windows deck tracker for Hearthstone (.NET 10 + WPF). It draws an overlay on top of the game, counts your damage for the turn, suggests plays and keeps match history. Battlegrounds and Mercenaries are not tracked.

![Overlay](docs/overlay.png)

## Features

### In-game overlay
- **Your deck** (right): the cards left in your deck, with the chance to draw each one.
- **Opponent** (left): the cards they played, their hand and deck counts, and their active Secrets.
- **Hand badges**: a badge on the tip of each card in the opponent's hand. It shows the turn the card was drawn, The Coin, cards you already know, cards created by effects, and cards they mulliganed. The badges follow the hand as it fills up and empties.
- The panels are transparent to clicks and hide when the game isn't in front.
- Each panel has its own size setting.
- **Adjust mode** (`Ctrl+Shift+E`): drag the panels and the hand badges wherever you like.
- **`Ctrl+Shift+A`** shows or hides the overlay from anywhere.

### Assistant
- **Damage prediction**: the damage you can deal to the enemy hero this turn, split into board and hand. It shows **LETHAL** with the order of plays to get there. It accounts for:
  - Taunt, including Divine Shield, Reborn, Elusive and Immune taunts;
  - Windfury, extra attacks, Rush and Charge;
  - Spell Damage, weapons, the hero power, mana and The Coin;
  - Frozen minions, and cards that are locked in your hand.
- **Opponent threat**: how much damage their board can hit you for on their turn.
- **Play tips**: good trades, the set of cards that uses your mana best, mulligan advice and when to use the hero power. A card locked until you play another one is planned for after that card.
- **Secret elimination**: when you play a minion, cast a spell, attack or use your hero power and a hidden Secret doesn't go off, the Secrets of that kind are ruled out.
- **Opponent deck prediction**: the cards they have shown are matched against opponent decks from your earlier games. If one matches, the overlay lists the cards still to come.

### App
- Decks are imported automatically from the game. You can also paste deck codes, and see the mana curve and the dust cost.
- **Per-deck statistics**: a pie chart of the classes you faced, a win-rate ring, a win-rate bar against each class, and your last 10 games. From each of those games you can **copy the opponent's deck** (the cards they showed) as a deck code.
- **Card data follows the game's patches** through [HearthstoneJSON](https://hearthstonejson.com). New cards, buffs, nerfs and text changes appear under *News* without a new release. It also notices when the original Hearthstone Deck Tracker updates.
- Runs in the system tray, and can start with Windows.

| Deck statistics | Settings |
| --- | --- |
| ![Deck statistics](docs/page-decks-stats.png) | ![Settings](docs/page-settings.png) |

It only reads the log files that Hearthstone writes (`Power.log`, `Decks.log`), and turns them on in `%LOCALAPPDATA%\Blizzard\Hearthstone\log.config` if needed. It never touches the game's memory or files.

## Install

Download `Arcano-win-x64.zip` from the latest release, unzip it anywhere and run `Arcano.exe`. It is self-contained, so nothing else needs to be installed. Your data lives in `%LOCALAPPDATA%\Arcano`.

## Build

```powershell
dotnet test tests/Arcano.Tests
dotnet publish src/Arcano.App -c Release -r win-x64 --self-contained true -o publish
```

| Path | What's there |
| --- | --- |
| `src/Arcano.Core` | Log parsing, game state, card data and updates, decks, stats, damage calculator, advisor, Secret and deck prediction (no UI) |
| `src/Arcano.App` | WPF app: main window, overlay, tray |
| `tests/Arcano.Tests` | Unit tests. The real-game tests use your own logs copied into `tests/Arcano.Tests/Fixtures`, which git ignores. |

`Arcano.exe --screenshots <dir> --demo-log <Power.log> --demo-decks <Decks.log> --demo-turn 10` renders every screen and the overlay to PNG files off screen. Set `ARCANO_TEST_HIDDEN=1` to keep test windows off screen and out of the taskbar, and `ARCANO_DATA_DIR` to use a separate data folder.

## Adapting it

- **Overlay positions** are measured on a 1080p game and scale with the window's height. The constants for the opponent's hand are at the top of `Overlay/OverlayWindow.xaml.cs`.
- **Damage rules** live in `Analysis/CardEffects.cs` (which card text means what) and `Analysis/DamageCalculator.cs`. Card effects are read from the English card text, which keeps the same wording across patches.
- **Secret triggers** are read the same way in `Game/SecretTracker.cs`. A Secret with a condition the log can't check is never ruled out.
- Keep reading **only the game's own logs**: that is what keeps a tracker within the game's rules.

## License

[MIT](LICENSE) © AjKaBaL. The license covers this code only; card data and art come from HearthstoneJSON at runtime.

## Credits

A personal project by AjKaBaL, shared to help anyone who had a similar idea. Card data and art come from HearthstoneJSON. Hearthstone is a trademark of Blizzard Entertainment.
