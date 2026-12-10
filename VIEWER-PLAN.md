# ComicBlaze viewer plan: iPhone Duo and desktop

## Goal

Make a comic comfortable to read on the iPhone Duo’s outer display, inner display, and in Safari Split View, as well as in a desktop browser window. Keep the existing Blazor WebAssembly reader, archive worker, and library. Opening a comic should enter a focused viewer; folding the phone or resizing the window should change the layout without losing the page.

## 1. Build a shared single-page viewer

- Use the existing reader in `ComicBlaze/Pages/Index.razor`. Before a comic opens, make **Open** prominent and keep **Library** easy to find. After a successful open, enter Viewer mode with the comic taking up the available space. Apply this to both directly opened archives and library items.
- Tap or click the page to show or hide the controls. Keep **Previous**, **Page 12 of 80** (opens the page list), **Next**, and **Exit viewer** easy to reach. Disable navigation at the first and last page. Put secondary actions such as First page, Library, About, and Debug in a menu instead of wrapping multiple rows of buttons above the comic.
- Exiting Viewer mode should reveal the normal reader controls with the same comic and page still open. Allow re-entering the viewer without choosing the file again. Browser fullscreen is a separate, optional action where supported.
- Give controls accessible names, visible keyboard focus, and touch targets of at least 44 × 44 CSS pixels. On desktop, support Left/Right arrows for page turns and Escape to exit the viewer. A dialog should handle Escape first. Keyboard users must be able to reach hidden controls; pinching or scrolling a page must not toggle them.

## 2. Fit the page and controls to the available viewport

- In `ComicBlaze/wwwroot/index.html`, remove `maximum-scale=1.0` and `user-scalable=no` so the viewport settings allow pinch-to-zoom.
- In `ComicBlaze/wwwroot/css/comic-blaze.css`, keep **Fit page** for seeing the entire image and add **Fit width** for reading small lettering by scrolling vertically. Preserve image proportions in both modes.
- Base layout on the space available to the reader. An unfolded phone in Split View may need the same compact controls as the outer display; a narrow desktop window should behave the same way. Do not require device identification or experimental fold-posture APIs.
- Reuse the reader’s `100dvh` sizing approach for Pages and About, which currently use `100vh` in `Index.razor`. Keep Close reachable while long dialog content scrolls. Check the Open dialog, `ComicBlaze/Components/PageList.razor`, and `ComicBlaze/Pages/Browse.razor` for reachable actions and wrapping of long filenames at narrow widths.

## 3. Preserve reading position

- Treat fold, rotation, Split View, and desktop resize as layout changes. Keep the existing `ComicPageNavigator`, active archive worker session, and page image alive. Resizing or toggling viewer controls should not request the same page again.
- In `ComicBlaze/Pages/Index.razor.cs`, replace the unconditional first-page navigation on library reopen with restoration of the last successfully displayed page. Key progress by stored comic ID and update it only after the current page request succeeds. Fall back to the first page if no valid bookmark exists, including for previously imported comics.
- A directly opened file should keep its page throughout a live session. Restoring a library bookmark after reload is a separate case: it should not imply that Safari can silently reopen a file previously selected from Files.

## 4. Validate archive opening and storage on Safari

- Test the **published app over HTTPS** using CBZ and CBR files selected from Files. Exercise both direct reading and import into the browser’s private file system (OPFS), then reopen an imported comic from the library.
- Measure time from selection to the first visible page on a physical Duo with a typical comic and a representative large one. Turn pages, switch comics, and watch for unresponsive controls or Safari reloading the tab. Record file size, page dimensions, opening mode, and result so measurements are repeatable.
- `ComicBlaze/Services/ComicArchiveFileLoader.cs` currently reads in 64 KB chunks but allocates a managed byte array for the whole archive before passing it to the worker. If measurements show this is the bottleneck, pass the browser `File` to the worker and read it there, preserving the seeking behavior required for direct viewing. Re-test both direct open and import through `ComicBlaze/wwwroot/js/comic-opfs-client.js` and `comic-opfs-worker.js`.
- Distinguish insufficient or unavailable library storage from an unreadable archive in the Open dialog. Offer direct reading when the format supports it. Verify that a failed import does not appear as a completed library item.

## First-release acceptance checks

Use [WebKit’s Safari 27.1 iPhone Duo viewport reference](https://webkit.org/blog/18486/webkit-features-for-safari-27-1/) for layout checks. These are test sizes in CSS pixels, not hard-coded breakpoints.

| Configuration | What to check |
| --- | --- |
| Outer portrait, 382 px wide | Open from Files, zoom small lettering, turn pages, and reach the page list one-handed. |
| Outer landscape, 594 px wide and as little as 368 px tall | Show Safari’s controls; verify the image remains usable and every dialog can be dismissed. |
| Inner portrait, 669 px wide; inner landscape, 951 px wide | Unfold and rotate while reading. The same page should use the extra room immediately. |
| Split View, 385 px wide | Enter and leave Split View. Controls should fit and long filenames should remain readable. |
| Desktop, wide and narrow windows | Resize while reading, navigate with the keyboard, and exit and re-enter Viewer mode without closing the file. |

Start on **page 12** and run the fold, rotate, Split View, and resize sequence for both a directly opened archive and a library comic. Pass if page 12 remains visible, no picker reopens, and the page is not extracted again. Separately reload the library comic and verify it resumes on page 12. Exercise Fit page, Fit width, page selection, and dialog dismissal with the viewer controls both shown and hidden. Use the Duo simulator for layout and physical hardware for Files, touch gestures, and large-archive behavior. Run the existing .NET tests and add focused regression coverage for bookmark restoration and superseded page requests if navigation logic changes.

## Follow-up: optional two-page spreads

After the single-page release passes the checks above, add an explicit **Single page / Two pages** choice for wide desktop windows and the unfolded Duo. Keep the cover on its own and handle an unpaired final page. Anchor the spread to the current reading position: collapsing a spread showing pages 12–13 should show page 12; expanding again should include page 12. Verify forward and backward navigation, page-list jumps, and rapid resizing before enabling spreads by default anywhere.
