using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace InventoryLite.Api.Tests;

public sealed class HttpBindingTests
{
    [Theory]
    [InlineData("Development", "ASPNETCORE_URLS")]
    [InlineData("Production", "ASPNETCORE_URLS")]
    [InlineData("Production", "ASPNETCORE_HTTP_PORTS")]
    public async Task Hosting_configuration_controls_real_listener(string environment, string bindingSetting)
    {
        var port = GetAvailablePort();
        var url = $"http://127.0.0.1:{port}";
        if (environment == "Development")
        {
            // Use the same URL that Visual Studio and dotnet run obtain from the launch profile.
            using var profile = JsonDocument.Parse(File.ReadAllText(Path.Combine(FindRepositoryRoot(),
                "src", "InventoryLite.Api", "Properties", "launchSettings.json")));
            var settings = profile.RootElement.GetProperty("profiles").GetProperty("InventoryLite.Api");
            Assert.Equal("Development", settings.GetProperty("environmentVariables")
                .GetProperty("ASPNETCORE_ENVIRONMENT").GetString());
            url = settings.GetProperty("applicationUrl").GetString()!;
            Assert.Equal("http://127.0.0.1:5080", url);
            port = new Uri(url).Port;
        }

        var tests = typeof(HttpBindingTests).Assembly.Location;
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = AppContext.BaseDirectory
        };
        // Do not inherit database credentials or unrelated hosting overrides from the caller.
        var retained = start.Environment.Where(entry => new[]
            { "PATH", "SystemRoot", "TEMP", "TMP", "DOTNET_ROOT", "DOTNET_ROOT_X64" }
            .Contains(entry.Key, StringComparer.OrdinalIgnoreCase)).ToArray();
        start.Environment.Clear();
        foreach (var entry in retained) start.Environment[entry.Key] = entry.Value;
        start.Environment["ASPNETCORE_ENVIRONMENT"] = environment;
        start.Environment[bindingSetting] = bindingSetting == "ASPNETCORE_URLS" ? url : port.ToString();
        // Syntactically valid, synthetic configuration. The unmapped request never resolves a DbContext.
        start.Environment["ConnectionStrings__Inventory"] =
            "Host=127.0.0.1;Port=1;Database=binding_probe;Username=binding_probe;Timeout=1";
        foreach (var argument in new[] { "exec", "--runtimeconfig", Path.ChangeExtension(tests, ".runtimeconfig.json"),
            "--depsfile", Path.ChangeExtension(tests, ".deps.json"), typeof(Program).Assembly.Location })
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false });
        try
        {
            while (true)
            {
                Assert.False(process.HasExited, "API exited before its configured listener became available.");
                try
                {
                    using var response = await client.GetAsync(url + "/binding-probe-not-mapped", timeout.Token);
                    Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                    break;
                }
                catch (HttpRequestException)
                {
                    await Task.Delay(100, timeout.Token);
                }
            }
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
        }
        // Confirm this child owns the responding listener, rather than another local process.
        var logs = await output + await errors;
        Assert.Contains($":{port}", logs);
        Assert.Contains("Now listening on:", logs);
        if (bindingSetting == "ASPNETCORE_HTTP_PORTS") Assert.Contains($"http://[::]:{port}", logs);
    }

    private static int GetAvailablePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "InventoryLite.sln"))) return directory.FullName;
        throw new DirectoryNotFoundException("Could not locate InventoryLite.sln.");
    }
}
