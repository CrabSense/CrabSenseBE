using FluentAssertions;

namespace CrabSenseBE.UnitTests.Api;

public sealed class DeploymentSafetyTests
{
    [Fact]
    public void ProductionDeploy_IsGatedByCi_AndDoesNotEnableDevelopment()
    {
        var root = RepositoryRoot();
        var workflow = File.ReadAllText(
            Path.Combine(root, ".github", "workflows", "deploy-vps.yml"));

        workflow.Should().Contain("workflow_run:");
        workflow.Should().Contain("github.event.workflow_run.conclusion == 'success'");
        workflow.Should().Contain("ASPNETCORE_ENVIRONMENT=Production");
        workflow.Should().NotContain("ASPNETCORE_ENVIRONMENT=Development");
        workflow.Should().NotContain("pg_dump");
        workflow.Should().Contain("migrations bundle");
        workflow.Should().Contain("restoring previous application package");
        workflow.Should().NotContain("vars.EDGE_PROTOCOL_V2_READY == 'true'");
        workflow.Should().Contain("Environment=EdgeSync__ControlDisabled=true");
        workflow.Should().Contain("Environment=RasAutomation__FirmwareInterlockVerified=false");
        workflow.Should().Contain("/health/edge-control");
        workflow.Should().Contain("/opt/crabsense-api.previous/.hardware-control-disabled");
        workflow.Should().Contain("/opt/crabsense-api.previous/.edge-protocol-v2");
        workflow.Should().Contain("Protocol-1 application rollback is unsafe");
    }

    [Fact]
    public void ProductionDeploy_UsesExactMain_PersistentMedia_AndSchemaMatchedRollback()
    {
        var workflow = File.ReadAllText(Path.Combine(RepositoryRoot(), ".github", "workflows", "deploy-vps.yml"));
        workflow.Should().Contain("run.event === 'push' && run.head_branch === 'main'");
        workflow.Should().Contain("latest?.status === 'completed' && latest.conclusion === 'success'");
        workflow.Should().Contain("Refusing stale or non-main deployment");
        workflow.Should().Contain("/var/lib/crabsense/media-storage");
        workflow.Should().Contain("cmp -s /opt/crabsense-api.previous/.schema-migration");
        workflow.Should().Contain("MIGRATION_STARTED=true");
        workflow.Should().Contain("systemctl stop crabsense-api");
        workflow.IndexOf("systemctl stop crabsense-api", StringComparison.Ordinal)
            .Should().BeLessThan(workflow.IndexOf("MIGRATION_STARTED=true", StringComparison.Ordinal));
        workflow.Should().NotContain("./efbundle --connection");
    }

    [Fact]
    public void Deployment_TransfersArchiveThroughPrivateStaging_AndRetainsSecretPermissions()
    {
        var workflow = File.ReadAllText(Path.Combine(RepositoryRoot(), ".github", "workflows", "deploy-vps.yml"));
        workflow.Should().Contain("mkdir -m 700");
        workflow.Should().Contain("chmod 644 crabsense-api.tar.gz");
        workflow.Should().Contain("tar_tmp_path:");
        workflow.Should().Contain("chmod 600 \"$STAGING/crabsense-api.tar.gz\"");
        workflow.Should().Contain("chmod 600 ./publish/appsettings.Local.json");
        workflow.Should().Contain("steps.prepare_vps.outcome == 'success'");
        workflow.Should().Contain("Remove runner package and secrets");
        workflow.Should().NotContain("target: \"/tmp/\"");
        workflow.IndexOf("Prepare private VPS staging directory", StringComparison.Ordinal)
            .Should().BeLessThan(workflow.IndexOf("Upload package to VPS", StringComparison.Ordinal));
    }


[Fact]
public void DevBootstrap_RemainsDevelopmentOnly()
{
    var root = RepositoryRoot();

    var program = File.ReadAllText(
        Path.Combine(
            root,
            "src",
            "CrabSenseBE.Api",
            "Program.cs"));

    var bootstrap = File.ReadAllText(
        Path.Combine(
            root,
            "src",
            "CrabSenseBE.Api",
            "DevDbBootstrap.cs"));

    var normalizedProgram =
        System.Text.RegularExpressions.Regex.Replace(
            program,
            @"\s+",
            string.Empty);

    normalizedProgram.Should().Contain(
        "if(app.Environment.IsDevelopment()"
        + "&&app.Configuration.GetValue("
        + "\"Database:Bootstrap:Enabled\",false))"
        + "{awaitDevDbBootstrap.InitializeAsync(app);}");

    var normalizedBootstrap =
        System.Text.RegularExpressions.Regex.Replace(
            bootstrap,
            @"\s+",
            string.Empty);

    normalizedBootstrap.Should().Contain(
        "if(!app.Environment.IsDevelopment())"
        + "{thrownewInvalidOperationException(");

    normalizedBootstrap.Should().Contain(
        "if(!app.Configuration.GetValue("
        + "\"Database:Bootstrap:Enabled\",false))"
        + "{return;}");
}


    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "CrabSenseBE.sln")))
            directory = directory.Parent;
        return directory?.FullName
               ?? throw new DirectoryNotFoundException("CrabSenseBE repository root not found.");
    }
}
