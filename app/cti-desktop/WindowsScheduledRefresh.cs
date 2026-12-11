using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32;

namespace CtiDesktop;

[SupportedOSPlatform("windows")]
internal sealed class WindowsScheduledRefresh
{
    private const string PreferenceKey = @"Software\Emecworks\CTI Desktop";
    private const string PreferenceValue = "BackgroundRefresh";
    private const string WorkerArgument = "--background-refresh";
    private readonly string executable;
    private readonly string name;
    private readonly string sid;

    private WindowsScheduledRefresh(string executable, string nameSuffix = "")
    {
        using var user = WindowsIdentity.GetCurrent();
        sid = user.User?.Value ?? throw new InvalidOperationException("No Windows user SID.");
        name = $"Emecworks CTI RSS - {sid}{nameSuffix}";
        this.executable = executable;
    }

    internal static bool IsInstalledApp()
    {
        var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "Emecworks", "CTI", "CtiDesktop.exe");
        return string.Equals(Environment.ProcessPath, expected, StringComparison.OrdinalIgnoreCase);
    }

    internal static WindowsScheduledRefresh ForInstalledApp()
    {
        if (!IsInstalledApp()) throw new InvalidOperationException("The user-installed Windows app is required.");
        return new WindowsScheduledRefresh(Environment.ProcessPath!);
    }

    // COM, no password, elevated token, or service registration.
    private static dynamic Connect()
    {
        var type = Type.GetTypeFromProgID("Schedule.Service") ?? throw new InvalidOperationException("Task Scheduler is unavailable.");
        dynamic service = Activator.CreateInstance(type) ?? throw new InvalidOperationException("Task Scheduler is unavailable.");
        service.Connect();
        return service;
    }

    private dynamic? Existing(dynamic root)
    {
        try
        {
            dynamic task = root.GetTask(name);
            dynamic actions = task.Definition.Actions;
            if ((int)actions.Count != 1 || (int)actions.Item(1).Type != 0
                || !string.Equals((string)actions.Item(1).Path, executable, StringComparison.OrdinalIgnoreCase)
                || !string.Equals((string)actions.Item(1).Arguments, WorkerArgument, StringComparison.Ordinal))
                throw new InvalidOperationException("A different task already owns this name.");
            return task;
        }
        catch (FileNotFoundException) { return null; } // COM maps ERROR_FILE_NOT_FOUND to this on .NET.
        catch (COMException ex) when (ex.HResult == unchecked((int)0x80070002)) { return null; }
    }

    internal bool IsEnabled()
    {
        dynamic service = Connect();
        dynamic root = service.GetFolder(@"\");
        dynamic? task = Existing(root);
        return task is not null && (bool)task.Enabled;
    }

    internal void SetPreference(bool enabled)
    {
        if (enabled) Register(enabled: true);
        else Remove();
        using var key = Registry.CurrentUser.CreateSubKey(PreferenceKey, writable: true);
        key.SetValue(PreferenceValue, enabled ? 1 : 0, RegistryValueKind.DWord);
    }

    private void Register(bool enabled)
    {
        dynamic service = Connect();
        dynamic root = service.GetFolder(@"\");
        _ = Existing(root); // Never replace a foreign task.
        dynamic definition = service.NewTask(0);
        definition.RegistrationInfo.Description =
            "CTI Desktop: checks enabled daily RSS sources without opening a window, then exits. Change it in CTI Settings.";
        definition.Principal.UserId = sid;
        definition.Principal.LogonType = 3; // Interactive token
        definition.Principal.RunLevel = 0; // Least privilege
        definition.Settings.Enabled = enabled;
        definition.Settings.MultipleInstances = 2; // Ignore a new invocation if still running.
        definition.Settings.WakeToRun = false;
        definition.Settings.DisallowStartIfOnBatteries = true;
        definition.Settings.StopIfGoingOnBatteries = false;
        definition.Settings.RunOnlyIfNetworkAvailable = true;
        definition.Settings.ExecutionTimeLimit = "PT6M";

        dynamic logon = definition.Triggers.Create(9);
        logon.UserId = sid;
        logon.Delay = "PT1M";
        logon.Enabled = true;
        dynamic retryWindow = definition.Triggers.Create(2); // Daily trigger with sparse due checks.
        retryWindow.StartBoundary = DateTime.Today.AddHours(8).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        retryWindow.DaysInterval = 1;
        retryWindow.Repetition.Interval = "PT4H";
        retryWindow.Repetition.Duration = "P1D";
        retryWindow.Enabled = true;

        dynamic action = definition.Actions.Create(0);
        action.Path = executable;
        action.Arguments = WorkerArgument;
        action.WorkingDirectory = Path.GetDirectoryName(executable)!;
        // Create/update with registration triggers inhibited; setup does not start collection.
        root.RegisterTaskDefinition(name, definition, 6 | 32, sid, null, 3, null);
    }

    internal void Remove()
    {
        dynamic service = Connect();
        dynamic root = service.GetFolder(@"\");
        dynamic? task = Existing(root);
        if (task is null) return;
        task.Enabled = false;
        // Cancel only the background process of this app, never the open desktop window.
        if ((int)task.State == 4) task.Stop(0);
        root.DeleteTask(name, 0);
    }

    internal static bool IsExpectedFailure(Exception ex) => ex is COMException
        or IOException or UnauthorizedAccessException or InvalidOperationException
        or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException;

    internal static int VerifyScheduler()
    {
        var test = new WindowsScheduledRefresh(Environment.ProcessPath!, $" - Test {Guid.NewGuid():N}");
        try
        {
            test.Register(enabled: false); // A disposable disabled task cannot fetch from the real archive.
            dynamic service = Connect();
            dynamic root = service.GetFolder(@"\");
            dynamic? task = test.Existing(root);
            if (task is null || (bool)task.Enabled || (int)task.Definition.Triggers.Count != 2
                || (bool)task.Definition.Settings.WakeToRun || !(bool)task.Definition.Settings.DisallowStartIfOnBatteries)
                return 1;
            task.Enabled = true;
            if (!test.IsEnabled()) return 1;
            test.Remove();
            return test.Existing(root) is null ? 0 : 1;
        }
        catch (Exception ex) when (IsExpectedFailure(ex))
        {
            Console.Error.WriteLine($"Windows Scheduler check failed: {ex.GetType().Name} (0x{ex.HResult:X8}).");
            return 1;
        }
        finally
        {
            try { test.Remove(); }
            catch (Exception ex) when (IsExpectedFailure(ex)) { }
        }
    }
}
