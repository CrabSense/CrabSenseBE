using System.Runtime.CompilerServices;

namespace CrabSenseBE.UnitTests;

/// <summary>
/// Preserves legacy unscoped service tests while
/// production authorization remains fail-closed.
///
/// This configuration belongs exclusively to
/// the unit test assembly.
/// </summary>
internal static class TestAuthorizationConfiguration
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        AppContext.SetSwitch(
            "CrabSense.Authorization.AllowUnscopedTestExecution",
            true);
    }
}
