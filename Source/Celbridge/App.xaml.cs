using Celbridge.Commands.Services;
using Celbridge.Commands;
using Celbridge.Platform;
using Celbridge.Projects;
using Celbridge.Modules.Services;
using Celbridge.Modules;
using Celbridge.UserInterface.Services;
using Celbridge.UserInterface.Views;
using Celbridge.UserInterface;
using Celbridge.WebHost;
using Microsoft.Extensions.Localization;

#if WINDOWS
using Celbridge.Resources;
using Windows.ApplicationModel.Activation;
#endif

using LaunchActivatedEventArgs = Microsoft.UI.Xaml.LaunchActivatedEventArgs;

namespace Celbridge;

public partial class App : Application
{
    public App()
    {
        this.InitializeComponent();
    }

    // Log files from previous runs kept on disk. Each run writes one file, so this is a count of runs.
    private const int RetainedLogFileCount = 100;

    protected Window? MainWindow { get; private set; }
    protected IHost? Host { get; private set; }

    private PresentationToolbar? _presentationToolbar;

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Catch all types of unhandled exceptions
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        this.UnhandledException += OnAppUnhandledException;

#if DEBUG
        // Log a one-line entry for every first-chance exception in the
        // process, naming the throw site. Helps trace the "Exception thrown"
        // lines that the debugger surfaces back to a specific call site.
        Celbridge.Logging.FirstChanceExceptionLogger.Install();
#endif

        SetupLoggingEnvironment();

#if !WINDOWS
        // Project AutomationProperties.AutomationId to native automation peers, for
        // the spotlight feature, UI test drivers, and accessibility. Skia heads only:
        // the native Windows head maps AutomationId itself and has no FrameworkElementHelper.
        Uno.UI.FrameworkElementHelper.IsUiAutomationMappingEnabled = true;
#endif

        // Load XAML resources
        Resources.Build(r => r
            .Merged(new XamlControlsResources())
            // ColorTokens.xaml is generated from the design token source and holds the colours, the
            // brushes over them, and the WinUI control keys redirected onto them. Colors.xaml holds the
            // hand written overrides that take no palette colour, so it merges after.
            .Merged(new ResourceDictionary { Source = new Uri("ms-appx:///Celbridge.UserInterface/Resources/ColorTokens.xaml") })
            .Merged(new ResourceDictionary { Source = new Uri("ms-appx:///Celbridge.UserInterface/Resources/Colors.xaml") })
            .Merged(new ResourceDictionary { Source = new Uri("ms-appx:///Celbridge.UserInterface/Resources/FileIcons.xaml") })
            .Merged(new ResourceDictionary { Source = new Uri("ms-appx:///Celbridge.UserInterface/Resources/Converters.xaml") })
            .Merged(new ResourceDictionary { Source = new Uri("ms-appx:///Celbridge.UserInterface/Resources/Styles.xaml") })
            .Merged(new ToolkitResources()));
        var builder = this.CreateBuilder(args)
            .Configure(host => host
#if DEBUG
                // Switch to Development environment when running in DEBUG
                .UseEnvironment(Environments.Development)
#endif
                /*
                 // We use NLog, but the built-in Uno logging can also be used for more detailed Uno & XAML logs if needed.
                .UseLogging(configure: (context, logBuilder) =>
                {
                    // Configure log levels for different categories of logging
                    logBuilder
                        .SetMinimumLevel(
                            context.HostingEnvironment.IsDevelopment() ?
                                LogLevel.Information :
                                LogLevel.Warning)

                        // Default filters for core Uno Platform namespaces
                        .CoreLogLevel(LogLevel.Warning);

                    // Uno Platform namespace filter groups
                    // Uncomment individual methods to see more detailed logging
                    //// Generic Xaml events
                    logBuilder.XamlLogLevel(LogLevel.Debug);
                    //// Layout specific messages
                    //logBuilder.XamlLayoutLogLevel(LogLevel.Debug);
                    //// Storage messages
                    //logBuilder.StorageLogLevel(LogLevel.Debug);
                    //// Binding related messages
                    //logBuilder.XamlBindingLogLevel(LogLevel.Debug);
                    //// Binder memory references tracking
                    //logBuilder.BinderMemoryReferenceLogLevel(LogLevel.Debug);
                    //// DevServer and HotReload related
                    //logBuilder.HotReloadCoreLogLevel(LogLevel.Information);

                }, enableUnoLogging: true)
                */
                .UseConfiguration(configure: configBuilder =>
                    configBuilder
                        .EmbeddedSource<App>()
                        .Section<AppConfig>()
                )
                // Enable localization (see appsettings.json for supported languages)
                .UseLocalization()
                .ConfigureServices((context, services) =>
                {
                    // Register the IDispatcher service to support running code on the UI thread.
                    // Note: When we add multi-window support, this will need to change to support multiple dispatchers.
                    services.AddSingleton<IDispatcher>(new Dispatcher(MainWindow!));

                    // Configure all application services
                    ConfigureServices(services);

                    // Load modules and configure module services
                    // Modules extend the application with additional functionality. The goal is to eventually allow users to create their
                    // own modules and share them with others. There are security implications to this, so users will need to opt-in to use
                    // modules from untrusted sources. The core set of modules shipped with the application will be trusted by default.
                    // Modules must only depend on the Celbridge.BaseLibrary project, and may not depend on other modules.
                    // Modules may use Nuget packages
                    var modules = new List<string>()
                    {
                        "Celbridge.DocumentEditors",
                        "Celbridge.Spreadsheet",
                        "Celbridge.Browser",
                    };
                    ModuleService.LoadModules(modules, services);
                })
            );
        MainWindow = builder.Window;

#if WINDOWS && !HAS_UNO
        // UNO-BUG: https://github.com/unoplatform/uno.resizetizer/issues/347
        MainWindow.SetWindowIcon();
#endif

        Host = builder.Build();

        // Setup the globally available helper for using the dependency injection framework.

        ServiceLocator.Initialize(Host.Services);

        var logger = Host.Services.GetRequiredService<ILogger<App>>();
        var environmentService = Host.Services.GetRequiredService<IAppEnvironment>();
        var environmentInfo = environmentService.GetEnvironmentInfo();
        logger.LogDebug(environmentInfo.ToString());

        // Resolve the activation service before the main page loads so it is subscribed for the
        // MainPageLoadedMessage that triggers the startup project open.
        var appActivationService = Host.Services.GetRequiredService<IAppActivationService>();

        // Check if the application was opened with a project file argument
#if WINDOWS
        var activatedEventArgs = Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().GetActivatedEventArgs();
        if (activatedEventArgs.Kind == Microsoft.Windows.AppLifecycle.ExtendedActivationKind.File)
        {
            var fileArgs = activatedEventArgs.Data as IFileActivatedEventArgs;
            if (fileArgs != null && fileArgs.Files.Any())
            {
                var storageFile = fileArgs.Files.FirstOrDefault() as StorageFile;
                if (storageFile != null)
                {
                    var projectFile = storageFile.Path;
                    logger.LogDebug($"Launched with project file: {projectFile}");
                    appActivationService.OnFilesActivated(new List<string> { projectFile });
                }
            }
        }
        else if (activatedEventArgs.Kind == Microsoft.Windows.AppLifecycle.ExtendedActivationKind.Launch)
        {
            // Windows activation passes the packaged head its arguments as a single string.
            var launchArgs = activatedEventArgs.Data as ILaunchActivatedEventArgs;
            var argumentText = launchArgs?.Arguments ?? string.Empty;
            var arguments = Celbridge.Utilities.WindowsCommandLine.Split(argumentText);
            ApplyTrustArgument(arguments);
            OpenCommandLineProject(arguments, appActivationService, logger);
        }
#else
        var arguments = Environment.GetCommandLineArgs()
            .Skip(1)
            .ToList();
        ApplyTrustArgument(arguments);
        OpenCommandLineProject(arguments, appActivationService, logger);

        // The macOS open-document handler is installed onto the app delegate class in Program.Main (before the
        // run loop, since macOS delivers the launch open event before this runs). Now that DI exists, wire the
        // routing callback and flush any file path that arrived during launch. Does nothing on the non-macOS
        // Skia heads.
        var activationLogger = Host.Services.GetRequiredService<Logging.ILogger<App>>();
        Celbridge.UserInterface.Platform.MacOSFileActivation.SetCallback(appActivationService.OnFilesActivated, activationLogger);
#endif
        await Task.CompletedTask;

        // Initialize the Core Services
        InitializeCoreServices();

        // Initialize loaded modules
        var moduleService = Host.Services.GetRequiredService<IModuleService>();
        var initializeResult = moduleService.InitializeModules();
        if (initializeResult.IsFailure)
        {
            // Log the error and attempt to continue
            var failure = Result.Fail("Failed to initialize modules")
                .WithErrors(initializeResult);
            logger.LogError(failure.DiagnosticReport);
        }

        // Do not repeat app initialization when the Window already has content,
        // just ensure that the window is active
        if (MainWindow.Content is not Grid rootGrid ||
            rootGrid.Name != "RootContainer")
        {
            // Create a Frame to act as the navigation context and navigate to the first page
            var rootFrame = new Frame();

            // Create a root container Grid to hold both the Frame and the PresentationToolbar overlay
            rootGrid = new Grid
            {
                Name = "RootContainer"
            };
            rootGrid.Children.Add(rootFrame);

            // Add the Presentation toolbar overlay (appears in Presentation mode). The control and its
            // pointer-tracking use only cross-platform APIs, so it runs on every head.
            _presentationToolbar = new PresentationToolbar();
            rootGrid.Children.Add(_presentationToolbar);

            // Track mouse movement for the Presentation toolbar
            rootGrid.PointerMoved += OnRootGrid_PointerMoved;

            // Place the grid in the current Window
            MainWindow.Content = rootGrid;

            // Set the title (visible in light mode)
            var localizer = Host.Services.GetRequiredService<IStringLocalizer>();
            var applicationNameString = localizer.GetString("ApplicationName");
            MainWindow.Title = localizer[applicationNameString];
        }

        // Get the Frame from the root grid
        var contentFrame = (MainWindow.Content as Grid)?.Children.OfType<Frame>().FirstOrDefault();

        // The Closing handler cannot wait for async work, so cancel the close and let the shell save the
        // project and then close the window.
        MainWindow.AppWindow.Closing += (sender, args) =>
        {
            var applicationShell = Host.Services.GetRequiredService<IApplicationShell>();
            if (applicationShell.IsReadyToClose)
            {
                return;
            }

            args.Cancel = true;
            _ = applicationShell.ExitApplicationAsync();
        };

        // Quit in the Dock and a logout skip the Closing event above. This runs the same exit for them. No-op
        // off macOS.
        var terminationLogger = Host.Services.GetRequiredService<Logging.ILogger<App>>();
        Celbridge.UserInterface.Platform.MacOSApplicationTermination.Install(
            () =>
            {
                var applicationShell = Host.Services.GetRequiredService<IApplicationShell>();
                if (applicationShell.IsReadyToClose)
                {
                    return null;
                }

                return applicationShell.ExitApplicationAsync();
            },
            terminationLogger);

        MainWindow.Closed += (s, e) =>
        {
            // Todo: This doesn't get called on Skia+Gtk at all on exit.
            // Ideally on all platforms we would stop executing commands as soon as the application starts exiting.
            // This callback is supposedly implemented in CoreApplication already but it doesn't seem to work.
            // If we get reports of crashes on exit then this is where I would start looking.
            // https://github.com/unoplatform/uno/pull/10001/files
            var commandService = Host.Services.GetRequiredService<ICommandService>() as CommandService;
            Guard.IsNotNull(commandService);
            commandService.StopExecution();

            // Clean up pooled WebView2 instances
            var webViewFactory = Host.Services.GetRequiredService<IWebViewFactory>();
            webViewFactory.Shutdown();

            // Flush any events that are still pending in the logger
            var appLogger = Host.Services.GetRequiredService<Logging.ILogger<App>>();
            appLogger.Shutdown();

            // Clean up mouse tracking
            if (MainWindow.Content is Grid grid)
            {
                grid.PointerMoved -= OnRootGrid_PointerMoved;
            }
        };

        if (contentFrame != null)
        {
            contentFrame.Loaded += (s, e) =>
            {
                // Initialize the user interface and page navigation services
                // We use the concrete classes here to avoid exposing the Initialize() methods in the public interface.
                var userInterfaceService = Host.Services.GetRequiredService<IUserInterfaceService>() as UserInterfaceService;
                Guard.IsNotNull(userInterfaceService);

                XamlRoot xamlRoot = contentFrame.XamlRoot!;
                Guard.IsNotNull(xamlRoot);

                var initResult = userInterfaceService.Initialize(MainWindow, xamlRoot);
                if (initResult.IsFailure)
                {
                    logger.LogError(initResult.DiagnosticReport);
                    // Do not start command execution if UI initialization fails
                    // Todo: Alert the user that the application could not start and to check the logs.
                    return;
                }

                // Start executing commands
                var commandService = Host.Services.GetRequiredService<ICommandService>() as CommandService;
                Guard.IsNotNull(commandService);
                commandService.StartExecution(MainWindow.DispatcherQueue);
            };

            if (contentFrame.Content == null)
            {
                // When the navigation stack isn't restored navigate to the first page,
                // configuring the new page by passing required information as a navigation
                // parameter
                contentFrame.Navigate(typeof(MainPage), args.Arguments);
            }
        }

        // Ensure the current window is active
        MainWindow.Activate();
    }

    public static void ConfigureServices(IServiceCollection services)
    {
        Server.ServiceConfiguration.ConfigureServices(services);
        Automation.ServiceConfiguration.ConfigureServices(services);
        Commands.ServiceConfiguration.ConfigureServices(services);
        Dependencies.ServiceConfiguration.ConfigureServices(services);
        FileSystem.ServiceConfiguration.ConfigureServices(services);
        Logging.ServiceConfiguration.ConfigureServices(services);
        Messaging.ServiceConfiguration.ConfigureServices(services);
        Modules.ServiceConfiguration.ConfigureServices(services);
        Projects.ServiceConfiguration.ConfigureServices(services);
        Settings.ServiceConfiguration.ConfigureServices(services);
        Tools.ServiceConfiguration.ConfigureServices(services);
        UserInterface.ServiceConfiguration.ConfigureServices(services);
        Utilities.ServiceConfiguration.ConfigureServices(services);
        WebHost.ServiceConfiguration.ConfigureServices(services);
        Workspace.ServiceConfiguration.ConfigureServices(services);
    }

    // A release build ignores the argument. So only a Debug build can open a project as trusted without asking.
    private void ApplyTrustArgument(IReadOnlyList<string> arguments)
    {
#if DEBUG
        if (arguments.Contains(ProjectConstants.AssumeTrustedArgument))
        {
            var projectService = Host!.Services.GetRequiredService<IProjectService>();
            projectService.AssumeTrusted();
        }
#endif
    }

    // Opens the first argument that has the project file extension. A relative path is taken relative to the
    // working folder, and every other argument is ignored.
    private static void OpenCommandLineProject(
        IReadOnlyList<string> arguments,
        IAppActivationService appActivationService,
        ILogger logger)
    {
        var projectFile = ProjectFileHelper.FindProjectFile(arguments, Environment.CurrentDirectory);
        if (projectFile is null)
        {
            return;
        }

        logger.LogDebug($"Launched with project file on the command line: {projectFile}");
        appActivationService.OnFilesActivated(new List<string> { projectFile });
    }

    private void InitializeCoreServices()
    {
        Tools.ServiceConfiguration.Initialize();
        UserInterface.ServiceConfiguration.Initialize();
        WebHost.ServiceConfiguration.Initialize();
        Workspace.ServiceConfiguration.Initialize();
    }

    private void OnUnhandledException(object sender, System.UnhandledExceptionEventArgs e)
    {
        HandleException(e.ExceptionObject as Exception);
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        HandleException(e.Exception);
        // e.SetObserved(); // prevent the crash
    }

    private void OnAppUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        HandleException(e.Exception);
        // e.Handled = true; //  // prevent the crash
    }

    private void HandleException(Exception? exception)
    {
        if (Host is null)
        {
            return;
        }

        var logger = Host.Services.GetRequiredService<ILogger<App>>();
        logger.LogError(exception, "An unhandled exception occurred");
    }

    private void OnRootGrid_PointerMoved(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (_presentationToolbar != null && MainWindow?.Content != null)
        {
            var position = e.GetCurrentPoint(MainWindow.Content).Position;
            _presentationToolbar.OnPointerMoved(position.Y);
        }
    }


    /// <summary>
    /// Set an environment variable for where the application log file should be created.
    /// This allows us to easily share the value with both NLog and with Python host child processes.
    /// Also deletes the oldest log files, since each run adds one.
    /// </summary>
    private static void SetupLoggingEnvironment()
    {
        // AppEnvironment is dependency-free, so it can be used here before the host and DI are built.
        // Reusing it keeps the log folder aligned with every other Celbridge data folder, which is
        // namespaced under a Celbridge subfolder on the Skia heads' shared local data location.
        var localDataPath = new Celbridge.Utilities.Platform.AppEnvironment().LocalApplicationDataFolderPath;

        // The launch time in UTC, matching the timestamp in a report file name. A local time would
        // repeat an hour at every daylight saving change, so two runs could claim the same file.
        var currentProcess = System.Diagnostics.Process.GetCurrentProcess();
        var timestamp = Celbridge.Utilities.FileTimestamp.Compose(currentProcess.StartTime);

        // The timestamp resolves to a second, so two instances started within one interleave their lines
        // into one file and corrupt both. The process id separates them, and names which wrote which.
        // Retention orders by name, and the fixed width timestamp still leads.
        var logFolderPath = System.IO.Path.Combine(localDataPath, "Logs");
        var logFileName = $"celbridge_{timestamp}_{currentProcess.Id}.log";
        var logFilePath = System.IO.Path.Combine(logFolderPath, logFileName);

        Environment.SetEnvironmentVariable("CELBRIDGE_LOG_FILE", logFilePath);

        Celbridge.Logging.LogFileRetention.DeleteOldLogFiles(logFolderPath, logFilePath, RetainedLogFileCount);
    }
}

