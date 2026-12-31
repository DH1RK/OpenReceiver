# Prerequisites

## To run a release (zip from the releases page)

- **.NET 10 Desktop Runtime** (x64) - https://dotnet.microsoft.com/download/dotnet/10.0
  Required to run `OpenReceiver.exe` at all (the build is framework-dependent, not
  self-contained).

That is all for the players FFMPEG (FlyleafLib, the default), VLC and MPV: the zip already contains
the FFmpeg shared libraries (folder `ffmpeg\` next to `OpenReceiver.exe`), the VLC libraries
(folder `libvlc\`) and `libmpv-2.dll` (next to `OpenReceiver.exe`). Nothing else has to be downloaded.

For **AV1** stations take MPV or FFMPEG (Main Settings, per tuner group): with VLC the picture can freeze and the
player can hang when it is stopped.

**Settings > Playback Paths** stays empty. It is only for your own FFmpeg or libmpv build (see below).

## First start, also of a new version

Set OpenReceiver up completely **before the first Connect**: several settings of the source are only read at connect, and
there is no disconnect.

1. Unpack the zip into a new, empty folder. To keep your values, copy the folder `settings\` of the old version next to
   `OpenReceiver.exe`.
2. Start `OpenReceiver.exe`. If you copied the settings and **Connect the source at start** was on, OpenReceiver connects at
   once: switch it off in **Main Settings**, close and start again.
3. The **Tuner Table** opens at the first start: tick the inputs you use and press **Save and restart** (see below). Then
   tick the **Extra Features** you use on the start page (spectrum, chat, ...); their settings can only be opened when they
   are ticked.
4. Check **Main Settings**. The folders for snapshots and videos follow the program: the standard folders `Screenshots\`
   and `Videos\` next to `OpenReceiver.exe` are used, also with copied settings. A folder of your own elsewhere is kept.
5. MiniTiouner / PicoTuner on USB, only if you want to set the order of the boards, the instance of a device or the aux
   chip of a MiniTiouner Pro: plug in all devices, close other OpenReceiver instances, set the table in **Hardware Info**
   and press **Save table**. Without an entry a device is used as `auto`.
6. Then set the settings of every input (**Settings...** in its line of the Tuner Table) and of the Extra Features, for
   example **BATC Spectrum Settings** and **Wideband Chat Settings**.
7. Close OpenReceiver, start it again and check your settings. Settings marked "after restart" take effect now.
8. Press **Connect**. If everything works, you can switch **Connect the source at start** on.

When settings are saved: a settings window saves at **OK**, the board table at **Save table**. The choices on the start
page and the window position are saved when OpenReceiver closes, unless **Do not save settings when closing** is on.

With several instances (`--instance 2` and so on) every instance has its own settings files: check each of them.

## Tuner Table: inputs and tuner numbers

All receivers of one instance are set up in the **Tuner Table** (start page, or the menu):

| Input | Connection |
|---|---|
| WB SDR-Receiver | SDR on USB or over the network |
| MiniTiouner / PicoTuner | USB |
| WinterHill / PicoTuner | network |
| Longmynd | network |

The inputs can be used alone or together, at most 12 tuners. The order of the lines gives the tuner numbers. Saving the table
restarts OpenReceiver. Every start checks the ticked inputs; if one is missing, the table comes up: plug it in and press
**Check again**, go on with **Continue without**, or change the table. The command line option `--defaultsource` starts one
source and leaves the table out.

With USB tuners in the table, the LNB supply of the WB SDR-Receiver cannot take one of the boards which receive. The voltage
then comes from the tuner settings of that board or from a board which is not used as a tuner.

The square behind a tuner number marks a tuner on USB, the octagon one on the network.

### TS address of Longmynd and WinterHill

The receiver on the network sends the video to the **TS address** of its settings. This is the address of **this PC** in the
network of the receiver, not the address of the receiver. Leave it empty only if the PC has one network: empty takes the first
address found.

## UDP streams to other players

Every tuner can send its transport stream by UDP to another program (VLC, ffplay, vMix, OBS): **U** with the mouse over
the video or the UDP button, **Shift+U** for a steady stream. The targets are set under **Main Settings > UDP Streaming
Settings**, in one of four ways:

- **One port per tuner:** one IP address, the port counted up from the first one. Several tuners can stream at once.
- **One output, the last U wins:** all tuners use the same address and port, only one streams at a time. Switching the
  stream of another tuner on takes the output over, so the other program needs only one input.
- **A target for each tuner:** address and port free for every tuner.
- **Output list (OBS, vMix):** up to 12 fixed outputs, each with its own target. Which tuner feeds an output is chosen with a
  right click on its video (**U**: the next free one). Changing that tunes nothing, and an output follows its station when it
  is moved with the mouse.

Only one program can read a UDP port. An OBS Media Source keeps its port open unless **Close file when inactive** is ticked.

The player opens `udp://@:<port>`. With the default settings (127.0.0.1, first port 5000):

| Tuner | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 | 11 | 12 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Port | 5000 | 5001 | 5002 | 5003 | 5004 | 5005 | 5006 | 5007 | 5008 | 5009 | 5010 | 5011 |

With several instances of OpenReceiver on one PC, give each its own ports (for example first port 5100 for instance 2).

## Status line for OBS

The UDP stream is the received stream without the info line. For OBS the line is a web page: tick **Status line for OBS** in
the UDP Streaming Settings and add a Browser source with the address (this PC only; the port is set there):

| Address | Shows |
|---|---|
| `http://127.0.0.1:<port>/status` | the first output in use, or the tuner which streams by UDP |
| `/status?output=2` | the tuner which feeds output 2 (Output list) |
| `/status?tuner=2` | tuner 2 |
| `/status?own` | the tuner which receives your own callsign |

`&width=1280` sets the width of the line, `&scale=2` enlarges it.

## WB SDR spectrum for other programs

The WB SDR-Receiver can serve its spectrum to programs on the same PC, for example to OpenTransmitter when the BATC server
is down. In the **WB SDR-Receiver Settings** tick **Serve the spectrum to programs on this PC** and connect. The address is
`ws://127.0.0.1:8096/wb/fft` (the port can be changed), the format that of the BATC server: 922 values of 16 bit over
10490.5 - 10499.5 MHz. A value of 0 means that the receiver does not see this part, for example outside the window of a radio
with a small sample rate. With several instances each one that serves its spectrum needs its own port.

## Optional: another libmpv build

The MPV player uses the `libmpv-2.dll` next to `OpenReceiver.exe` (it is in the zip) as long as
**Settings > Playback Paths > libmpv Path** is empty or its folder has no `libmpv-2.dll`.
To use a different (e.g. newer) 64-bit build, take one from
https://github.com/shinchiro/mpv-winbuild-cmake/releases
The project publishes new builds regularly and removes old ones, so take the newest file
`mpv-dev-x86_64-<date>-git-<hash>.7z` (the `-v3` variant needs a CPU with AVX2).
**Tested against: `mpv-dev-x86_64-20261210-git-afd386480c` (shinchiro/mpv-winbuild-cmake, 2026-12-10).**

1. Download and extract a recent 64-bit `libmpv` build somewhere permanent (outside of
   OpenReceiver's own folder, so that an update does not remove it)
2. In OpenReceiver: **Settings > Playback Paths > libmpv Path** - point it at the folder
   containing `libmpv-2.dll`
3. Restart OpenReceiver (this setting is only read at startup)

If neither your folder nor the file of the zip is there, OpenReceiver shows a setup dialog at startup with a
download link and a folder picker. The dialog writes into **Settings > Playback Paths**, which you can
also edit by hand at any time.

## Optional: another FFmpeg build

The `ffmpeg\` folder in the zip is used when **Settings > Playback Paths > ffmpeg Path** is
empty or does not point at a valid folder. To use your own build instead, download a **shared**
Windows build (not `static`), whose major version matches the `Flyleaf.FFmpeg.ABI`
package that FlyleafLib depends on (**tested against FFmpeg 9.0.2**). The tested build
is `ffmpeg-9.0.2-full_build-shared.7z` (or `.zip`) at
https://github.com/GyanD/codexffmpeg/releases/tag/9.0.2 (more builds:
https://www.gyan.dev/ffmpeg/builds/). What changed in FFmpeg 9.0.2:
[Changelog](https://github.com/FFmpeg/FFmpeg/blob/n9.0.2/Changelog), and since 9.0.1:
[compare](https://github.com/FFmpeg/FFmpeg/compare/n9.0.1...n9.0.2). Point **ffmpeg Path** at its `bin\` folder (the one
containing `avcodec-*.dll`, `avformat-*.dll`, etc.). Restart OpenReceiver afterwards.

## Optional: DJ console (Numark DJ2GO2 Touch)

OpenReceiver can be controlled with a Numark DJ2GO2 Touch (USB MIDI, no extra driver). Tick **DJ console DJ2GO2** in the Main
Settings and restart OpenReceiver. The console can only be used by one program at a time. Its sound card is not needed.

The pads choose the **active tuner**, the other controls act on it. A long press is the second function of a button.

| Control | Short press | Long press |
|---|---|---|
| Pads 1 to 4, left deck | Tuner 1 to 4 becomes the active one | UDP stream of that tuner on / off |
| Pads 1 to 4, right deck | Tuner 5 to 8 becomes the active one | UDP stream of that tuner on / off |
| Cue, left deck | Video large, again: all videos | Only this video |
| Sync, left deck | Retune | Stop |
| Headphone, left deck | Mute on / off | |
| Load 1 | Signal report into the chat | |

| Control | Function |
|---|---|
| Tempo slider, left deck | Volume of the active tuner |
| Level knob, left deck | Audio balance of the active tuner, left to right |
| Master Level | Volume of all tuners, muted ones stay muted |

The LEDs show the pad of the active tuner, a large video (Cue) and mute (headphone). All other controls have no function.

## Optional: translation of the Wideband Chat

**Translate** in the Wideband Chat uses **Azure Translator** (Microsoft) with your own key. The text of the chat
messages is sent to Microsoft. The free tier **F0** covers 2 million characters per month
([pricing](https://azure.microsoft.com/en-us/pricing/details/cognitive-services/translator-text-api/)).
Releases up to D01.02 used DeepL; a DeepL key does not work any more.
The names in the Azure portal can change; Microsoft describes the steps in
[Create an Azure Translator resource](https://learn.microsoft.com/en-us/azure/ai-services/translator/how-to/create-translator-resource).

### 1. Azure account

Create one at https://azure.microsoft.com/en-us/pricing/purchase-options/azure-account (Microsoft account, phone
number and credit or debit card). A new free account has to be moved to **pay-as-you-go** to continue beyond the
first 30 days; you then pay only for what you use beyond the free monthly amounts. Keep the Translator resource on
the tier **F0**.

### 2. Translator resource

In https://portal.azure.com search for **Translator** (by Microsoft), choose **Create** and fill in:

| Field | Value |
|---|---|
| Subscription | your subscription |
| Resource group | a new one, e.g. `rg-translator` |
| Region | **Global** |
| Name | any free name |
| Pricing tier | **Free F0** (one per subscription) |

Then **Review + create**, **Create** and **Go to resource**. The key is under
**Resource Management > Keys and Endpoint**.

If the portal does not offer the form, use the **Cloud Shell** (symbol `>_` at the top of the portal, **Bash**,
"No storage account required"). Replace `<name>` with a free name and run the commands one after the other:

```bash
az provider register --namespace Microsoft.CognitiveServices --wait
az group create --name rg-translator --location westeurope
az cognitiveservices account create --name <name> --resource-group rg-translator --kind TextTranslation --sku F0 --location global --yes
az cognitiveservices account keys list --name <name> --resource-group rg-translator --query key1 --output tsv
```

The last one shows the key.

### 3. Key file

Press **Win+R**, run `notepad %USERPROFILE%\.azure_translator_key`, let Notepad create the file and enter two lines:

```
<your key 1>
global
```

Line 2 is the region of the resource (`global`, or for a regional resource its short name, e.g. `germanywestcentral`).
The key is a password: keep the file to yourself.

### 4. In OpenReceiver

1. Open the settings of the Wideband Chat and choose the language in **Translate to**. The window shows
   "Key file found" (another file can be chosen with **Browse**).
2. In the chat window set **Translate**.

The bar below **Translate** shows how much of the free tier OpenReceiver has used this month on this PC. When the
translation does not work, **Translate** turns red and its tooltip gives the reason.

## To build from source

- **.NET 10 SDK** (x64) - https://dotnet.microsoft.com/download/dotnet/10.0
- A FFmpeg **shared** build as described above. The build copies its `av*.dll` and `sw*.dll`
  into `ffmpeg\` of the output folder. The default source folder is
  `D:\Video\ffmpeg-9.0.2-full_build-shared\bin\`; use
  `-p:FfmpegSharedBuildPath=<your bin folder>` to set another one.
- **Optional, for the spectrum source "ADI Pluto (libiio)" and the PicoTuner:** the native libiio 1.0 files. The release zip
  contains them in `libiio\`, and their `libusb-1.0.dll` also next to `OpenReceiver.exe`. A build from source copies them only when it is told where they are; without
  them the source says "libiio not found" when it is chosen, a PicoTuner works only if the PC has a `libusb-1.0.dll` of its own, and everything else works.
  1. Download `Windows.zip` of the libiio release
     https://github.com/analogdevicesinc/libiio/releases/tag/v1.0.0 and unpack it.
  2. Point the build at the folder `Windows-VS-2022-x64\Release\` of it (x64, VS 2022 build): either
     `-p:LibiioNativePath=<that folder>\` on the command line, or once per machine in the file
     `LibiioNative.local.props` next to `OpenReceiver.csproj` (it is not versioned, see `.gitignore`):
     ```xml
     <Project>
       <PropertyGroup>
         <LibiioNativePath>C:\path\to\Windows-VS-2022-x64\Release\</LibiioNativePath>
       </PropertyGroup>
     </Project>
     ```
  3. The build copies the DLLs to `libiio\` of the output folder (not `libiio.dll`, the compatibility layer
     for old v0.x programs). `scripts\Build-ReleaseZip.ps1` stops when they are missing there, so a release
     zip always contains them. Their licenses are listed in `THIRD-PARTY-NOTICES.md`.

## WB SDR-Receiver library (to build from source)

- The source "WB SDR-Receiver" needs `ot_sdr.dll`, which is not in this repository: build the folder `ot` of
  https://github.com/DH1RK/ot-sdr-core (MSYS2 ucrt64) and name its output folder in `OtSdrNative.local.props` next to
  `OpenReceiver.csproj` (property `OtSdrNativePath`, with a trailing backslash; not versioned). The build copies the DLLs to
  `otsdr\` of the output folder. Without it everything else works.
- The radio libraries `librtlsdr.dll` (an RTL-SDR stick on this PC; the source `rtl_tcp` needs none), `libairspy.dll` (Airspy) and
  `libwinpthread-1.dll` (needed by the Airspy library) belong into the same folder; the release zip has them in `otsdr\`. The SDRplay
  API is not shipped: install it from https://www.sdrplay.com. The HackRF One and the ADI Pluto over USB need nothing more.
- `scripts\Build-ReleaseZip.ps1` stops when the DLLs are missing or differ from that folder, and (without `-AllowUnclean`)
  when ot-sdr-core has changes or is not tagged with the release tag. So a release zip always belongs to published source.

## Not required separately

- **VLC playback** (LibVLCSharp) ships its native libraries via the `VideoLAN.LibVLC.Windows`
  NuGet package - nothing to download manually.
