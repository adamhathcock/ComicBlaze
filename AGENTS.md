# ComicBlaze

ComicBlaze is a Blazor WebAssembly reader for local CBR and CBZ comics.

- Prefer C#. Keep JavaScript to the minimum needed for browser and Web Worker interop.
- Keep archive processing in the dedicated Web Worker so the UI stays responsive.
- Use Aspire to run and debug ComicBlaze. Start it from the repository root with `dotnet run --file apphost.cs`.
- Run `dotnet test ComicBlaze.slnx` from the repository root to build and run the tests.
