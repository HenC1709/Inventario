using System.IO;
using TiendaBodegas.Infrastructure.Services;
using TiendaBodegas.UI;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Regression tests for AUD-015 verifying zombie-process prevention, re-entrancy guards,
/// fatal-exception handling, and terminal Serilog flush/disposal in <see cref="App"/>.
/// </summary>
public class UnhandledExceptionLifecycleTests : IDisposable
{
    private readonly string _tempDirectory;

    public UnhandledExceptionLifecycleTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "StockFlowAud015Tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
    }

    [Fact]
    public void EvaluateDispatcherException_NoVisibleWindow_RequestsProcessShutdownToAvoidZombie()
    {
        var decision = App.EvaluateDispatcherException(
            new InvalidOperationException("Startup failure"),
            isReentering: false,
            hasVisibleWindow: false);

        Assert.True(decision.ShowDialog);
        Assert.True(decision.MarkHandled);
        Assert.True(decision.ShutdownProcess);
        Assert.False(decision.DisposeLogger);
    }

    [Fact]
    public void EvaluateDispatcherException_WithVisibleWindow_ShowsDialogAndStaysAlive()
    {
        var decision = App.EvaluateDispatcherException(
            new InvalidOperationException("Recoverable UI error"),
            isReentering: false,
            hasVisibleWindow: true);

        Assert.True(decision.ShowDialog);
        Assert.True(decision.MarkHandled);
        Assert.False(decision.ShutdownProcess);
        Assert.False(decision.DisposeLogger);
    }

    [Fact]
    public void EvaluateDispatcherException_Reentering_SuppressesDialogLoop()
    {
        var decision = App.EvaluateDispatcherException(
            new InvalidOperationException("Layout loop"),
            isReentering: true,
            hasVisibleWindow: true);

        Assert.False(decision.ShowDialog);
        Assert.True(decision.MarkHandled);
        Assert.False(decision.ShutdownProcess);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EvaluateDispatcherException_FatalException_DoesNotSwallowAndFlushesLogger(bool wrapped)
    {
        Exception ex = wrapped
            ? new InvalidOperationException("Wrapped fatal", new OutOfMemoryException("OOM"))
            : new OutOfMemoryException("OOM");

        var decision = App.EvaluateDispatcherException(ex, isReentering: false, hasVisibleWindow: true);

        Assert.False(decision.ShowDialog);
        Assert.False(decision.MarkHandled);
        Assert.True(decision.DisposeLogger);
    }

    [Fact]
    public void HandleDomainException_WhenTerminating_LogsAndDisposesSerilogSafely()
    {
        var logsDir = Path.Combine(_tempDirectory, "logs");
        var logger = new SerilogAppLogger(logsDir);

        // Non-terminating keeps logger open.
        App.HandleDomainException(new InvalidOperationException("Non-terminal"), isTerminating: false, logger);
        logger.Info("Still writing before crash");

        // Terminating logs and disposes Serilog so buffers flush and file locks are released.
        App.HandleDomainException(new InvalidOperationException("Fatal crash"), isTerminating: true, logger);

        // Subsequent logging/disposal after terminal shutdown must be safe no-ops.
        logger.Info("Ignored after dispose");
        logger.Dispose();

        var logFile = Assert.Single(Directory.GetFiles(logsDir, "stockflow-*.log"));
        var content = File.ReadAllText(logFile);
        Assert.Contains("Non-terminal", content);
        Assert.Contains("Still writing before crash", content);
        Assert.Contains("Fatal crash", content);
        Assert.DoesNotContain("Ignored after dispose", content);

        // File handle must already be released.
        File.Delete(logFile);
        Assert.False(File.Exists(logFile));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }
}
