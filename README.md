<div align="center">

<img src="docs/assets/icon.png" alt="HWND-Marimba Icon" width="88" height="88" />

# HWND-Marimba

**Turn your Windows 11 desktop windows into pitch-bending frosted-glass marimba bars and optical laser mirrors.**

**English** &nbsp;·&nbsp; [简体中文](README.zh-CN.md)

<br />

![Windows 11](https://img.shields.io/badge/Platform-Windows%2011-0A84FF?style=flat-square&logo=windows11&logoColor=white)
![.NET 10](https://img.shields.io/badge/.NET-10.0%20Native-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![CI](https://img.shields.io/github/actions/workflow/status/feedseawave/hwnd-marimba/ci.yml?style=flat-square&label=CI)
![Release](https://img.shields.io/github/v/release/feedseawave/hwnd-marimba?style=flat-square&color=E2A857)
![License: MIT](https://img.shields.io/badge/License-MIT-34C759?style=flat-square)

<br />

<img src="docs/assets/demo.gif" alt="HWND-Marimba Demo" width="840" />

</div>

---

A pure native **C# / .NET 10 + Win32** desktop audiovisual physics instrument — zero Electron/browser shell, zero external audio samples, 100% real-time procedural synthesis. It floats weightlessly above your live Windows 11 desktop, transforming any floating application window (Explorer, Terminal, Browser, VS Code, etc.) as well as built-in borderless **DWM Acrylic glass resonator tiles** into live pitch-bending acoustic keys and optical mirrors.

## Gallery

| Frosted Acrylic Tiles & Hover Dock | Drag-Edge Pitch Bend & Vernier Ruler |
| :---: | :---: |
| ![Frosted Acrylic Tiles](docs/assets/waterfall.jpg) | ![Drag-Edge Pitch Bend](docs/assets/pitch-bend.jpg) |
| **Dynamic Island Control Center & Resonance Chamber** | **Optical Light Strings & Chromatic Dispersion** |
| ![Control Center & Resonance](docs/assets/control-center.jpg) | ![Optical Light Strings](docs/assets/laser-prism.jpg) |

## Quick Start

### Option 1: Download Standalone `.exe` (Recommended — No .NET SDK Required)

Download **`HwndMarimba-win-x64.exe`** from the [Latest GitHub Release](https://github.com/feedseawave/hwnd-marimba/releases/latest) and double-click to launch directly on Windows 11 (self-contained single-file executable, zero dependencies).

### Option 2: Build from Source

- **Requirements**: Windows 11 + [.NET 10 SDK](https://dotnet.microsoft.com/download) (auto-builds the Release binary on first launch)
- **Run**: Double-click [`run.cmd`](run.cmd), or run from PowerShell:

```powershell
git clone https://github.com/feedseawave/hwnd-marimba.git
cd hwnd-marimba
.\run.cmd
```

## Features

1. **Dynamic Island & Control Center**
   - Rests as a compact obsidian frosted capsule at the top of your screen: live 4-bar waveform meter (hover & click to pause/resume), tile summon button, sliding **`Pearl` / `Prism`** mode toggle, active scale pill, `···` expand button, and `×` exit.
   - Click **`···`** to spring-morph into a full Control Center glass sheet with 4 stage presets (**Waterfall / Wind Chime / Chamber / Prism**), iOS-style pill sliders (**Volume / Reverb / Flow Rate or Beam Angle**), root & 7 musical scales, **Fretted Top / Single Note** mode, bass floor toggle, and one-click WAV recording.
   - **Bilingual UI (English / 简体中文)**: Automatically follows your Windows display language, and can be switched anytime from the system tray menu (`Language / 语言`) or via `--lang en` / `--lang zh`.
2. **Drag-to-Bend Pitch & Fretted Window Keys**
   - Every floating window's **real pixel width** determines its base pitch (narrower = higher, wider = lower). With **Fretted Top Edge** enabled by default, each window top edge divides into 2–8 ascending scale keys from left to right so different impact spots play full melodies.
   - Dragging a window's left or right edge bends its pitch continuously like a slide trombone, revealing a fading vernier scale ruler and live caliper readout; releasing smoothly snaps to the active musical scale.
3. **Borderless Windows 11 Acrylic Glass Tiles**
   - Summon standalone, native Windows 11 real-time **DWM Acrylic** glass sound plates. At rest they show only a serene note readout, matched frequency/timbre, and top specular highlight; hovering gently fades in the close button and floating bottom control pill.
   - Click anywhere on a tile to pluck it manually, drag to reposition, drag any edge/corner to resize & pitch-bend, lock pitch, mute (acting as a silent elastic bumper/mirror), or cycle through **6 built-in concert acoustic timbres**:

| Timbre | Acoustic Character |
| :--- | :--- |
| **Warm Marimba** (`温润木琴`) | Soft yarn-mallet wooden bar fundamental with warm overtones |
| **Felt Piano** (`毛毡钢琴`) | Intimate muted felt hammer thump with gentle inharmonic warmth |
| **Vibraphone** (`颤音琴`) | Metallic bar resonance with classic 5.0 Hz motor tremolo |
| **Glass Harp** (`玻璃琴`) | Ethereal crystalline partials with luminous sustain |
| **Velvet Bass** (`丝绒低音`) | Deep, strictly monotonic sub-octave acoustic foundation |
| **Celesta** (`钢片琴`) | Sparkling upper-octave bell-like shimmer |

4. **Translucent Glass-Ring Emitters**: Drag anywhere on the desktop (add up to **4** emitters), scroll the mouse wheel to aim launch/beam angle, left-click to fire a burst, right-click for menu.
5. **Dual-Window Resonance Chamber**: Push any two windows close together (~15–160 px gap) to awaken translucent aurora standing waves between them; trapped pearls accelerate and rise in pitch until erupting into lush `add9 / maj9 / min9` chord arpeggios.
6. **Optical Light Strings (`Prism` Mode)**: Switch to **`Prism`** to cast subtle warm/cool chromatic-dispersion light beams that mirror-reflect up to 10 times across window edges with 4-point starburst glints as photonic pulses play looping arpeggios.
7. **44.1 kHz Stereo WAV Recording**: Click **`Record`** in the expanded Control Center to stream lossless 44.1 kHz 16-bit stereo audio directly to `recordings\`.

## Global Hotkeys

| Shortcut | Action |
| :--- | :--- |
| `F6` | Mute / Unmute (smooth click-free ramp) |
| `F7` | Fire a burst from all emitters |
| `F8` | Pause / Resume |
| `F9` or `Ctrl+Shift+Q` | Exit immediately and close summoned glass tiles |

Click **`Tray`** in the Control Center to minimize to the system tray (double-click to restore, right-click for menu, language switching, & multi-monitor switching). Settings persist automatically to `%LocalAppData%\HwndMarimba\settings.json`.

## CLI Diagnostics & Offline Preview

```powershell
# Run 21-point headless self-test (no GUI window, no audio output)
.\run.cmd --selftest

# Render an offline 1280x800 showcase PNG (optional: --laser --expanded)
.\run.cmd --render-preview preview.png
```

## License

Released under the [MIT License](LICENSE).
