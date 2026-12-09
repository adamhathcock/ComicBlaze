# ComicBlaze

A CBR/CBZ viewer using Blazor WebAssembly. Archive processing runs in a
dedicated Web Worker.

SharpCompress 0.50.3 loads local comic archives in the browser. Direct viewing uses
random-access archive formats; OPFS imports also support forward-only formats and
extract solid RAR/7z archives sequentially.

This is very much a toy project for Blazor WASM learning.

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

    alt Direct viewing
        UI->>Worker: OpenArchive (archive bytes)
        Worker-->>UI: Page index
        loop First page and subsequent navigation
            UI->>Worker: GetArchivePage
            Worker-->>UI: Extracted image buffer
        end
    else Import to the library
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
        loop First page and subsequent navigation
            UI->>Worker: GetPage
            Worker->>OPFS: Read stored page
            Worker-->>UI: Image buffer
        end
    end
```

Reopening a comic from the library reads its manifest and then uses the same
`GetPage` requests to display stored pages.

## Development

Install the .NET SDK selected by [`global.json`](global.json). From the
repository root, run:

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
