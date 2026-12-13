using System;
using System.Net.Http;
using System.Threading.Tasks;
using ComicBlaze.Services;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ComicBlaze
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            var builder = WebAssemblyHostBuilder.CreateDefault(args);
            builder.RootComponents.Add<App>("#root");
            builder.RootComponents.Add<HeadOutlet>("head::after");
            builder.Logging.SetMinimumLevel(LogLevel.Warning);

            builder.Services.AddScoped<ComicStorageSettings>();
            builder.Services.AddScoped<ComicReadingProgress>();
            builder.Services.AddScoped<ComicMetadataEdits>();
            builder.Services.AddScoped<ComicOpfsStorage>();

            builder.Services.AddTransient(sp => new HttpClient
            {
                BaseAddress = new Uri(builder.HostEnvironment.BaseAddress),
            });

            var host = builder.Build();

            await host.RunAsync();
        }
    }
}
