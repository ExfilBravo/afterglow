# Afterglow

RGB lighting for Windows without Armoury Crate. It shows your PC in 3D with the lights live, has a dozen effects that
move LED by LED, and can design new looks from a few words with an AI that runs only on your PC.

![Afterglow showing a rainbow on the PC and keyboard, with temperatures and fan speeds beside it](docs/dark.png)

**[Download for Windows](https://github.com/ExfilBravo/afterglow/releases/latest)** (Windows 10 or 11, 64-bit)

## What it does

- **Effects:** Rainbow, Colour cycle, Comet, Wave, Chase, Sparkle, Fire, Aurora, Meteors, Wash, Breathing and Solid,
  round each fan or through everything as one path.
- **Describe a look:** type "make it snow" and snow falls down through the case. Then change it with words, like
  "slower, with more blue". This is optional: leave it out in setup, or turn it off in Settings.
- **Temperatures and fan speeds:** CPU, graphics card, motherboard and fans, with the last two minutes as a line. It
  only reads them; it doesn't control your fans.
- **Saved looks,** light and dark mode, start with Windows.
- **Matches your ports to your fans** by blinking each one and asking what lit up.
- **Nothing goes online.** The only download is the AI model, during setup, if you tick it.

![A look made from the words "make it snow"](docs/snow.png)

## Will it work on my PC?

Afterglow was built for one particular PC, and that is the only one it has been tested on. Other devices are ignored,
and the case and keyboard in the picture are that PC's own.

| Device | Notes |
|---|---|
| ASUS motherboard ARGB headers | Aura USB controller `0B05:19AF`. Tested on a PRIME B760M |
| iBUYPOWER Mini Hub | `3402:0900`. Experimental |
| Keychron keyboard with per-key RGB | On its cable, in cable mode. Tested on `3434:0950`. Its own lighting comes back when you quit |
| DDR5 RAM with ENE lighting, on Intel boards | Off unless you add the free [PawnIO](https://pawnio.eu) driver. Also needs the [.NET 10 runtime](https://dotnet.microsoft.com/download/dotnet/10.0). Tested with two G.Skill sticks |

Temperatures and fan speeds should work on many other PCs, but were tested only on this one. They need the .NET 10 runtime, and
PawnIO for the CPU, motherboard and case fans.

Graphics card lights aren't supported. If Armoury Crate is installed, Afterglow offers to turn off its lighting service so the
two don't fight. You can turn it back on in Settings.

The AI needs about 3 GB of disk, and is quickest with 4 GB or more of free graphics memory. It unloads after three
quiet minutes.

Windows may warn about the setup file, because it isn't signed. Choose **More info**, then **Run anyway**.

## Building it

You need the .NET 10 SDK, and Inno Setup 6 for the installer.

    dotnet build src/App -c Release
    dotnet run --project src/Tests -c Release

- `src/Core` has the devices and effects, `src/App` the window, and `src/RamHelper` the only part that runs as
  administrator. `src/Probe` lists what each device reports.
- `Afterglow.exe --shot file.png` draws the window with made-up devices and touches nothing. `--shot file.txt Solid
  --check` clicks through every control.
- To use the AI from a build, make a folder called `ai` in the project. Put
  [Qwen3.5-4B-Q4_K_M.gguf](https://huggingface.co/ggml-org/Qwen3.5-4B-GGUF) in it, and the Windows Vulkan build of
  [llama.cpp](https://github.com/ggml-org/llama.cpp/releases) (b13876) in `ai/runtime`. Setup needs these too.
- `installer/build.ps1` makes the setup in `installer/out`. `-WithAi` puts the model inside, for a PC with no internet.

## Licence

[GPL-3.0](LICENSE). Work by others is listed in [installer/Licences.txt](installer/Licences.txt). Device protocol facts
come from the [OpenRGB](https://openrgb.org) project's documentation and source.

Afterglow isn't connected with or endorsed by ASUS, iBUYPOWER, Keychron or G.Skill.
