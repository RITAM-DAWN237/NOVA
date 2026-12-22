<div align="center">

<img src="docs/images/banner.jpg" alt="NOVA — Personal AI Assistant for Windows" width="100%" />

**A personal AI assistant for Windows 10 and 11 that you talk to or type to**

![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)
![Licence: MIT](https://img.shields.io/badge/licence-MIT-blue)

</div>

NOVA plans your day, remembers what you tell it, explains things visually with sources and pictures, finds and opens files and apps, controls windows and media, and renders a live Direct3D/HLSL glass cockpit over your desktop.

## Features

- **Talk or type** in English, Hindi, or Hinglish. Responds to **"Nova"** when wake word is enabled, or via global hotkeys.
- **Glass cockpit HUD** (`NovaSpatial.exe`) with live CPU/RAM/GPU/network meters, 3D core load graph, drive storage bars, timeline, and a raymarched iris core.
- **Deep Focus mode**: switches the core to NOVA's original golden 12-point geometric lattice pattern when thinking deeply or on command (`"deep focus on"` / `"deep focus off"`).
- **Daily planning & memory**: local SQLite store inside `data/`, task deadlines, reminders, and briefings.
- **Research & visual explanations**: structured research cards and interactive visual guides.
- **Desktop control with safety**: UI Automation first, permission prompts before destructive actions, append-only tamper-evident action log, and an emergency stop.
- **Flexible AI backends**: Google Gemini (also enables Gemini Live voice), OpenAI, Anthropic Claude, OpenRouter, Groq, any OpenAI-compatible server (Ollama / LM Studio), or offline local models.

## Shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl+Alt+V` | Talk (press again to stop) |
| `Ctrl+Alt+Space` | Type (`Ctrl+Alt+I` if Space is taken) |
| `Ctrl+Alt+H` | Open or close the cockpit |
| `Ctrl+Alt+X` | Dismiss everything and stop speaking |
| `Ctrl+Alt+Y` / `N` | Approve or decline a permission prompt |
| `Ctrl+Alt+End` | Emergency stop (type `resume` to continue) |

## Quick Start

1. Double-click **`Start NOVA.cmd`** (or run `dist\v2\NovaSpatial.exe`).
2. On first launch, **Settings → AI** opens. Paste a key (for example a free Gemini key from https://aistudio.google.com/apikey) and press Enter. Keys are encrypted with Windows DPAPI for your account only.
3. Optional: open **Settings → Offline** to download local speech recognition, offline voice (Kokoro), and a local LLM for your NVIDIA GPU.

## Programs

| Binary | Role |
|---|---|
| `dist\v2\NovaSpatial.exe` | Glass cockpit HUD, iris renderer, typing bar, hotkeys, sounds |
| `dist\app\NovaCore.exe` | Background core service (AI, memory, planner, voice, guardian, tools) |
| `dist\app\NovaSettings.exe` | WPF settings window |
| `dist\app\nova-cli.exe` | Command-line control & MCP server |
| `dist\app\Nova.exe` | Classic minimal top-line Aperture shell |

## Licence & Attribution

This software is licensed under the MIT licence (see `LICENSE`), adapted from [techgptoffical/ITACHI](https://github.com/techgptoffical/ITACHI) with full rebranding to **NOVA** and removal of all copyrighted character names and eye artwork. See `NOTICE.md` and `docs/THIRD_PARTY_LICENSES.md`.
