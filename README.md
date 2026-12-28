<h1 align="center">FireNet Lite</h1>

<p align="center">
  <img src="https://raw.githubusercontent.com/WickedModding/FireNet-Lite/main/FireNet-Logo.png" alt="FireNet Lite Logo" width="180" />
</p>

<p align="center">
  <b>FireNet Lite</b> — an ULTRAKILL LAN multiplayer mod for playing with friends (up to 8 players).
</p>

<p align="center">
  <img src="https://raw.githubusercontent.com/WickedModding/FireNet-Lite/main/FireNet%20Poster.png" width="750" />
</p>

---

## Features

- **Up to 8 players** over LAN or virtual LAN (Radmin VPN, ZeroTier, Hamachi, Tailscale)
- **Full Co-op Campaign** — Prologue through Fraud, Encore levels, Prime Sanctums (`P-1`, `P-2`), Secret levels (`0-S` – `7-S`), Cyber Grind, and Sandbox
- **AngryLevelLoader Support** — play custom levels together with automatic level & script download for clients
- **PvP & Teammate Interactions** — optional Friendly Fire with damage scaling, Whiplash teammates, shared coins, and co-op end-screen stats
- **V1 Customization** — skin presets, custom body & wing colors, custom lobby avatars, and live 3D preview
- **Built-in Chat & Voice Chat** — in-game chat (including Cyrillic support and Linux/Proton fix) + Push-to-Talk / Toggle-to-Talk voice chat
- **Draggable UI** — move panels freely and reset layout anytime

---

## Controls

| Key | Action |
| --- | --- |
| `F1` | Lobby / Host / Join / Match Config |
| `F2` | Players List & V1 Skin Preview |
| `F3` | Mod Settings & Controls |
| `T` | Open Chat |
| `Tab` | Scoreboard |

---

## Installation

1. Install **BepInEx 5** (or use **r2modman** / **Thunderstore Mod Manager**).
2. Download the latest release of **FireNet Lite**.
3. Extract `FireNet.dll` into `ULTRAKILL/BepInEx/plugins/FireNet/`.
4. Launch the game.

---

## How to Play

1. Press **`F1`** to open the lobby menu.
2. **Host:** click **CREATE A LOBBY** and share your IP:Port (click **COPY IP**), or let friends find you in **BROWSE LAN LOBBIES**.
3. **Join:** enter the host's `IP:Port` and click **JOIN** (or pick the room from **BROWSE LAN LOBBIES**).
4. Pick any level and play!

> **Tip:** To play over the internet without port forwarding, use **Radmin VPN**, **ZeroTier**, **Tailscale**, or **Hamachi** with your friends.

---

## Chat Commands

- `/help` — show available commands
- `/tp <player>` — teleport to a player
- `/level <name>` — change level (e.g. `/level 1-4`, `/level p-2`, `/level sandbox`, `/level cg`) *(Host)*
- `/restart` — restart the current level *(Host)*
- `/tphere <player|all>` — teleport player(s) to you *(Host)*
- `/heal <player|all>` / `/revive <player|all>` — heal or revive players *(Host)*
- `/cheats` / `/god` / `/noclip` / `/nocd` / `/arm` — toggle cheats *(Host)*
- `/killall` — kill all enemies *(Host)*
- `/kick <player>` — kick a player from the lobby *(Host)*
