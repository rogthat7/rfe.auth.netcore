using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace RFE.Auth.API
{
    public class Program
    {
        public static void Main(string[] args)
        {
            CreateHostBuilder(args).Build().Run();
        }

        public static IHostBuilder CreateHostBuilder(string[] args) =>
            Host.CreateDefaultBuilder(args)
                .ConfigureWebHostDefaults(webBuilder =>
                {
                    var aspnetCoreUrls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
                    var port = Environment.GetEnvironmentVariable("PORT");
                    if (string.IsNullOrWhiteSpace(aspnetCoreUrls) &&
                        !string.IsNullOrWhiteSpace(port) &&
                        int.TryParse(port, out var parsedPort) &&
                        parsedPort > 0)
                    {
                        webBuilder.UseUrls($"http://0.0.0.0:{parsedPort}");
                    }

                    webBuilder.UseStartup<Startup>();
                });
                
    }
}
