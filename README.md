# Balls4 - Backrooms

Interactive 3D «Balls4 - Backrooms» — infinite procedurally generated liminal space with a physics ball and a horror entity that watches you.

![.NET 10](https://img.shields.io/badge/.NET-10.0-blue)
![OpenTK 4.9](https://img.shields.io/badge/OpenTK-4.9.4-green)
![OpenGL 4.6](https://img.shields.io/badge/OpenGL-4.6-yellow)
![OpenAL](https://img.shields.io/badge/OpenAL-Procedural-orange)

## What is this?

You're in the Backrooms — endless yellow rooms and corridors with flickering fluorescent lights. You control a ball. Something is watching you. Don't look away.

## Features

- **Infinite procedural level** — rooms and corridors generate as you move, never ends
- **Realistic ball physics** — gravity, bouncing, friction, kick with spacebar
- **Dynamic lighting** — up to 15 lights adapt to your position, lamps flicker
- **Shadows** — the ball casts shadows from every light source
- **The Watcher** — a dark figure with glowing red eyes. It appears when you least expect it. Look at it to slow it down. Look away and it charges.
- **Jumpscare** — if it reaches you, game over. Literally — the app exits.
- **Procedural audio** — all sounds are synthesized in real-time. Ball impacts, rolling, entity heartbeat, footsteps, ambient drone, dripping, distant doors — zero audio files.
- **Post-processing** — vignette, film grain, chromatic aberration, barrel distortion, VHS tracking

## Controls

| Key | Action |
|-----|--------|
| Mouse | Look around |
| Scroll | Zoom in / out |
| WASD | Push the ball |
| Space | Kick the ball |
| F11 | Toggle fullscreen |

> Click the window to capture the mouse. Alt-tab to release.

## Install & Run

Requires [.NET 10.0 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) (Windows).

```bash
git clone https://github.com/Dylariz/Balls4.git
cd Balls4
dotnet run --project Balls4.Backrooms
```

### Single-file build

```bash
dotnet publish Balls4.Backrooms -c Release
```

## Tech

- C# / .NET 10 + WinForms
- OpenGL 4.6 Core profile via OpenTK 4.9.4
- OpenAL via OpenTK.Audio.OpenAL 4.9.4
- GLSL shaders (per-pixel lighting, analytical shadows, normal mapping, post-processing)
- Procedural audio (PCM synthesis → OpenAL buffers, no audio files)
- All level textures are procedural — no external image files for walls/floor/ceiling

## License

Copyright © 2026 Dylariz. All rights reserved.

This software may not be used for commercial purposes without explicit written permission and payment to the author. Non-commercial and educational use is permitted.
