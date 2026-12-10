# Viewer validation

The Release build was published with `dotnet publish ComicBlaze/ComicBlaze.csproj -c Release`
and served locally over HTTPS with the app's cross-origin isolation headers.
The browser checks used Playwright WebKit 27.2 on macOS with a persistent profile
for the library. Files were supplied to the app's file input through automation.

## Browser results

These are single-run desktop smoke timings from submitting the file to the first
visible image. The first direct open started a cold archive worker; later runs
reused it. Fixtures use synthetic RGB PNGs: 24 pages with mostly flat color and
some noise for the typical archives, and 16 noise-filled pages for the large
CBZ. Both archive containers stored the PNGs without further compression.

| Archive | Bytes | Page count and dimensions | Opening mode | First page |
| --- | ---: | --- | --- | ---: |
| Typical CBZ | 4,450,192 | 24 pages, 900 × 1,350 px | Direct | 417 ms |
| Typical CBZ | 4,450,192 | 24 pages, 900 × 1,350 px | OPFS import | 190 ms |
| Typical CBR | 4,450,523 | 24 pages, 900 × 1,350 px | Direct | 75 ms |
| Typical CBR | 4,450,523 | 24 pages, 900 × 1,350 px | OPFS import | 315 ms |
| Large CBZ | 149,384,870 | 16 pages, 1,440 × 2,160 px | Direct | 857 ms |
| Large CBZ | 149,384,870 | 16 pages, 1,440 × 2,160 px | OPFS import | 1,275 ms |

- Page 12 stayed visible for both a directly opened CBZ and a library CBZ at
  the [Duo reference sizes](https://webkit.org/blog/18486/webkit-features-for-safari-27-1/):
  382 × 580/618, 594 × 368/406, 669 × 867/902, 951 × 585/620, and 385 × 571/609.
  The sequence also included 320 × 500 and 1,280 × 800. The image node and object URL
  stayed the same, and the worker received no page requests during the resize sequence.
- Verified Fit page, Fit width, page bounds and selection, wrapping long page names,
  Escape dismissal, and exiting and re-entering Viewer mode. In WebKit, Option-Tab
  reached the hidden Pages control and Escape closed its dialog without exiting
  the viewer. A 136-character archive filename and the Library's Files and Close
  actions fit at 385 px. Both imported formats reopened from the library.
  Reloading the CBZ library link restored page 12.
- Injected a quota error after the first page was written and disabled OPFS in a
  separate run. Both cases showed distinct storage feedback and let the same
  selected file open directly. The quota failure left no directory or library item.
  A malformed archive showed the unreadable-archive message and did not appear
  in the library.
- Desktop Chromium also passed the typical CBZ/CBR flows and the page-12 resize,
  reopen, and reload checks. All nine .NET tests passed.

## iPhone Duo simulator

Xcode 27.2's standard iOS 27.2 runtime (`24B8117`) cannot create an iPhone
Duo. Install the Duo-specific build and select its distinct runtime identifier:

```sh
xcodebuild -downloadPlatform iOS -buildVersion 24B91016s -architectureVariant arm64
xcrun simctl create "ComicBlaze Duo" com.apple.CoreSimulator.SimDeviceType.iPhone-Duo \
  com.apple.CoreSimulator.SimRuntime.iOS-27-2-iPhone19-4
```

Safari 27.2 on that simulator passed the sequence below with the published
Release build served over HTTPS. The test supplied the same fixtures to the
file input, using a direct CBZ and an OPFS-imported CBR. Split View used two
Safari windows.

| Sequence | Safari viewport (CSS px) |
| --- | ---: |
| Cover portrait | 382 × 580 |
| Cover landscape | 594 × 368 |
| Inner portrait | 669 × 819 |
| Inner landscape | 951 × 537 |
| Split View | 385 × 571 |
| Exit Split View | 951 × 537 |
| Fold back to cover portrait | 382 × 580 |

Both comics stayed on page 12 throughout the sequence. The image element and
its URL stayed the same, and the worker received no additional page requests.
The Pages dialog could be scrolled and closed at every size. A tap hid the
viewer controls in Split View, and a second tap restored them. Reopening the
library comic and reloading its link both restored page 12.

## Optional two-page spreads

The viewer menu's **Single page / Two pages** choice was tested on a direct CBZ
and an imported CBR in desktop WebKit and Chromium. Checks covered the cover
and unpaired final page, forward and backward turns, page-list jumps, retaining
the selected page when toggling layouts, and bookmarking. Both fit modes
preserved image proportions across the narrow and wide viewport sequence
without re-requesting pages.

Safari 27.2 on the iPhone Duo simulator also passed with the imported CBR.
Pages 12–13 stayed side by side when the inner screen was flat or half-folded
to 128°. Switching to Single page showed page 12; switching back restored
12–13. Rotation and refolding retained the selected layout and image objects.
At the 951 × 537 CSS-pixel inner landscape viewport, Fit page displayed each
test image at about 303 × 455 px; Fit width displayed each at about 474 × 710 px
and allowed vertical scrolling.

## Physical Duo checks still to run

On a physical Duo, record the Safari/iOS version, exact archive size in bytes,
page count and dimensions, and opening mode for each run. Time from confirming
the file in Files until the first page is visible. Run CBZ and CBR through both
opening modes and include a representative large archive. Turn pages, switch
comics, and record any stalls or tab reloads. Compare cold and warm runs separately.
The managed whole-archive buffer remains in use pending device measurements
that identify it as the bottleneck.
