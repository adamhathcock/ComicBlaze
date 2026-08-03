# ComicBlaze
A CBR/CBZ Viewer using Blazor WebAssembly

Use via github pages: https://adamhathcock.github.io/ComicBlaze/

Heavy lifting done with Sharpcompress to load a local CBR/CBZ (or any archive really) in the browser to view images.

This is very much a toy project for Blazor WASM learning.

## Develop with VS Code

Install the C# by ReSharper extension (`JetBrains.resharper-code`) and use the .NET SDK selected by `global.json`. Disable C# Dev Kit and the Microsoft C# extension before debugging, as VS Code permits only one .NET debugger provider at a time.

- Press `F5` and select **ReSharper: Launch ComicBlaze** to use the `Comicblaze` launch profile with the ReSharper debugger.
- Run the **Watch ComicBlaze** task for Hot Reload.
- Run **Publish ComicBlaze GitHub Pages site** to execute the existing `publish.sh` workflow, which replaces the generated `docs` site.
