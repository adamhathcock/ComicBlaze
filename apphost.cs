#:package Aspire.Hosting.AppHost@17.0.1
#:package Aspire.Hosting.Blazor@17.0.1-preview.1.26602.2

var builder = DistributedApplication.CreateBuilder(args);

#pragma warning disable ASPIREBLAZOR001 // Aspire's Blazor hosting integration is experimental.
var comicBlaze = builder
    .AddBlazorWasmApp("comicblaze", "ComicBlaze/ComicBlaze.csproj")
    .WithBlazorDebuggerBrowser("chrome");

builder
    .AddDotnetProjectBlazorGateway("gateway")
    .WithEndpoint("https", endpoint => endpoint.Port = 7157)
    .WithExternalHttpEndpoints()
    .WithBlazorClientApp(comicBlaze, proxyTelemetry: false);
#pragma warning restore ASPIREBLAZOR001

builder.Build().Run();
