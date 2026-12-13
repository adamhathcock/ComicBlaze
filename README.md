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

## Reading on iPhone or iPad

Open ComicBlaze in Safari. The app loads online on iOS; imported comics and
reading progress stay in local browser storage. A previous Home Screen app
may have a separate library.

Swipe left or tap the right side to go forward. Swipe right or tap the left
side to go back. Tap the center to hide or show the reader controls.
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
        Client["JavaScript worker client"]
        UI <-->|JS interop| Client
    end

    subgraph Worker["Dedicated Web Worker"]
        Queue["JavaScript command queue"]
        Runtime[".NET WebAssembly: SharpCompress and library"]
        Queue <-->|JS interop| Runtime
    end

    Storage[("OPFS: extracted pages and manifests")]
    Client -->|postMessage: command and request ID| Queue
    Queue -->|postMessage: result or image buffer| Client
    Runtime <-->|Browser file-system APIs via JS interop| Storage
```

The client transfers the selected archive bytes to the worker. The worker
processes one command at a time and transfers image buffers back as the reader
requests pages. Blazor displays those images using browser object URLs.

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
