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

## Duo checks still to run

No Duo simulator or physical device was available. Browser viewport resizing
does not test Safari's moving browser chrome, folding, Split View, Files, or
physical touch and pinch gestures.

On a physical Duo, record the Safari/iOS version, exact archive size in bytes,
page count and dimensions, and opening mode for each run. Time from confirming
the file in Files until the first page is visible. Run CBZ and CBR through both
opening modes and include a representative large archive. Turn pages, switch
comics, and record any stalls or tab reloads. Compare cold and warm runs separately.
The managed whole-archive buffer remains in use pending device measurements
that identify it as the bottleneck.
