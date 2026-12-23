namespace PadForge.Infrastructure.Persistence;

public static class DistributionPaths
{
    public static bool IsDevelopmentLayout(string baseDirectory)
    {
        var current = new DirectoryInfo(baseDirectory);
        for (var i = 0; i < 6 && current is not null; i++)
        {
            if (File.Exists(Path.Combine(current.FullName, "PadForge.slnx")))
            {
                return true;
            }

            current = current.Parent;
        }

        return false;
    }

    public static string? ResolveSeedProfilesDirectory(string baseDirectory)
    {
        var directSeed = Path.Combine(baseDirectory, "seed-profiles");
        if (Directory.Exists(directSeed))
        {
            return directSeed;
        }

        var directProfiles = Path.Combine(baseDirectory, "profiles");
        if (Directory.Exists(directProfiles))
        {
            return directProfiles;
        }

        var current = new DirectoryInfo(baseDirectory);
        for (var i = 0; i < 6 && current is not null; i++)
        {
            var candidate = Path.Combine(current.FullName, "profiles");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        return null;
    }

    public static string ResolveMutableProfilesDirectory(string baseDirectory, string localAppDataDirectory)
    {
        if (IsDevelopmentLayout(baseDirectory))
        {
            var current = new DirectoryInfo(baseDirectory);
            for (var i = 0; i < 6 && current is not null; i++)
            {
                var repoProfiles = Path.Combine(current.FullName, "profiles");
                if (Directory.Exists(repoProfiles))
                {
                    return repoProfiles;
                }

                current = current.Parent;
            }
        }

        var mutableDir = Path.Combine(localAppDataDirectory, "PADFORGE-IO", "profiles");
        Directory.CreateDirectory(mutableDir);
        CopyMissingSeedProfiles(ResolveSeedProfilesDirectory(baseDirectory), mutableDir);
        return mutableDir;
    }

    public static void CopyMissingSeedProfiles(string? seedDirectory, string destinationDirectory)
    {
        if (string.IsNullOrWhiteSpace(seedDirectory) || !Directory.Exists(seedDirectory))
        {
            return;
        }

        if (string.Equals(Path.GetFullPath(seedDirectory), Path.GetFullPath(destinationDirectory), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Directory.CreateDirectory(destinationDirectory);
        foreach (var file in Directory.GetFiles(seedDirectory, "*.json"))
        {
            var target = Path.Combine(destinationDirectory, Path.GetFileName(file));
            if (!File.Exists(target))
            {
                File.Copy(file, target, overwrite: false);
            }
        }
    }

    public static string? ResolveIsolationProbePath(string baseDirectory)
    {
        var publishedNested = Path.Combine(baseDirectory, "tools", "PadForge.IsolationProbe", "PadForge.IsolationProbe.exe");
        if (File.Exists(publishedNested))
        {
            return publishedNested;
        }

        var publishedSibling = Path.Combine(baseDirectory, "PadForge.IsolationProbe.exe");
        if (File.Exists(publishedSibling))
        {
            return publishedSibling;
        }

        var current = new DirectoryInfo(baseDirectory);
        for (var i = 0; i < 6 && current is not null; i++)
        {
            var candidate = Path.Combine(current.FullName, "tools", "PadForge.IsolationProbe", "bin", "Release", "net10.0-windows", "PadForge.IsolationProbe.exe");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        return null;
    }
}
