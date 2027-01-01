# Afterglow

RGB lighting for Windows without Armoury Crate. It shows your PC in 3D with the lights live, has a dozen effects that
move LED by LED, and can design new looks from a few words with an AI that runs only on your PC.

![Afterglow showing a rainbow on the PC and keyboard, with temperatures and fan speeds beside it](docs/dark.png)

**[Download for Windows](https://github.com/ExfilBravo/afterglow/releases/latest)** (Windows 10 or 11, 64-bit)

This is a beta: lighting other people's hardware through OpenRGB is new and has only been tested with simulated devices.
The version before it is [1.1.0](https://github.com/ExfilBravo/afterglow/releases/tag/v1.1.0).

## What it does

- **Effects:** Rainbow, Colour cycle, Comet, Wave, Chase, Sparkle, Fire, Aurora, Meteors, Wash, Breathing and Solid,
  round each fan or through everything as one path.
- **Describe a look:** type "make it snow" and snow falls down through the case. Then change it with words, like
  "slower, with more blue". This is optional: leave it out in setup, or turn it off in Settings.
- **Temperatures and fan speeds:** CPU, graphics card, motherboard and fans, with the last two minutes as a line. It
  only reads them; it doesn't control your fans.
- **Saved looks,** light and dark mode, start with Windows.
- **Matches your ports to your fans** by blinking each one and asking what lit up.
- **Stays on your PC.** Once a day it asks GitHub for the newest version number, to tell you about updates. That sends nothing
  about your PC, and you can turn it off in Settings. The only download is the AI model, during setup, if you tick it.

![A look made from the words "make it snow"](docs/snow.png)

## Will it work on my PC?

There are two ways a light can work. Afterglow controls these by itself. It was built for one particular PC, and that is
the only one it has been tested on:

| Device | Notes |
|---|---|
| ASUS motherboard ARGB headers | Aura USB controller `0B05:19AF`. Tested on a PRIME B760M |
| iBUYPOWER Mini Hub | `3402:0900`. Experimental |
| Keychron keyboard with per-key RGB | On its cable, in cable mode. Tested on `3434:0950`. Its own lighting comes back when you quit. For Bluetooth and the wireless receiver, Settings can save the closest built-in effect to the keyboard |
| DDR5 RAM with ENE lighting, on Intel boards | Off unless you add the free [PawnIO](https://pawnio.eu) driver. Also needs the [.NET 10 runtime](https://dotnet.microsoft.com/download/dotnet/10.0). Tested with two G.Skill sticks |

### Everything else, through OpenRGB

[OpenRGB](https://openrgb.org) is a separate free program that knows hundreds of keyboards, mice, graphics cards,
motherboards, coolers and fan hubs. Afterglow can light what OpenRGB finds:

1. Get OpenRGB and read its warnings. It talks to hardware directly, which carries some risk.
2. Open it, go to its **SDK Server** page and press **Start Server**. Keep it running.
3. Your devices appear on Afterglow's Lights page, switched off. Each keeps its own lighting until you switch it on, and
   gets it back when you switch it off or quit.

**This part has only been tested with simulated devices,** using descriptions made by OpenRGB's own code. Please say
what worked and what didn't: see [Reporting a problem](#reporting-a-problem). Devices that can only
store a colour, not show a moving one, are left out so they don't wear out.

The picture follows what is found: your keyboard's own keys, up to four sticks of RAM, the graphics card, mouse, headset
and so on. Choose the case, front fans and cooler in Settings.

### Sensors and the rest

Temperatures and fan speeds should work on many other PCs, but were tested only on this one. They need the .NET 10 runtime, and
PawnIO for the CPU, motherboard and case fans.

If Armoury Crate is installed, Afterglow offers to turn off its lighting service so the
two don't fight. You can turn it back on in Settings.

The AI needs about 3 GB of disk, and is quickest with 4 GB or more of free graphics memory. It unloads after three
quiet minutes.

Windows may warn about the setup file, because it isn't signed. Choose **More info**, then **Run anyway**.

## Reporting a problem

Open **Settings**, then **Report a problem**. Write what went wrong, and Afterglow opens it as a GitHub issue
in your browser with the details filled in: versions, motherboard model, your lights and recent device errors. You see all of it
first, and nothing is posted until you press Create on GitHub. It leaves out your name, folders and serial numbers.

If the app won't start, [open an issue](https://github.com/ExfilBravo/afterglow/issues/new) yourself.

## Building it

You need the .NET 10 SDK, and Inno Setup 6 for the installer.

    dotnet build src/App -c Release
    dotnet run --project src/Tests -c Release

- `src/Core` has the devices and effects, `src/App` the window, and `src/RamHelper` the only part that runs as
  administrator. `src/Probe` lists what each device reports.
- `Afterglow.exe --shot file.png` draws the window with made-up devices and touches nothing. `--shot file.txt Solid
  --check` clicks through every control. Add `--rig src/Tests/OpenRgb/openrgb-v5.bin --on` for other people's hardware.
- To use the AI from a build, make a folder called `ai` in the project. Put
  [Qwen3.5-4B-Q4_K_M.gguf](https://huggingface.co/ggml-org/Qwen3.5-4B-GGUF) in it, and the Windows Vulkan build of
  [llama.cpp](https://github.com/ggml-org/llama.cpp/releases) (b13876) in `ai/runtime`. Setup needs these too.
- `installer/build.ps1` makes the setup in `installer/out`. `-WithAi` puts the model inside, for a PC with no internet.

## Licence

[GPL-3.0](LICENSE). Work by others is listed in [installer/Licences.txt](installer/Licences.txt). Device protocol facts
come from the [OpenRGB](https://openrgb.org) project's documentation and source.

Afterglow isn't connected with or endorsed by ASUS, iBUYPOWER, Keychron or G.Skill.
