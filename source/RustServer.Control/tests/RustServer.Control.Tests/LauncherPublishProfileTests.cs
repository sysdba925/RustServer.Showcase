using System.Xml.Linq;

namespace RustServer.Control.Tests;

public sealed class LauncherPublishProfileTests
{
    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public void GitHubReleaseHooksRunForCliAndVisualStudio(string channel)
    {
        var profile = XDocument.Load(FindProfile(channel));
        var resolve = Assert.Single(
            profile.Descendants("Target"),
            target => (string?)target.Attribute("Name") == $"Resolve{channel}ReleaseVersion");
        var publish = Assert.Single(
            profile.Descendants("Target"),
            target => (string?)target.Attribute("Name") == $"Publish{channel}GitHubRelease");
        var buildApi = Assert.Single(profile.Descendants("Target"),
            target => (string?)target.Attribute("Name") == "BuildApiForPublish");
        var visualStudio = Assert.Single(profile.Descendants("Target"),
            target => (string?)target.Attribute("Name") == "PublishFromVisualStudio");

        Assert.Contains("Build", SplitTargets(visualStudio, "AfterTargets"));
        Assert.Contains("_IsPublishing", (string?)visualStudio.Attribute("Condition"));
        Assert.Contains(visualStudio.Elements("MSBuild"), task =>
            (string?)task.Attribute("Targets") == "Publish");

        Assert.Contains("ResolveProjectReferences", SplitTargets(buildApi, "BeforeTargets"));
        Assert.Contains("BuildProjectReferences", (string?)buildApi.Attribute("Condition"));
        Assert.Contains(buildApi.Elements("MSBuild"), task =>
            ((string?)task.Attribute("Properties"))?.Contains("BuildProjectReferences=true") == true);

        Assert.Contains("GetAssemblyVersion", SplitTargets(resolve, "BeforeTargets"));
        Assert.Contains("PublishOnly", SplitTargets(resolve, "BeforeTargets"));
        Assert.Contains("Publish", SplitTargets(publish, "AfterTargets"));
        Assert.Contains("PublishOnly", SplitTargets(publish, "AfterTargets"));

        Assert.Contains(
            publish.Elements("Exec"),
            command => ((string?)command.Attribute("Command"))?.Contains(
                "scripts\\publish.ps1", StringComparison.OrdinalIgnoreCase) == true);
    }

    private static string[] SplitTargets(XElement target, string attribute) =>
        ((string?)target.Attribute(attribute) ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string FindProfile(string channel)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            var path = Path.Combine(
                directory.FullName, "src", "RustServer.Control.Launcher",
                "Properties", "PublishProfiles", channel + ".pubxml");

            if (File.Exists(path))
            {
                return path;
            }
        }

        throw new FileNotFoundException($"Cannot locate {channel}.pubxml from test directory.");
    }
}
