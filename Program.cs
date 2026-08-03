using System;
using System.Net.Http;
using System.Threading.Tasks;
using ComicBlaze.Services;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

namespace ComicBlaze
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            var builder = WebAssemblyHostBuilder.CreateDefault(args);
            builder.RootComponents.Add<App>("#root");

            builder.Services.AddMudServices();
            builder.Services.AddScoped<ComicStorageSettings>();
            builder.Services.AddScoped<ComicOpfsStorage>();

            builder.Services.AddTransient(sp => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });

            var host = builder.Build();

            await host.RunAsync();
        }
    }
}
