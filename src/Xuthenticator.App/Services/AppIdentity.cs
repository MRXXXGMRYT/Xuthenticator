namespace Xuthenticator.App.Services;

/// <summary>
/// Identity of the running build flavor. Normal builds use "Xuthenticator"; builds compiled with the
/// TEST_BUILD define (MSBuild TestBuild=true) use a separate executable name, data folder, single-instance
/// names and startup registry value so a test build and the actual build can run side by side without
/// sharing a vault, mutex or launch-at-sign-in entry.
/// </summary>
public static class AppIdentity
{
#if TEST_BUILD
    public const bool IsTestBuild = true;
    public const string Name = "XuthenticatorTest";
    public const string DisplayName = "Xuthenticator Test";
    public const string DataDirectoryName = "XuthenticatorTest";
    public const string MutexName = "Xuthenticator.Test.SingleInstance";
    public const string ActivateEventName = "Xuthenticator.Test.Activate";
    public const string ExitEventName = "Xuthenticator.Test.Exit";
    public const string DataDirEnvVar = "XUTHENTICATOR_TEST_DATA_DIR";
    public const string StartupValueName = "XuthenticatorTest";
#else
    public const bool IsTestBuild = false;
    public const string Name = "Xuthenticator";
    public const string DisplayName = "Xuthenticator";
    public const string DataDirectoryName = "Xuthenticator";
    public const string MutexName = "Xuthenticator.SingleInstance";
    public const string ActivateEventName = "Xuthenticator.Activate";
    public const string ExitEventName = "Xuthenticator.Exit";
    public const string DataDirEnvVar = "XUTHENTICATOR_DATA_DIR";
    public const string StartupValueName = "Xuthenticator";
#endif
}
