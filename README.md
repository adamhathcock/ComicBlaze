# ComicBlaze
A CBR/CBZ Viewer using Blazor WebAssembly

Comic Blaze is deployed to Cloudflare Pages. Build with the .NET 11 SDK selected
by `global.json`, using build command `./publish.sh` and output directory
`publish/wwwroot`. Archive processing runs in a dedicated Web Worker.

SharpCompress 0.50.3 loads local comic archives in the browser. Direct viewing uses
random-access archive formats; OPFS imports also support forward-only formats and
extract solid RAR/7z archives sequentially.

This is very much a toy project for Blazor WASM learning.

The app is in `ComicBlaze/` and the tests are in `ComicBlaze.Tests/`.
Run `dotnet test` from the repository root.

## Develop with VS Code

Install the C# by ReSharper extension (`JetBrains.resharper-code`) and use the .NET SDK selected by `global.json`. Disable C# Dev Kit and the Microsoft C# extension before debugging, as VS Code permits only one .NET debugger provider at a time.

- Press `F5` and select **ReSharper: Launch ComicBlaze** to use the `Comicblaze` launch profile with the ReSharper debugger.
- Run the **Watch ComicBlaze** task for Hot Reload.
- Run `./publish.sh` to create the Cloudflare Pages output in `publish/wwwroot`.
