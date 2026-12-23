using System.Security.Cryptography;

namespace Looah.Conformance.Tests;

/// <summary>The official suite is vendored byte for byte (testing R3): its files are the ones SHA256SUMS lists.</summary>
public sealed class SuiteManifestTests
{
    // Beside the archive's files; everything else must be in the manifest.
    private static readonly string[] Ours = ["LICENSE", "README.md", "SHA256SUMS"];

    [Fact]
    public void The_vendored_files_are_the_archives() => Assert.Empty(Problems(OfficialSuite.Root));

    [Fact]
    public void A_changed_missing_or_added_file_is_named()
    {
        var copy = Directory.CreateTempSubdirectory("looah-manifest-").FullName;
        try
        {
            foreach (var file in Files(OfficialSuite.Root))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(copy, file))!);
                File.Copy(Path.Combine(OfficialSuite.Root, file), Path.Combine(copy, file));
            }

            Assert.Empty(Problems(copy));

            var sort = Path.Combine(copy, "sort.lua");
            var bytes = File.ReadAllBytes(sort);
            bytes[100] ^= 1;
            File.WriteAllBytes(sort, bytes);
            Assert.Equal(["sort.lua: changed"], Problems(copy));

            File.Delete(Path.Combine(copy, "etc", "ltests.h"));
            File.WriteAllText(Path.Combine(copy, "libs", "new.lua"), "");
            Assert.Equal(["etc/ltests.h: missing", "libs/new.lua: not in the manifest", "sort.lua: changed"], Problems(copy));
        }
        finally
        {
            Directory.Delete(copy, recursive: true);
        }
    }

    // What differs between the directory and its manifest, in sha256sum's format: "<hash>  <path>".
    private static string[] Problems(string root)
    {
        var listed = File.ReadLines(Path.Combine(root, "SHA256SUMS"))
            .Select(line => line.Split("  ", 2))
            .ToDictionary(fields => fields[1], fields => fields[0]);
        var found = Files(root).Except(Ours).ToHashSet();
        Assert.Equal(32, listed.Count);
        return
        [
            .. listed.Keys.Union(found).Order(StringComparer.Ordinal)
                .Select(file => !found.Contains(file) ? file + ": missing"
                    : !listed.TryGetValue(file, out var hash) ? file + ": not in the manifest"
                    : hash != Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(root, file)))) ? file + ": changed"
                    : null)
                .OfType<string>(),
        ];
    }

    private static IEnumerable<string> Files(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'));
}
