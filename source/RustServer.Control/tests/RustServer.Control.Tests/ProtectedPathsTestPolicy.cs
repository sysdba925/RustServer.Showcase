namespace RustServer.Control.Tests;

/// <summary>Only test fixtures use this concrete policy; production requires the external file.</summary>
internal static class ProtectedPathsTestPolicy
{
    public static string Create(string directory)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "protected-paths.json");
        File.WriteAllText(path, """
            {
              "version": 1,
              "rules": [
                { "path": "server/", "action": "deny-rust" },
                { "path": "oxide/", "action": "deny-rust" },
                { "path": "cfg/", "action": "merge-preserve-existing" },
                { "path": "cfg/ai/", "action": "replace-from-rust" }
              ]
            }
            """);
        return path;
    }
}
