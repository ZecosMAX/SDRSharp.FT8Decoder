# Reception and log reference

[Back to the README](../README.md)

## Reading the panel

New slots appear at the top, ordered by frequency within each slot. The panel and **Log table** each retain the latest 1,000 decodes. Resize the panel to see more entries or fields. Each entry takes two lines.

- The first line shows UTC slot time, signed time shift Δt, received SNR, IF level, RF frequency and local offset. On narrow panels the fields shorten or hide.
- The second line shows the type, sender, exchange and distance to the sender. Replies show an arrow from sender to recipient. A directed CQ shows the audience after `CQ`. A star marks a cached location. A dash means either your own grid or the sender's grid is missing.

Click **•••** on the right, double-click the entry or press Enter to open full details, including the selectable raw message, precise slot offset, callsigns, grid source and time heard. Double-clicking a row in **Log table** opens the same dialog.

| Raw example | Display | CSV type | Meaning |
| --- | --- | --- | --- |
| `CQ DO9MKN JO42` | CALL | CALL | DO9MKN is calling. The locator is optional. |
| `CQ DX DL8OH JO33` | CALL | CALL | DL8OH is calling DX from JO33. Details show DX under **CQ target**. The recipient stays empty. |
| `<JO7KMB> IW1QNQ/QRP` | RESP | RESP | IW1QNQ/QRP replies to JO7KMB without a report or locator. The low-power suffix stays part of the call. |
| `K1ABC DO9MKN JO42` | RESP | RESP_LOC | DO9MKN → K1ABC, location JO42. From FN31PR this is about 5,959 km. |
| `K1ABC DO9MKN R-11` | RESP | RESP_SNR | DO9MKN → K1ABC, signal report −11 dB with acknowledgement. Plain signed reports are also recognized. |
| `OK2CAT TA2PYZ RRR` | END | RESP_END | TA2PYZ acknowledges receipt of the report. The END group also includes RR73 and 73. |
| `K1ABC RR73; W1AW <DL1ABC> +00` | FOX | DXPEDITION | One transmission from DL1ABC signs off with K1ABC and reports +00 to W1AW. |
| `W1AW K1ABC R 1E VT` | RESP | RESP_CONTEST | A Field Day exchange. The decoder also recognizes RTTY Roundup and EU VHF exchanges. |
| `TNX BOB 73` | UNKW | UNKW | Other successfully decoded text appears verbatim. |

Statistics parses the raw message again when reading older files. The current labels and queries work on historical receptions without changing the CSVs. The [FT8 message formats](https://wsjt.sourceforge.io/FT4_FT8_QEX.pdf#page=1) and the [WSJT-X DXpedition guide](https://wsjt.sourceforge.io/FT8_DXpedition_Mode.pdf#page=10) explain the exchanges.

Δt follows the [WSJT-X time convention](https://github.com/WSJTX/wsjtx/blob/master/lib/ft8_decode.f90#L187-L205). Zero means that the signal started 0.500 s after the 15-second UTC slot boundary. A signal starting 0.620 s after the boundary has Δt +0.120 s. Negative values indicate early starts. The PC clock and receiver buffering affect this measurement.

## Statistics and saved messages

Click **Statistics** in the FT8 panel (**Stats** at narrow widths). The resizable window reads the daily CSV files from disk in the background. It uses the format introduced in v1.1.0 with Δt and slot offset. The 1,000-row limit on the live panel does not apply here. Incompatible headers and malformed rows are skipped with a count. An incomplete last line is left for the next refresh.

The blue timeline shows reception counts. Drag across it to select an interval, drag either edge to adjust it or double-click to select everything. The **5 min**, **15 min**, **1 h**, **6 h** and **24 h** presets end at the latest logged slot. For precise selection, enter UTC timestamps as `yyyy-MM-dd HH:mm:ss` and press **Apply**. Both endpoints are included. Use ↑ and ↓ to step by 15 seconds. Entering the same slot time in both boxes selects a single slot.

- **Distance** counts each reception with a recorded distance. It shows how many are missing separately. **SNR** includes all receptions and uses the measured receiver SNR. Both charts show the minimum, median and maximum. **Bins** changes the interval width. Hover over a bar for its range, count and percentage. Click it to see its messages in **Query**.
- **Log entries** shows the selected interval, newest first, in pages of 250. Double-click a row or press Enter to inspect the raw message and measurements. The grid uses the distance and callsign highlight saved at the time of reception.
- **Query** or **Ctrl+F** searches within that same interval. Press Enter or **Run query** to apply the filter. Click **Clear** to remove it. Only the Query results are filtered. The charts and Log entries still describe the entire time selection.

The window holds a snapshot so that the range stays fixed while you inspect it. Press **Refresh** or **F5** to include newly saved slots. Presets follow the latest slot on refresh. A manually selected range stays fixed.

### Query examples

| Filter | Results |
| --- | --- |
| `type:CALL km>=1500 snr<=-10` | CQ messages from at least 1,500 km away with SNR at or below −10 dB |
| `"CQ DX"` | Messages containing the phrase CQ DX |
| `target=DX` | Calls directed to DX |
| `from:IW1QNQ to=JO7KMB` | Replies from IW1QNQ, including the /QRP suffix, to JO7KMB |
| `type:END report=RRR` | Acknowledgements of a received report |
| `type:FOX to=K1ABC` | DXpedition messages addressing K1ABC for either a sign-off or a report |
| `from=DO9MKN to=K1ABC` | Messages between the two stations in the given direction |
| `snr>=-25 snr<-20 dial=3573` | Weak signals with a 3573 kHz dial frequency |
| `type:RESP grid:JO source:cache` | Responses using a cached sender grid containing JO |
| `mine:true` | Messages highlighted for your callsign when logged |
| `km:unknown` | Messages without a recorded distance |

Searches ignore case. Separate conditions with spaces to require all of them. Use a bare word or a quoted phrase to search the raw message. For text, `:` means contains, `=` means exact match and `!=` excludes an exact match. Text fields are `msg`, `from`, `to`, `target`, `grid`, `source` and `report`. The `type` field matches a complete display label or CSV type. Numeric fields are `km`, `snr` (dB), `dt` (seconds), `if` (dBFS), `freq`, `local` and `dial` (kHz). They support `=`, `!=`, `<`, `<=`, `>` and `>=`. Use no spaces around an operator.

## Storage

Data stays in `%LOCALAPPDATA%\SDRSharp\FT8Decoder`.

- `station.json` holds your callsign, grid and `DecoderThreads` limit. On first start or when opening an older configuration, the plugin fills in a missing limit from `Environment.ProcessorCount`. Valid limits range from 1 to the number of logical processors available to SDR#. Open **Settings** to change it.
- `heard-grids.json` stores the most recently reported grid and UTC timestamp for each identified sender. The decoder loads it at startup and saves changes periodically and at shutdown. A new report replaces the old grid. Entries have no automatic expiry, so a mobile station's cached location may be stale. RR73 and unresolved callsign hashes never create cache entries.
- `ft8-yyyy-MM-dd.csv` holds the UTC day's receptions. When a previous release already wrote a different header that day, this release writes a separate `ft8-yyyy-MM-dd-v2.csv`. The plugin leaves the earlier file intact.

The CSV uses UTF-8 and a decimal point. If a write fails, the rows remain visible in memory and the panel shows a warning. Hover over the warning for details.

| CSV fields | Meaning |
| --- | --- |
| Time (UTC), DT (s), Slot offset (s) | UTC slot boundary, signed shift from normal start and measured onset relative to the boundary. |
| Message, Type, Sender, Recipient, Report | Decoded text and structured exchange. For FOX messages, Recipient holds the station receiving the signal report. The raw message also preserves the station receiving RR73. Unresolved hashes appear as `<...>`. A leading apostrophe protects formula-like free text in spreadsheets. |
| Frequency (kHz), Local Frequency (kHz) | Estimated RF frequency of the lowest tone and its positive USB offset from the SDR# dial. A 1.234 kHz offset on 7074 kHz gives 7075.234 kHz. |
| QTH, QTH source, Grid heard (UTC), My QTH, Distance (km) | Sender grid, its source (`message`, `cache` or empty), when it was heard, your grid and the great-circle distance between grid centers. Unknown values stay blank. |
| SNR (dB), IF Level (dBFS) | Received SNR in a 2,500 Hz reference bandwidth and the power along the decoded tones relative to a unit-amplitude complex tone. IF level includes noise and depends on receiver gain and filtering. It is uncalibrated for antenna power. |
| My call | Whether the message mentions your callsign, including as a component of a portable call. |

## Decoding and weak signals

**Decoder threads** limits how many signal candidates the decoder processes concurrently. It reads the limit once per slot, so both search passes use the same value. Candidates share a read-only spectrum and use separate error-correction buffers. The decoder processes successful candidates in score order to preserve callsign resolution, duplicate handling and signal subtraction.

The `ProcessorType.PostIF` hook copies I/Q frames into a bounded queue. A worker resamples to 12,800 complex samples/s and assembles UTC slots. It discards interrupted slots on receiver changes. Each pass searches approximately 50–3,950 Hz, scores the three Costas sequences and demaps the 8-GFSK symbols. For weak candidates, the decoder combines phase information from nearby symbols and retries error correction with ordered statistics. Every accepted result passes LDPC parity and CRC-14. A second search suppresses previously decoded signals on a private copy. Identical 77-bit payloads are logged once per slot, keeping the strongest copy.

The first line's SNR is measured at your receiver. A report like R-11 on the second line describes what the sender heard. [WSJT-X's FT8 decoder](https://github.com/WSJTX/wsjtx/blob/master/lib/ft8/ft8b.f90#L443-L465) sums power along the decoded tones and normally compares it with a [fitted noise baseline](https://github.com/WSJTX/wsjtx/blob/master/lib/ft8/baseline.f90). It rejects some low-sync results and limits the reported SNR to a minimum of −25 dB.

This plugin independently fits a noise profile across the usable passband and compares the mean decoded tone power with the estimated noise. It subtracts the noise contribution and scales by the analysis window's equivalent noise bandwidth divided by 2,500 Hz. It applies the −25 dB reporting floor after successful decoding. Weak, crowded, drifting and mistimed signals may be missed. Receiver frequency error affects both displayed frequencies.

### Decoder verification from v1.1.0

In 69 [ft8_lib recordings](https://github.com/kgoba/ft8_lib/tree/9fec6ca39886edbf96f4f5e71edc76da5074e871/test/wav), 60 had reference logs. Matching each reference once by message and frequency within 2.5 Hz gave 1,096 of 1,298 matches, up from 1,033 with the previous build. For references labeled −23 or −24 dB, matches rose from 51 to 58 of 75. Median SNR overestimation on those matched weak signals fell from 12.9 dB to 4.4 dB. The reference reports and this decoder's estimates can differ by several dB.

The optional `--weak` experiment uses a single synthetic CQ at a stable frequency, eight independent noise seeds and varied onset times per level. Version 1.1.0 recovered 8/8 at −18 dB, 7/8 at −20 dB, 5/8 at −22 dB, 1/8 at −24 dB and 0/8 at −25 dB. These small samples illustrate the difference between a displayed SNR and reliable recovery at a known input level. The experiment does not simulate fading, other stations or a complete receiver.

See also [the FT4 and FT8 protocol paper](https://wsjt.sourceforge.io/FT4_FT8_QEX.pdf) and [the WSJT-X user guide](https://wsjt.sourceforge.io/wsjtx-main_en.html). The LDPC table was adapted from ft8_lib. See [third-party notices](../THIRD-PARTY-NOTICES.txt) for its license.
