using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Infrastructure.Persistence;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using TiendaBodegas.UI.Views;

namespace TiendaBodegas.UI;

/// <summary>
/// WPF application entry point responsible for configuring DI, initializing SQLite persistence,
/// capturing unhandled exceptions, and disposing resources on exit.
/// </summary>
public partial class App : System.Windows.Application
{
    private ServiceProvider? _serviceProvider;
    private MainWindow? _mainWindow;
    private Mutex? _instanceMutex;
    private bool _logoutRequested;
    private bool _logoutSubscribed;
    private int _handlingDispatcherException;

    /// <summary>
    /// Initializes the DI container, migrates or seeds SQLite data, registers global error handlers, and displays the main window.
    /// </summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var startupDirectory = ResolveStartupDataDirectory(e.Args);
        if (!startupDirectory.IsValid)
        {
            MessageBox.Show(
                startupDirectory.ErrorMessage ?? "El parámetro --data-dir es inválido. Se canceló el inicio para proteger la base de datos habitual.",
                "StockFlow",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(2);
            return;
        }

        string dataDirectory;
        try
        {
            dataDirectory = AppDataPaths.ResolveDataDirectory(startupDirectory.CustomDataDirectory);
        }
        catch (Exception ex) when (startupDirectory.CustomDataDirectory != null
                                   && ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            MessageBox.Show(
                $"No se pudo preparar el directorio de datos indicado en --data-dir ({ex.Message}). Se canceló el inicio para proteger la base de datos habitual.",
                "StockFlow",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(2);
            return;
        }

        _instanceMutex = AcquireDataDirectoryMutex(dataDirectory, out var isPrimaryInstance);
        if (!isPrimaryInstance)
        {
            _instanceMutex.Dispose();
            _instanceMutex = null;
            MessageBox.Show(
                "StockFlow ya está abierto para esta base de datos. Cierre la ventana existente antes de iniciar otra instancia.",
                "StockFlow",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown(0);
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(dataDirectory);
        _serviceProvider = services.BuildServiceProvider();

        DependencyInjection.InitializeDatabase(_serviceProvider);
        _serviceProvider.GetService<IAppLogger>()?.Info("StockFlow iniciado correctamente.");

        _serviceProvider.GetRequiredService<ThemeService>().ApplyCurrent();

        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        StartSession();
    }

    /// <summary>
    /// Shows the sign-in window and, on success, opens a fresh main shell for the authenticated user.
    /// </summary>
    private void StartSession()
    {
        if (_serviceProvider == null)
            return;

        bool? loginResult;
        using (var loginScope = _serviceProvider.CreateScope())
        {
            // Scope ensures transient IDisposable LoginViewModel is released when login closes, not held by root DI.
            var loginWindow = loginScope.ServiceProvider.GetRequiredService<LoginWindow>();
            loginResult = loginWindow.ShowDialog();
        }

        if (loginResult != true)
        {
            Shutdown();
            return;
        }

        var mainViewModel = _serviceProvider.GetRequiredService<MainViewModel>();
        if (!_logoutSubscribed)
        {
            mainViewModel.LogoutRequested += OnLogoutRequested;
            _logoutSubscribed = true;
        }

        mainViewModel.StartSession();

        _mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
        MainWindow = _mainWindow;
        _mainWindow.Closed += OnMainWindowClosed;
        _mainWindow.Show();
    }

    private void OnLogoutRequested()
    {
        _logoutRequested = true;
        _serviceProvider?.GetService<IAuthService>()?.Logout();
        _mainWindow?.Close();
    }

    private void OnMainWindowClosed(object? sender, EventArgs e)
    {
        if (sender is MainWindow window)
        {
            window.Closed -= OnMainWindowClosed;
            if (ReferenceEquals(_mainWindow, window))
                _mainWindow = null;
            if (ReferenceEquals(MainWindow, window))
                MainWindow = null;
        }

        if (_logoutRequested)
        {
            _logoutRequested = false;
            StartSession();
            return;
        }

        Shutdown();
    }

    /// <summary>
    /// Logs an unhandled exception with technical detail and returns a safe, user-friendly Spanish message
    /// without exposing stack traces or internal file paths.
    /// </summary>
    public static string ProcessUnhandledException(Exception exception, IAppLogger? logger, string context = "UI")
    {
        ArgumentNullException.ThrowIfNull(exception);

        logger?.Error($"Excepción no controlada ({context}).", exception);

        return exception is IOException or UnauthorizedAccessException
            ? "Ocurrió un problema al acceder al almacenamiento local de StockFlow. El detalle técnico se registró en el archivo de diagnóstico local para su revisión."
            : "Ocurrió un problema inesperado en StockFlow. El detalle técnico se registró en el archivo de diagnóstico local para su revisión.";
    }

    internal readonly record struct DispatcherExceptionDecision(
        bool ShowDialog,
        bool MarkHandled,
        bool ShutdownProcess,
        bool DisposeLogger);

    internal static bool IsFatalException(Exception exception)
    {
        for (var current = exception; current != null; current = current.InnerException)
        {
            if (current is OutOfMemoryException or StackOverflowException or AccessViolationException)
                return true;
        }

        return false;
    }

    internal static DispatcherExceptionDecision EvaluateDispatcherException(
        Exception exception,
        bool isReentering,
        bool hasVisibleWindow)
    {
        if (IsFatalException(exception))
            return new DispatcherExceptionDecision(ShowDialog: false, MarkHandled: false, ShutdownProcess: false, DisposeLogger: true);

        if (isReentering)
            return new DispatcherExceptionDecision(ShowDialog: false, MarkHandled: true, ShutdownProcess: !hasVisibleWindow, DisposeLogger: false);

        return new DispatcherExceptionDecision(ShowDialog: true, MarkHandled: true, ShutdownProcess: !hasVisibleWindow, DisposeLogger: false);
    }

    internal static void HandleDomainException(object? exceptionObject, bool isTerminating, IAppLogger? logger)
    {
        try
        {
            if (exceptionObject is Exception ex)
                ProcessUnhandledException(ex, logger, "AppDomain");
            else if (exceptionObject != null)
                logger?.Error($"Excepción no controlada no-CLR (AppDomain): {exceptionObject.GetType().FullName}");
        }
        catch
        {
            // Never throw inside an AppDomain unhandled exception handler.
        }
        finally
        {
            if (isTerminating)
                SafeDisposeLogger(logger);
        }
    }

    internal readonly record struct StartupDataDirectoryResolution(
        bool IsValid,
        string? CustomDataDirectory,
        string? ErrorMessage);

    internal static StartupDataDirectoryResolution ResolveStartupDataDirectory(string[]? args)
    {
        if (args == null || args.Length == 0)
            return new StartupDataDirectoryResolution(IsValid: true, CustomDataDirectory: null, ErrorMessage: null);

        string? rawDirectory = null;
        var seenFlag = false;
        var hasUnexpectedPositionalArgs = false;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i] ?? string.Empty;
            if (!arg.StartsWith("--data-dir", StringComparison.OrdinalIgnoreCase))
            {
                if (!arg.StartsWith("-", StringComparison.Ordinal))
                    hasUnexpectedPositionalArgs = true;
                continue;
            }

            if (string.Equals(arg, "--data-dir", StringComparison.OrdinalIgnoreCase))
            {
                if (seenFlag)
                    return new StartupDataDirectoryResolution(false, null, "El parámetro --data-dir se especificó más de una vez. Se canceló el inicio para proteger la base habitual.");

                seenFlag = true;
                if (i + 1 >= args.Length)
                    return new StartupDataDirectoryResolution(false, null, "El parámetro --data-dir requiere una ruta absoluta de directorio. Se canceló el inicio para proteger la base habitual.");

                var next = args[++i] ?? string.Empty;
                if (string.IsNullOrWhiteSpace(next) || next.StartsWith("-", StringComparison.Ordinal))
                    return new StartupDataDirectoryResolution(false, null, "El valor del parámetro --data-dir está incompleto o es ambiguo. Se canceló el inicio para proteger la base habitual.");

                rawDirectory = next;
            }
            else if (arg.StartsWith("--data-dir=", StringComparison.OrdinalIgnoreCase))
            {
                if (seenFlag)
                    return new StartupDataDirectoryResolution(false, null, "El parámetro --data-dir se especificó más de una vez. Se canceló el inicio para proteger la base habitual.");

                seenFlag = true;
                rawDirectory = arg["--data-dir=".Length..];
            }
            else
            {
                return new StartupDataDirectoryResolution(false, null, $"Parámetro de directorio de datos ambiguo: '{arg}'. Use --data-dir <ruta-absoluta>.");
            }
        }

        if (!seenFlag)
            return new StartupDataDirectoryResolution(IsValid: true, CustomDataDirectory: null, ErrorMessage: null);

        if (hasUnexpectedPositionalArgs)
            return new StartupDataDirectoryResolution(false, null, "Se detectaron argumentos adicionales junto a --data-dir. Si la ruta contiene espacios, debe ir entre comillas.");

        return ValidateCustomDataDirectory(rawDirectory);
    }

    private static StartupDataDirectoryResolution ValidateCustomDataDirectory(string? rawValue)
    {
        var trimmed = rawValue?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed))
            return new StartupDataDirectoryResolution(false, null, "La ruta indicada en --data-dir no puede estar vacía.");

        if (trimmed.IndexOfAny(['\0', '"', '<', '>', '|', '*', '?']) >= 0)
            return new StartupDataDirectoryResolution(false, null, "La ruta indicada en --data-dir contiene caracteres no permitidos.");

        if (!Path.IsPathFullyQualified(trimmed))
            return new StartupDataDirectoryResolution(false, null, "El parámetro --data-dir exige una ruta absoluta completa (no relativa).");

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(trimmed).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new StartupDataDirectoryResolution(false, null, "La ruta indicada en --data-dir no tiene un formato válido.");
        }

        var root = Path.GetPathRoot(fullPath)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.IsNullOrEmpty(fullPath) || string.Equals(fullPath, root, StringComparison.OrdinalIgnoreCase))
            return new StartupDataDirectoryResolution(false, null, "El parámetro --data-dir no puede apuntar a la raíz de una unidad.");

        if (File.Exists(fullPath))
            return new StartupDataDirectoryResolution(false, null, "La ruta indicada en --data-dir apunta a un archivo existente y debe ser un directorio.");

        return new StartupDataDirectoryResolution(IsValid: true, CustomDataDirectory: fullPath, ErrorMessage: null);
    }

    internal static Mutex AcquireDataDirectoryMutex(string dataDirectory, out bool createdNew)
    {
        var normalizedPath = Path.GetFullPath(dataDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .ToUpperInvariant();
        var hashHex = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedPath)));
        return new Mutex(initiallyOwned: true, name: $"Local\\StockFlow_{hashHex}", out createdNew);
    }

    internal static void SafeDisposeLogger(IAppLogger? logger)
    {
        try
        {
            (logger as IDisposable)?.Dispose();
        }
        catch
        {
            // Ignore secondary failures while flushing logs during terminal shutdown.
        }
    }

    /// <summary>
    /// Unsubscribes global exception handlers, logs shutdown, and disposes the DI container when the application exits.
    /// </summary>
    protected override void OnExit(ExitEventArgs e)
    {
        DispatcherUnhandledException -= OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException -= OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;

        var provider = Interlocked.Exchange(ref _serviceProvider, null);
        if (provider != null)
        {
            try
            {
                provider.GetService<IAppLogger>()?.Info("Cerrando StockFlow.");
            }
            catch (ObjectDisposedException)
            {
            }

            provider.Dispose();
        }

        var mutex = Interlocked.Exchange(ref _instanceMutex, null);
        if (mutex != null)
        {
            try
            {
                mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
            }

            mutex.Dispose();
        }

        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        var isReentering = Interlocked.Exchange(ref _handlingDispatcherException, 1) != 0;
        var logger = TryGetLogger();
        var hasVisibleWindow = HasVisibleWindow();
        var decision = EvaluateDispatcherException(e.Exception, isReentering, hasVisibleWindow);

        try
        {
            var userMessage = ProcessUnhandledException(
                e.Exception,
                logger,
                decision.DisposeLogger ? "Dispatcher-Fatal" : "Dispatcher");

            if (decision.DisposeLogger)
                SafeDisposeLogger(logger);

            if (decision.ShowDialog)
            {
                MessageBox.Show(
                    userMessage,
                    "StockFlow — Aviso del Sistema",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
        catch
        {
            // Avoid cascading failures from logging or dialog display.
        }
        finally
        {
            if (!isReentering)
                Interlocked.Exchange(ref _handlingDispatcherException, 0);
        }

        e.Handled = decision.MarkHandled;
        if (decision.ShutdownProcess)
            Shutdown(-1);
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        HandleDomainException(e.ExceptionObject, e.IsTerminating, TryGetLogger());
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        try
        {
            ProcessUnhandledException(e.Exception, TryGetLogger(), "TaskScheduler");
        }
        catch
        {
        }

        e.SetObserved();
    }

    private IAppLogger? TryGetLogger()
    {
        try
        {
            return _serviceProvider?.GetService<IAppLogger>();
        }
        catch (ObjectDisposedException)
        {
            return null;
        }
    }

    private bool HasVisibleWindow()
    {
        foreach (Window window in Windows)
        {
            if (window.IsVisible)
                return true;
        }

        return false;
    }
}
