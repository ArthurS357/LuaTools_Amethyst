using System.Diagnostics;
using System.IO;
using AwesomeAssertions;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// The two checks CI adds on top of build and test. The vulnerability one is a script of our own, because
/// <c>dotnet list package --vulnerable</c> exits 0 with advisories in its report; it is run here against
/// saved reports.
/// </summary>
public sealed class BuildWorkflowTests
{
    private static string[] Workflow()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LuaToolsGui.sln"))) dir = dir.Parent;
        return File.ReadAllLines(Path.Combine(dir!.FullName, ".github", "workflows", "build.yml"));
    }

    private static string VulnerabilityScript()
    {
        var step = Workflow().SkipWhile(l => l.Trim() != "- name: Check for vulnerable packages");
        return string.Join('\n', step.SkipWhile(l => l.Trim() != "run: |").Skip(1)
            .TakeWhile(l => l.StartsWith("          ", StringComparison.Ordinal)));
    }

    [Fact]
    public void Ci_checks_formatting_without_rewriting_anything() =>
        Workflow().Should().Contain("        run: dotnet format LuaToolsGui.sln --verify-no-changes --no-restore");

    private const string Clean = """{"version":1,"projects":[{"path":"a.csproj"}]}""";
    private const string Vulnerable = """
        {"version":1,"projects":[{"path":"a.csproj","frameworks":[{"framework":"net10.0","topLevelPackages":[
          {"id":"Newtonsoft.Json","resolvedVersion":"9.0.1","vulnerabilities":[{"severity":"High"}]}]}]}]}
        """;
    private const string AuditFailed = """{"version":1,"problems":[{"level":"error","text":"x"}],"projects":[]}""";

    [Theory]
    [InlineData(Clean, 0, 0)]
    [InlineData(Vulnerable, 0, 1)]
    [InlineData(AuditFailed, 0, 1)]
    [InlineData("error: could not reach the source", 0, 1)]
    [InlineData(Clean, 1, 1)] // dotnet itself failed
    public async Task The_vulnerability_step_fails_unless_the_report_is_clean(string report, int dotnetExit, int expected)
    {
        string dir = Path.Combine(Path.GetTempPath(), "luatools-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string saved = Path.Combine(dir, "report.json");
            File.WriteAllText(saved, report);
            string script = Path.Combine(dir, "step.ps1");
            // A function wins over dotnet.exe, so the step reads the saved report instead of the network.
            File.WriteAllText(script,
                $"function dotnet {{ $global:LASTEXITCODE = {dotnetExit}; Get-Content -LiteralPath '{saved}' }}\n"
                + VulnerabilityScript());

            using var shell = Process.Start(new ProcessStartInfo("powershell.exe",
                $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{script}\"")
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true })!;
            var output = shell.StandardOutput.ReadToEndAsync();
            var errors = shell.StandardError.ReadToEndAsync();
            await shell.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(1));

            shell.ExitCode.Should().Be(expected, "{0}{1}", await output, await errors);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch { /* best effort */ } }
    }
}
