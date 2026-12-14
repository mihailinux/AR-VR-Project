# Game values: config.json

File: `Assets/StreamingAssets/Config/config.json`

| Where you run the game | Which file it reads |
|---|---|
| Unity editor | the file above, again on every Play |
| Headset | `Android/data/<package name>/files/config.json`, created on the first start |

On the headset: start the game once, connect it by USB, edit the copy, restart the game. No new build needed.

Rules:
- Decimals use a point: `0.6`, not `0,6`.
- Don't rename the fields on the left. A misspelled name is ignored without a message.
- If the file can't be read, the game uses the original values. A value that makes no sense is replaced by its default. Both show a red note on the board, and the details are in the log.
- `version`: raise it by 1 when a new build should replace the copies already on headsets. The old copy is kept as `config_old.json`.

## language

`language`: `"en"` for English, `"de"` for German. The texts are in `Assets/StreamingAssets/Texts/en.txt` and `de.txt`; a new text must be added to both.

## boxes (at most 6)

| Field | Meaning | Unit |
|---|---|---|
| `id` | Name of the type. Chooses the 3D model and the shown name (`cargo.<id>` in the text file). An unknown id gives a plain box. | |
| `widthM`, `heightM`, `lengthM` | Real size. Width and length should be multiples of 0.05 to fit the grid on the truck. | m |
| `massKg` | Weight | kg |
| `maxTopLoadKg` | Most weight allowed on top | kg |
| `thisWayUp` | "This way up" sticker | true / false |
| `fragile` | "Fragile" sticker. With `maxTopLoadKg` 0, nothing may go on top. | true / false |
| `noStack` | "Do not stack" sticker; nothing may go on top | true / false |

## strap

| Field | Meaning | Unit |
|---|---|---|
| `maxForceDaN` | Force of a fully tightened strap | daN |
| `forcePerStrokeDaN` | Force added by one full pump of the handle | daN |
| `minForceDaN` | Below this a strap counts as too loose | daN |
| `goodForceDaN` | From here on the force is shown in green instead of yellow | daN |

## mat, formFit

| Field | Meaning | Unit |
|---|---|---|
| `mat.minCoverage` | Share of the box that must stand on mats (0.35 = a large box needs two strips, the small carton one) | 0 to 1 |
| `formFit.maxGapM` | Largest gap to the front wall or next box that still counts as form fit | m |

## friction, curve (not used yet, prepared for the drive test)

| Field | Meaning | Unit |
|---|---|---|
| `friction.withoutMat`, `friction.withMat` | Friction coefficient | |
| `curve.speedKmh` | Speed in the curve | km/h |
| `curve.radiusM` | Radius of the curve | m |

The friction and curve values are examples from the requirements and must be checked by an expert.
