# JollyC64GameAnalyser

**A Commodore 64 reverse-engineering, asset extraction and automatic WPF game project generation workbench.**

![JollyC64GameAnalyser](docs/images/icon.png)

## Overview

JollyC64GameAnalyser investigates original Commodore 64 games, discovers executable code and graphical assets, and generates playable Windows projects using Jolly2DEngine.

The project combines static disassembly, dynamic execution, hardware modelling, memory analysis, asset discovery and C# code generation. It is intended as a reusable reverse-engineering platform rather than a collection of game-specific ports.

The current compatibility development stage is complete. The next major stage will investigate reconstruction of native, maintainable C# game logic.

> Generated projects currently use a hybrid C# translation and 6502 compatibility runtime. They are not yet fully native rewrites of the original games.

## Screenshots and analysis examples

### Analyser interface

![Historical analyser interface](docs/images/analyser.png)

### Extracted sprite graphics

![Mutant Camels sprite frames](docs/images/sprite-extraction.png)

### Generated games

![Exploding Fist startup scene](docs/images/exploding-fist.png)

*Historical startup capture, taken before the final startup fix.*

![Commando gameplay](docs/images/commando.png)

*Commando is playable, but vertical scrolling is not fully smooth.*

### Bitmap investigation

![Exploding Fist bitmap reconstruction](docs/images/bitmap-reconstruction.png)

*Diagnostic reconstruction from captured RAM; colours are provisional.*

![Future native conversion roadmap](docs/images/native-roadmap.png)

## Features

- Load D64 disk images, T64 tape containers, PRG programs and raw memory snapshots.
- Inspect the 64 KB address space, disassemble 6502 instructions and investigate memory references.
- Execute BASIC loaders and machine-code entry points using C64 ROM startup.
- Follow relocated and self-modifying code and investigate packed programs through execution.
- Discover code regions, control flow, memory candidates and asset evidence.
- Inspect character sets, bitmap graphics, sprites and associated memory structures.
- Generate C# translations for eligible instructions, with interpreter fallback for unsupported or unsafe translations.
- Generate WPF game projects using Jolly2DEngine, with packaged runtime assets in `Assets/GameAssets.bin`.
- Model 6510 memory banking, VIC-II graphics and interrupts, CIA timers and input, SID sound and virtual disk operations.
- Configure joystick ports, keyboard input, CPU execution mode, volume, host frame rate and pause/resume in generated games.
- Produce diagnostic logs, memory dumps and conversion review reports.

## Technology

| Component | Technology |
| --- | --- |
| Application | C#, WPF, .NET 10 |
| Development | Visual Studio 2026 |
| UI architecture | MVVM with WPF integration |
| Generated game rendering | Jolly2DEngine / DirectX |
| CPU | In-house 6502/NMOS implementation with C64 bus integration |
| Audio | SID synthesis and NAudio WaveOut |
| Asset packaging | Compressed game asset container |

## Getting started

1. Open `JollyC64GameAnalyser.csproj` in Visual Studio 2026 on Windows with the .NET 10 SDK installed.
2. Ensure the required C64 ROM images and Jolly2DEngine dependencies are available in the configured project locations. Use only ROMs and game images you are entitled to use.
3. Build and launch the analyser.
4. Open a supported game image and select the program where applicable.
5. Run the analysis, inspect discovered code and assets, and generate the game project.
6. Use the Run Game facility or open the generated project in Visual Studio to build and test it.

Packed games may require time to complete their original startup routines. A successful build does not guarantee correct gameplay.

## Automatic generation workflow

![Automatic generation workflow](docs/images/workflow.png)

The analyser combines static evidence with observed execution. Static disassembly alone cannot reliably distinguish every instruction from embedded data, particularly in compressed or self-modifying games.

## Architecture

![System architecture](docs/images/architecture.png)

### Repository structure

| Directory | Responsibility |
| --- | --- |
| `Core/Media`, `Core/Disk`, `Core/Tape` | Media parsing and program extraction |
| `Core/Bus` | Memory access, ROM startup and virtual disk services |
| `Core/CPU` | Instruction execution and NMOS arithmetic |
| `Core/Hardware` | C64 hardware model |
| `Core/Analysis` | Code discovery, memory analysis and asset evidence |
| `Core/Disassembly`, `Core/Tracing`, `Core/Debugging` | Investigation and execution diagnostics |
| `Core/Unpacking`, `Core/Graphics` | Unpacking and graphical analysis |
| `Core/Export` | Translation, asset export and project generation |
| `Templates` | Generated project runtime templates |
| `Analysers` | Extensible analyser interfaces and implementations |
| `ViewModels`, `Commands` | Application presentation and interaction |
| `tests` | CPU, interrupt, input, VIC-II and differential test projects |

## Worked example: The Way of the Exploding Fist

This game demonstrates why dynamic analysis is essential.

The original T64 contains a BASIC loader that transfers execution to `$0818`. The loader relocates a decompression routine to `$0100`, which then unpacks the game into memory. Initial generated projects displayed the scenery but failed to progress because a raster interrupt repeatedly entered the KERNAL handler instead of the game's own handler.

Investigation of execution traces and a 64 KB RAM dump identified an incorrect processor-port state and a missing KERNAL load-end pointer. The startup routine had initialised BASIC workspace pointers but had not set `$AE/$AF` to the exclusive end of the loaded program.

The analyser corrects this generic startup omission in `Core/Bus/C64Startup.cs`. The game was subsequently confirmed working. No game-specific IRQ override or change to memory banking was required.

The practical manual explains how to reproduce the investigation, derive memory addresses, locate graphics and code, and compare manual analysis with automatic generation.

## Game compatibility

The following results reflect historical gameplay tests during development, not a complete regression run against the current source. Results may vary with game editions and media images.

| Game | Last reported status |
| --- | --- |
| Arcadia | Working |
| Bruce Lee | Working; both joystick ports useful |
| Beamrider | Working; joystick port 1 |
| Donkey Kong (Ocean) | Working |
| Revenge of the Mutant Camels | Working |
| Manic Miner | Working |
| Jet Set Willy | Working |
| Yie Ar Kung-Fu | Provisionally working |
| Decathlon | Working; exact edition not established |
| Gauntlet | Working |
| Jet Set Willy II | Working |
| Ghostbusters | Working |
| Commando | Playable; vertical scrolling not smooth |
| Elite | Working; subsequent focus fix not independently retested |
| The Way of the Exploding Fist | Working |
| Summer Games | Post-intro stall; subsequent disk fix unconfirmed |
| Jetpac | Test image also failed in VICE; excluded |

**Summary:** 14 working or playable, 1 provisional, 2 unresolved or excluded.

## Diagnostics and testing

Generated projects provide runtime status, startup, input, disk and hardware event diagnostics. Logs are written to the generated application's output directory. Additional diagnostic options can be enabled from PowerShell before launching a generated project:

```powershell
$env:JOLLY_EVENT_TRACE = "1"
dotnet run
```

The interrupt storm capture can produce `runtime-irq-storm.log` and `runtime-irq-storm-ram.bin` when repeated interrupts are detected with event tracing enabled. Use tracing only when needed because it can increase runtime overhead.

To remove the environment override:

```powershell
Remove-Item Env:JOLLY_EVENT_TRACE
```

Example regression test commands, run from the analyser repository root:

```powershell
dotnet run --project tests/Arithmetic/Arithmetic.csproj
dotnet run --project tests/Interrupts/Interrupts.csproj
dotnet run --project tests/Nop/Nop.csproj
dotnet run --project tests/CiaInput/CiaInput.csproj
dotnet run --project tests/VicII/VicII.csproj
```

Differential test projects are also available under `tests/Differential` and `tests/DifferentialRunner`. A full current test-suite pass is not asserted here.

## Known limitations

Commando is playable, but its vertical scrolling is not as smooth as on original hardware. Summer Games remains unresolved after the introduction, and Jetpac was excluded because the tested image also failed in VICE.

- VIC-II timing is approximate rather than fully cycle-exact; raster effects and smooth scrolling may differ from original hardware.
- Virtual disk services do not constitute full 1541 drive emulation.
- SID synthesis approximates the original hardware and may differ from physical SID chips.
- Packed, undocumented and self-modifying programs can require interpreter fallback and further analysis.
- Media compatibility depends on the original image being valid and supported.
- Automatic asset discovery does not guarantee semantic identification of every animation, level, variable or gameplay routine.
- Generated games still depend on a C64 compatibility runtime.

## Documentation

The companion **JollyC64GameAnalyser Practical Manual** is intended for readers new to C64 reverse engineering. It covers hexadecimal addressing, PRG and BASIC entry points, unpacking, disassembly, VIC-II memory calculations, bitmap and sprite extraction, game logic discovery, debugging and manual versus automatic project generation.

Suggested repository location: `docs/JollyC64GameAnalyser_Practical_Manual.docx`.

## Roadmap: native C# reconstruction

The existing compatibility runtime will remain a reference implementation for tracing and differential verification. Future development aims to generate native game logic rather than execute original machine code at runtime.

| Proposed stage | Objective |
| --- | --- |
| Intermediate representation | Intermediate representation of 6502 instructions and control flow |
| Data flow | Register elimination and data-flow analysis |
| State recovery | Recover meaningful memory variables and state |
| Structured logic | Reconstruct methods, conditions and structured loops |
| Entity discovery | Discover game entities and behavioural relationships |
| Native subsystems | Reconstruct native graphics, input, timing, collisions and audio |
| Project generation | Generate native C# / Jolly2DEngine projects |
| Verification | Differential verification and assisted refinement |

These stages are proposed research goals, not completed features. Fully automatic semantic reconstruction of arbitrary machine-code games is not guaranteed.

## Project status

**Compatibility stage complete; native C# reconstruction is the next development objective.**

The compatibility baseline should be retained for future regression testing and comparison with reconstructed C# projects.

## Copyright and licensing

Original games, graphics, music and Commodore ROM images remain the property of their respective rights holders. This project does not grant permission to redistribute third-party copyrighted material. Generated projects and asset packages may contain original game data; review their contents and applicable permissions before publishing them.

No source-code licence is asserted by this README. Consult the repository's licence file, if provided.
