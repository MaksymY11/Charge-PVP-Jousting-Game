# Charge! ⚔️

A real-time multiplayer 3D jousting game built in Unity 6 using Netcode for GameObjects.

Two players face off in a classic jousting match — charge down the list, aim your lance, and knock your opponent off their horse. First to win 3 rounds takes the match.

---

## Gameplay

- **PvP** — two players compete against each other over a local network
- Players spawn on opposite ends of the jousting list, separated by a barrier
- Hold **W** to charge your horse forward
- Move the **mouse** to aim your lance up, down, left, and right
- Hit your opponent with your lance tip to knock them off and score a point
- If both players miss and ride out of bounds, the round resets with no point awarded
- First player to win **3 rounds** wins the match

---

## Multiplayer

This game uses **Unity Netcode for GameObjects** for networking and **Unity Lobby** for matchmaking.

- One player hosts a session with a custom name and their local IP address
- The other player joins by entering the same session name and host IP
- No hard-coded IP addresses — session names are resolved via Unity Lobby service
- Designed for **local network (same WiFi)** play

### Networked Features

- Player position and movement synced via `NetworkTransform`
- Player state (knocked off, facing direction) synced via `NetworkVariable`
- Lance aiming angles synced in real-time via `NetworkVariable<Vector2>`
- Score and round state synced via `NetworkVariable`
- Hit detection handled authoritatively on the server via `ServerRpc`
- Knock-off physics and UI updates broadcast to all clients via `ClientRpc`

---

## Controls

| Action         | Input |
| -------------- | ----- |
| Charge forward | `W`   |
| Aim lance      | Mouse |

---

## How to Run

### From Source (Unity Editor)

1. Clone the repository
2. Open the project in **Unity 6 (6000.0.41f1)**
3. Install required packages via **Window → Package Manager**:
   - Netcode for GameObjects
   - Unity Transport
   - Multiplayer Play Mode
   - Multiplayer Services SDK
4. Link the project to a Unity Services Organization via **Edit → Project Settings → Services**
5. Open `Assets/Scenes/JoustingScene`
6. Press **Play**

### From Build

1. Download the latest build from [https://github.com/MaksymY11/Charge-PVP-Jousting-Game/releases/tag/v1.0]
2. **Host:** Run the executable, enter your local IP and a session name, click **Host Game**
3. **Client:** Run the executable on another machine on the same WiFi, enter the host's IP and session name, click **Join Game**

#### Mac Note

If you get a security warning on Mac, run the following in Terminal:

```
chmod -R 755 /path/to/ChargeBuildMac.app
xattr -cr /path/to/ChargeBuildMac.app
```

Then right-click the app → **Open** → **Open**.

---

## Project Structure

```
Assets/
├── Scripts/
│   ├── PlayerJouster.cs         # Player movement, lance aiming, hit detection, FPS camera
│   ├── JoustingGameManager.cs   # Round management, scoring, player spawning
│   └── JoustingNetworkManager.cs # Lobby, session matchmaking, host/join logic
├── Prefabs/
│   └── Jouster.prefab           # Horse + rider + lance with all network components
├── Scenes/
│   └── JoustingScene.unity
└── Materials/
```

---

## Built With

- [Unity 6](https://unity.com/) (6000.0.41f1)
- [Netcode for GameObjects](https://docs.unity3d.com/Packages/com.unity.netcode.gameobjects@latest)
- [Unity Transport](https://docs.unity3d.com/Packages/com.unity.transport@latest)
- [Unity Lobby](https://docs.unity.com/lobby/en/manual/unity-lobby-service)
- [Multiplayer Play Mode](https://docs.unity3d.com/Packages/com.unity.multiplayer.playmode@latest)

---
