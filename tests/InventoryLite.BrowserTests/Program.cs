using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using InventoryLite.TestSupport;

namespace InventoryLite.BrowserTests;

internal static class BrowserSuiteRunner
{
    private static async Task<int> Main(string[] args)
    {
        if (args.Length < 2 || args[0] != "--suite" || args[1] is not ("regression" or "demo"))
        {
            Console.Error.WriteLine("Usage: --suite regression|demo -- [Playwright arguments]");
            return 2;
        }
        var suite = args[1];
        var browserArgs = args.Skip(2).SkipWhile(argument => argument == "--").ToArray();
        // Keep each suite tied to its reviewed configuration.
        if (browserArgs.Any(argument => argument is "-c" or "--config" || argument.StartsWith("--config=", StringComparison.Ordinal)))
        {
            Console.Error.WriteLine("Use test:e2e or test:demo to select the configuration.");
            return 2;
        }

        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, signal) => { signal.Cancel = true; cancellation.Cancel(); };
        Console.CancelKeyPress += cancel;
        using var termination = OperatingSystem.IsWindows() ? null : PosixSignalRegistration.Create(
            PosixSignal.SIGTERM, signal => { signal.Cancel = true; cancellation.Cancel(); });
        try
        {
            var root = FindRepositoryRoot();
            // Listing/help never starts servers or creates a database.
            if (browserArgs.Any(argument => argument is "--list" or "--help" or "-h"))
                return await RunBrowser(root, suite, browserArgs, cancellation.Token);

            var connection = Environment.GetEnvironmentVariable(LocalPostgresDatabase.ConnectionVariable);
            if (string.IsNullOrWhiteSpace(connection))
            {
                Console.Error.WriteLine("Set INVENTORY_TEST_POSTGRES to a loopback PostgreSQL maintenance connection before running browser tests.");
                return 2;
            }
            // Validate the existing helper's loopback/maintenance-database guard before any connection.
            await using var database = new LocalPostgresDatabase(connection);
            RequireUnusedApiPort();
            await database.CreateAsync();
            Console.WriteLine($"Created isolated PostgreSQL database for the {suite} suite.");
            var initialize = await RunApiCommand(root, database.ConnectionString, "--initialize-database", cancellation.Token);
            if (initialize != 0) return initialize;
            if (suite == "demo")
            {
                var seed = await RunApiCommand(root, database.ConnectionString, "--seed-demo", cancellation.Token);
                if (seed != 0) return seed;
            }

            using var backend = StartApi(root, database.ConnectionString);
            try
            {
                await WaitForApi(backend, cancellation.Token);
                return await RunBrowser(root, suite, browserArgs, cancellation.Token);
            }
            finally
            {
                await Stop(backend);
                Console.WriteLine("Backend stopped; cleaning up the suite database.");
            }
            // Database disposal happens only after the browser process and API process have exited.
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Console.Error.WriteLine("Browser run canceled; child-process and database cleanup completed.");
            return 130;
        }
        catch (Exception exception)
        {
            // Provider/connection exceptions can contain configuration. Keep credentials out of runner output.
            Console.Error.WriteLine($"Browser infrastructure failed ({exception.GetType().Name}). Verify the local PostgreSQL test connection, Debug build, dependencies, and free ports. Inspect local test databases if cleanup failed.");
            return 1;
        }
        finally { Console.CancelKeyPress -= cancel; }
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "InventoryLite.sln"))) return directory.FullName;
        throw new InvalidOperationException("Run this helper from the Inventory Lite repository.");
    }

    private static void RequireUnusedApiPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 5080);
        try { listener.Start(); }
        finally { listener.Stop(); }
    }

    private static Process StartApi(string root, string connection, string? command = null)
    {
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = root };
        start.ArgumentList.Add(Path.Combine(root, "src", "InventoryLite.Api", "bin", "Debug", "net10.0", "InventoryLite.Api.dll"));
        start.ArgumentList.Add("--environment");
        start.ArgumentList.Add("Development");
        start.ArgumentList.Add("--urls");
        start.ArgumentList.Add("http://127.0.0.1:5080");
        if (command is not null) start.ArgumentList.Add(command);
        start.Environment["ConnectionStrings__Inventory"] = connection;
        // Browser regressions intentionally exceed public-demo quotas against their disposable local database.
        start.Environment["RateLimiting__ReadPermitLimit"] = "10000";
        start.Environment["RateLimiting__WritePermitLimit"] = "10000";
        start.Environment.Remove(LocalPostgresDatabase.ConnectionVariable);
        return StartChild(start);
    }

    private static async Task<int> RunApiCommand(string root, string connection, string command, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        using var process = StartApi(root, connection, command);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            return process.ExitCode;
        }
        finally { await Stop(process); }
    }

    private static async Task WaitForApi(Process backend, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        while (true)
        {
            timeout.Token.ThrowIfCancellationRequested();
            if (backend.HasExited) throw new InvalidOperationException("The API exited before readiness.");
            try
            {
                using var response = await http.GetAsync("http://127.0.0.1:5080/api/inventory", timeout.Token);
                if (response.IsSuccessStatusCode && !backend.HasExited) return;
            }
            catch (HttpRequestException) { }
            catch (OperationCanceledException) when (!timeout.IsCancellationRequested) { }
            await Task.Delay(100, timeout.Token);
        }
    }

    private static async Task<int> RunBrowser(string root, string suite, string[] arguments, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var frontend = Path.Combine(root, "frontend");
        var start = new ProcessStartInfo("node") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = frontend };
        start.ArgumentList.Add(Path.Combine(frontend, "node_modules", "@playwright", "test", "cli.js"));
        start.ArgumentList.Add("test");
        start.ArgumentList.Add("--config");
        start.ArgumentList.Add(suite == "demo" ? "playwright.demo.config.ts" : "playwright.config.ts");
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        start.Environment.Remove(LocalPostgresDatabase.ConnectionVariable);
        start.Environment.Remove("ConnectionStrings__Inventory");
        start.Environment["INVENTORY_BROWSER_SUITE"] = suite;
        using var browser = StartChild(start);
        try
        {
            await browser.WaitForExitAsync(token);
            return browser.ExitCode;
        }
        finally { await Stop(browser); }
    }

    private static Process StartChild(ProcessStartInfo start)
    {
        // Explicitly forward output even when Windows starts this runner without a console.
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, output) => { if (output.Data is not null) Console.WriteLine(output.Data); };
        process.ErrorDataReceived += (_, output) => { if (output.Data is not null) Console.Error.WriteLine(output.Data); };
        var started = false;
        try
        {
            started = process.Start();
            if (!started) throw new InvalidOperationException("Could not start a browser infrastructure process.");
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            return process;
        }
        catch
        {
            try { if (started) Stop(process).GetAwaiter().GetResult(); }
            finally { process.Dispose(); }
            throw;
        }
    }

    private static async Task Stop(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) when (process.HasExited) { }
        await process.WaitForExitAsync(CancellationToken.None);
    }
}
