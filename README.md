# SDRSharp FT8 Decoder

A receive-only FT8 plugin for **SDR# 1.0.0.1921 on Windows**. It decodes the filtered complex IF, highlights messages involving your callsign, and saves each reception to a daily CSV. Open **Statistics** to explore the log by time, distance, signal strength, or message.

The decoder runs in a single .NET 9 DLL. It needs no audio loopback, external decoder, or network connection. All tuning and receiver settings stay in SDR#.

**Version 1.2.2** adds parallel decoding. Open **Settings** to choose how many threads the decoder can use.

[Install](#install-or-upgrade) · [Build](#build-from-source) · [Explore the log](#explore-the-log) · [Troubleshooting](#troubleshooting) · [Reference](docs/reference.md)

![FT8 Decoder panel with the station fields, a highlighted reply to K1ABC, distance estimates, Statistics and Settings](docs/screenshots/decoder.png)

*FT8 Decoder panel with sample data. The gold row shows a reply to the configured station.*

## Install or upgrade

1. Use the Windows version of [SDR# revision 1921](https://airspy.com/download/) with `SDRSharp.dotnet9.exe`. If you only have the source code, [build the plugin](#build-from-source) first.
2. Close SDR#. Extract `SDRSharp.FT8Decoder-1921.zip` to a temporary directory.
3. Copy **only** `Plugins\SDRSharp.FT8Decoder.dll` into the `Plugins` folder next to `SDRSharp.dotnet9.exe`. Create that folder if needed. Replace the previous DLL when upgrading. Keep the SDK assemblies outside the installation.
4. Start **SDRSharp.dotnet9.exe** and open **Decoders → FT8 Decoder**. Check that the **Decode FT8** checkbox and **Statistics** button appear as shown above. A narrow panel labels the button **Stats**.

The default installation layout is

```text
sdrsharp-x86/
├── SDRSharp.dotnet9.exe
└── Plugins/
    └── SDRSharp.FT8Decoder.dll
```

### Receive your first messages

1. Enter your **Call** for gold highlights and your **QTH** for distances. Use a 4, 6, or 8 character Maidenhead locator such as `FN31PR`. Both fields are optional. Press **Save**.
2. Start the receiver. Tune SDR# to an FT8 dial frequency such as **7074 kHz** or **3573 kHz**. Check **USB** after tuning because the band plan can switch to LSB. Start with a passband around 3,000–3,300 Hz wide.
3. Keep the computer clock synchronized. Leave **Decode FT8** enabled and wait for a complete 15-second UTC slot. Once SDR# is running in USB, the panel shows the IF sample rate.
4. Select **•••** on a row to inspect the raw message and measurements. In the example below, DO9MKN reports grid JO42. The distance from FN31PR is about 5,959 km. The signal started 0.270 s into the slot, 0.23 s earlier than the usual start.

<details>
<summary>View the reception details dialog</summary>

![Reception details for K1ABC DO9MKN JO42 with sender, time shift, frequencies, signal levels, and distance](docs/screenshots/details.png)

</details>

### Adjust CPU use

Open **Settings** on the FT8 panel to change **Decoder threads**. On first start the plugin saves the number of logical processors available to SDR# as the default. Choose a lower limit to reduce peak CPU use, or **1** to decode candidates sequentially. **Use default** restores the current processor count.

Press **Save** to apply the limit to the next slot. **Cancel** leaves it unchanged. The setting persists across restarts and does not change the weak-signal search.

![Decoder thread setting with the default for an example PC](docs/screenshots/settings.png)

## Build from source

On Windows, install a [.NET SDK with .NET 9 Windows Desktop support](https://dotnet.microsoft.com/en-us/download/dotnet/9.0) and extract the **SDR# 1921 .NET 9 plugin SDK** separately. This project targets `net9.0-windows` for compatibility with the host. Microsoft lists .NET 9 as out of support.

The SDK root is the folder **containing** `lib`. Check for these three reference assemblies before building.

```text
sdrplugins/
└── lib/
    ├── SDRSharp.Common.dll
    ├── SDRSharp.PanView.dll
    └── SDRSharp.Radio.dll
```

Run the following in PowerShell from the repository root. Change the SDK path to match your installation.

```powershell
.\build.ps1 -SdrSharpSdkDir "D:\SDR\sdrplugins"
```

If the SDK is at `%USERPROFILE%\Desktop\sdrplugins`, run `.\build.ps1` with no arguments. The script builds the Release configuration, runs the offline checks, and prints the package's SHA-256 hash.

| Output | Use |
| --- | --- |
| `dist\Plugins\SDRSharp.FT8Decoder.dll` | Copy this file directly into SDR#'s `Plugins` folder. |
| `dist\SDRSharp.FT8Decoder-1921.zip` | Installable package with the DLL, documentation, screenshots, and license notices. |

### Build or test separately

```powershell
dotnet build .\SDRSharp.FT8Decoder.sln -c Release -p:SdrSharpSdkDir="D:\SDR\sdrplugins"
dotnet run --project .\Tests\Tests.csproj -c Release
```

The test project can run independently of SDR# and its SDK. It exercises decoding, timing, message parsing, grid persistence, CSV logging, and statistics. No radio is required.

For an optional weak-signal experiment, run `dotnet run --project .\Tests\Tests.csproj -c Release -- --weak`. To replay a 15-second mono PCM WAV, replace `--weak` with the file path. The [ft8_lib recordings](https://github.com/kgoba/ft8_lib/tree/9fec6ca39886edbf96f4f5e71edc76da5074e871/test/wav) include `191111_110615.wav`, which triggers additional checks for known messages and frequencies.

Pass several WAV paths to measure median and 95th-percentile decode times. The timer covers both search passes when the second pass runs. It excludes file loading, resampling, logging and display. For the 32-bit SDR# host, run the Release tests with 32-bit .NET after building the solution.

```powershell
$waves = (Get-ChildItem .\recordings -Filter *.wav -Recurse | Sort-Object FullName).FullName
& "${env:ProgramFiles(x86)}\dotnet\dotnet.exe" .\Tests\bin\Release\net9.0-windows\Tests.dll @waves
```

## Explore the log

**Log table** shows the latest 1,000 decodes. **Statistics** reads the daily CSV files from disk. Drag across the timeline to select a range, choose a preset, or enter exact UTC times. Press **F5** to include newly saved slots.

The **Distance** tab excludes messages with unknown distance and shows their count separately. The **SNR** tab uses the signal measured at your receiver. Each bar counts receptions, so a station heard repeatedly contributes more than once. Click a bar to see its messages.

![Distance histogram with a 15-minute selection highlighted on the activity timeline](docs/screenshots/distance.png)

<details>
<summary>View the received SNR distribution</summary>

![SNR distribution in 2 dB intervals with the weakest, median, and strongest signals](docs/screenshots/snr.png)

</details>

**Log entries** shows all messages in the selected range. **Query** searches within that range. For example, `type:CALL km>=1500 snr<=-10` finds CQ calls from at least 1,500 km away that arrived at −10 dB or weaker.

<details>
<summary>View the matching messages</summary>

![Query tab showing the CQ filter and matching log rows](docs/screenshots/query.png)

</details>

Logs, station settings, and the last heard grid for each sender live in `%LOCALAPPDATA%\SDRSharp\FT8Decoder`. A star marks a cached location. A dash means the distance is unknown. See the [reception and log reference](docs/reference.md) for all query fields, CSV columns, time conventions, and decoder limits.

## Troubleshooting

| Symptom | What to check |
| --- | --- |
| FT8 Decoder is missing | Start the .NET 9 executable, verify the DLL location, and look for `PluginError.log` in the SDR# directory. See [Airspy's plugin installation guide](https://airspy.com/downloads/SDRsharp_Big_Book_2024.pdf#page=67) for custom plugin paths. |
| Waiting for USB mode | Select USB after changing frequency. |
| No decodes | Check for activity in the passband, confirm the clock is synchronized, and allow a full slot after retuning. |
| Missing distances | Save your own grid. The sender also needs a reported or cached grid. |
| The build cannot find SDRSharp assemblies | Pass the SDK root to `-SdrSharpSdkDir`. Verify that its `lib` directory contains the three DLLs listed above. |

## AI usage disclosure

OpenAI Codex helped write parts of the FT8 decoder and logging code. It also generated the initial implementation of the Statistics window, including the timeline, histograms, and log queries, as well as the offline test suite.

The plugin and tests run locally without an AI model or service.

## License

The plugin is distributed under the [MIT License](LICENSE). The FT8 parity check table is adapted from ft8_lib. Its attribution and license are in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt). SDR# and its plugin SDK are separate downloads with their own terms.
