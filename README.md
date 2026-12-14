# ComicBlaze

[Open ComicBlaze](https://comicblaze.app/)

A CBR/CBZ viewer using Blazor WebAssembly. Archive processing runs in a
dedicated Web Worker.

Choose **Add comics** in the Library to select one or more local archives.
ComicBlaze imports them one at a time and reports any failures by filename.
Choose **Read** to open a comic. The library and Details show your last
page. Choose **Resume** to return to it.

The Library uses `ComicInfo.xml` when present, filling gaps from the archive
filename. **Details** shows the original filename, the source of each field,
and the extracted files. Choose **Edit metadata** to correct or add fields,
then **Save changes**. To undo edits, choose **Restore imported values**
and save. Edits and bookmarks are specific to each import in this browser
and are removed when you delete the comic. The reader counts extracted images rather than the
declared page count. Single-image archives are marked as likely standalone
covers. Older imports use their filenames and stored images; reimport the
original archive to read embedded metadata.

SharpCompress 0.50.3 extracts images in the browser. Imports support forward-only
formats and extract solid RAR/7z archives sequentially.

This is very much a toy project for Blazor WASM learning.

## Touch controls

| Gesture on the comic | Action |
| --- | --- |
| Drag with one finger | Pan wherever the comic extends beyond the screen. |
| Spread or pinch two fingers | Zoom the comic from 1× to 5× around the point between your fingers. The toolbar stays the same size. |
| Double-tap | Zoom to 2.5× around the tapped panel, or return to the selected fit if already zoomed in. |
| Tap the left or right side | Go back or forward. Each side covers 30% of the visible reader, even after panning. |
| Tap the center | Show or hide the toolbar. The center covers the middle 40%. |
| Swipe left or right with one finger | Go forward or back when unzoomed and the page fits horizontally. When zoomed, drag to pan instead. |
| Swipe left or right with two fingers | Go forward or back at any zoom level. Move both fingers together without changing their spacing. |

Page turns reset zoom by default. Enable **More actions → Keep zoom between pages**
to keep the magnification for the current reading session. Each page starts at
the top. Choosing **Fit page** or **Fit width** resets the zoom immediately.

## Reading on iPhone or iPad

Open ComicBlaze in Safari. The app loads online on iOS; imported comics and
reading progress stay in local browser storage. A previous Home Screen app
may have a separate library.

Where browser fullscreen isn't available, **More actions → Hide controls**
hides the reader toolbar. Safari controls its own browser bars.

iOS doesn't list web apps as file share targets. To collect comics from the
Share Sheet, create a shortcut in Apple's **Shortcuts** app:

1. Create a **Comics** folder in Files. Create a shortcut named **Save comics**.
2. In the shortcut's Details, enable **Show in Share Sheet** and set the input
   type to **Files**.
3. Add **Save File** with **Shortcut Input**, turn off **Ask Where to Save**,
   and select the **Comics** folder.
4. Share archives to **Save comics**. In ComicBlaze in Safari, tap
   **Add comics**, browse to **Comics**, select the files together and tap **Open**.

On platforms supporting Web Share Target, you can also share archives directly
to the installed app.

## Browser threading

Blazor handles file selection, navigation, and image display on the browser's
main thread. A dedicated Web Worker runs its own .NET WebAssembly runtime for
archive processing and access to the Origin Private File System (OPFS).

```mermaid
flowchart TD
    subgraph Main["Browser main thread"]
        UI["Blazor UI: file picker, reader, library"]
        Client["C# worker queue: ComicOpfsStorage"]
        UI <--> Client
    end

    subgraph Worker["Dedicated Web Worker"]
        Bridge["JavaScript worker bridge"]
        Runtime[".NET WebAssembly: SharpCompress and library"]
        Bridge <-->|JS interop| Runtime
    end

    Storage[("OPFS: extracted pages and manifests")]
    Client -->|postMessage: command and arguments| Bridge
    Bridge -->|postMessage: result or image buffer| Client
    Runtime <-->|Browser file-system APIs via JS interop| Storage
```

The C# client sends one command at a time. It waits for each reply even if
the caller cancels, so the next command never receives a previous result.
The browser transfers archive and image buffers between threads. Blazor
displays the images using browser object URLs.

```mermaid
sequenceDiagram
    participant UI as Blazor main thread
    participant Worker as Dedicated Web Worker
    participant OPFS as Origin Private File System

    rect rgb(246, 239, 234)
        Note over UI,OPFS: Add comics in the Library
        UI->>Worker: BeginImport (archive bytes)
        Worker->>OPFS: Reserve a folder named after the archive
        Worker-->>UI: Import ID
        loop One page at a time
            UI->>Worker: ExtractImportPage
            Worker->>OPFS: Write extracted page
            Worker-->>UI: Progress metadata
        end
        UI->>Worker: CompleteImport
        Worker->>OPFS: Write manifest
        Worker-->>UI: Manifest
    end
    UI->>Worker: OpenComic (Read in Library)
    Worker-->>UI: Manifest
    loop First page and subsequent navigation in the viewer
        UI->>Worker: GetPage
        Worker->>OPFS: Read stored page
        Worker-->>UI: Image buffer
    end
```

## Development

Prefer C# for application behavior, including reader gestures and worker
commands. Use JavaScript for browser APIs that need a bridge, startup work
before Blazor loads, and the service worker.

Install the .NET SDK selected by [`global.json`](global.json). To run ComicBlaze
through the Aspire Blazor Gateway, run these commands from the repository root:

```sh
dotnet dev-certs https --trust
dotnet run --file apphost.cs
```

Open the Aspire dashboard at the URL printed in the terminal and follow the
HTTPS link for `comicblaze`, or go directly to
[https://localhost:7157/comicblaze/](https://localhost:7157/comicblaze/).
The fixed HTTPS port keeps ComicBlaze's browser library available across
AppHost restarts. To start, stop, or restart the app, use the `gateway`
resource controls.

To run ComicBlaze directly without Aspire:

```sh
dotnet run --project ComicBlaze/ComicBlaze.csproj --no-launch-profile --urls http://localhost:5157
```

Open [http://localhost:5157](http://localhost:5157). The app is in `ComicBlaze/`
and the tests are in `ComicBlaze.Tests/`. Run `dotnet test` from the repository root.

Run `dotnet tool restore` to install the pinned CSharpier formatter. Use
`dotnet csharpier format .` to format the code or `dotnet csharpier check .`
to check formatting. In VS Code, the workspace uses the C# by ReSharper
(`JetBrains.resharper-code`) and CSharpier (`csharpier.csharpier-vscode`)
extensions for format on save.
