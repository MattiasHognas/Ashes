using System.Reflection;
using System.Runtime.InteropServices;

namespace Ashes.Backend.Llvm.Interop;

/// <summary>
/// Decides which LLVM native library the backend loads. The only library accepted is the one deployed with the
/// compiler: <c>libLLVM.so</c> (Linux) or <c>libLLVM.dll</c> (Windows) beside the application, at the version
/// the compiler was built for (<c>LlvmVersion</c> assembly metadata, stamped from <c>Directory.Build.props</c>).
/// The default probing of the runtime is never consulted, because it ends in the operating system's own search
/// and so loads whatever LLVM the machine happens to have installed.
/// </summary>
internal static class LlvmLibraryResolver
{
    internal const string LibraryName = "libLLVM";

    private const string VersionMetadataKey = "LlvmVersion";
    private const string ProvisionCommand = "bash scripts/download-llvm-native.sh";

    private static int _registered;

    internal readonly record struct Location(string? Path, string? Error);

    /// <summary>Installs the resolver for the backend assembly. Safe to call from any number of threads.</summary>
    internal static void Register()
    {
        if (Interlocked.Exchange(ref _registered, 1) == 0)
        {
            NativeLibrary.SetDllImportResolver(typeof(LlvmLibraryResolver).Assembly, Resolve);
        }
    }

    internal static string LibraryFileName(bool isWindows)
    {
        return isWindows ? "libLLVM.dll" : "libLLVM.so";
    }

    /// <summary>
    /// Picks the library file: the first of <paramref name="deploymentDirectories"/> that holds
    /// <paramref name="fileName"/>. The first directory is the application's own and is the one an error names.
    /// </summary>
    internal static Location Locate(IReadOnlyList<string> deploymentDirectories, string fileName, Func<string, bool> fileExists)
    {
        if (deploymentDirectories.Count == 0)
        {
            return new Location(null, $"LLVM native library '{fileName}' cannot be located: the application directory is unknown. The compiler loads LLVM only from beside its own executable.");
        }

        foreach (string directory in deploymentDirectories)
        {
            string candidate = Path.Combine(directory, fileName);
            if (fileExists(candidate))
            {
                return new Location(candidate, null);
            }
        }

        string expected = Path.Combine(deploymentDirectories[0], fileName);
        return new Location(
            null,
            $"LLVM native library not found at '{expected}'. The compiler loads LLVM only from beside its own executable and never from the system's library directories. Provision it with '{ProvisionCommand}' and rebuild, or restore the file that shipped with the compiler.");
    }

    /// <summary>Null when the loaded library is the pinned version, otherwise the error to report.</summary>
    internal static string? CheckVersion(string expectedVersion, uint major, uint minor, uint patch, string libraryPath)
    {
        string loadedVersion = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{major}.{minor}.{patch}");
        if (string.Equals(loadedVersion, expectedVersion, StringComparison.Ordinal))
        {
            return null;
        }

        return $"LLVM native library '{libraryPath}' is version {loadedVersion}, but this compiler was built for LLVM {expectedVersion}. Provision the pinned version with '{ProvisionCommand}' and rebuild.";
    }

    /// <summary>
    /// The directories the compiler's own deployment consists of: the application directory, and for a
    /// single-file application also the directories its bundled native libraries are extracted to.
    /// </summary>
    internal static IReadOnlyList<string> DeploymentDirectories(string baseDirectory, bool isSingleFile, string? nativeSearchDirectories)
    {
        List<string> directories = [];
        if (!string.IsNullOrEmpty(baseDirectory))
        {
            directories.Add(baseDirectory);
        }

        if (isSingleFile && !string.IsNullOrEmpty(nativeSearchDirectories))
        {
            foreach (string directory in nativeSearchDirectories.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!directories.Contains(directory, StringComparer.Ordinal))
                {
                    directories.Add(directory);
                }
            }
        }

        return directories;
    }

    private static nint Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, LibraryName, StringComparison.Ordinal))
        {
            return 0;
        }

        IReadOnlyList<string> directories = DeploymentDirectories(
            AppContext.BaseDirectory,
            isSingleFile: string.IsNullOrEmpty(GetAssemblyLocation(assembly)),
            AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string);
        Location location = Locate(directories, LibraryFileName(OperatingSystem.IsWindows()), File.Exists);
        if (location.Path is null)
        {
            throw new DllNotFoundException(location.Error);
        }

        nint handle = NativeLibrary.Load(location.Path);
        string? versionError = CheckVersion(ExpectedVersion(assembly), handle, location.Path);
        if (versionError is not null)
        {
            NativeLibrary.Free(handle);
            throw new DllNotFoundException(versionError);
        }

        return handle;
    }

    private static unsafe string? CheckVersion(string expectedVersion, nint handle, string libraryPath)
    {
        if (!NativeLibrary.TryGetExport(handle, "LLVMGetVersion", out nint getVersion))
        {
            return $"LLVM native library '{libraryPath}' does not export LLVMGetVersion, so it is not LLVM {expectedVersion}, the version this compiler was built for. Provision the pinned version with '{ProvisionCommand}' and rebuild.";
        }

        uint major = 0;
        uint minor = 0;
        uint patch = 0;
        ((delegate* unmanaged[Cdecl]<uint*, uint*, uint*, void>)getVersion)(&major, &minor, &patch);
        return CheckVersion(expectedVersion, major, minor, patch, libraryPath);
    }

    private static string ExpectedVersion(Assembly assembly)
    {
        foreach (AssemblyMetadataAttribute attribute in assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (string.Equals(attribute.Key, VersionMetadataKey, StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(attribute.Value))
            {
                return attribute.Value;
            }
        }

        throw new InvalidOperationException($"Missing {VersionMetadataKey} assembly metadata on Ashes.Backend.");
    }

    // An empty location is how an assembly embedded in a single-file application reports itself.
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage(
        "SingleFile",
        "IL3000:Avoid accessing Assembly file path when publishing as a single file",
        Justification = "The empty location of a single-file application is the answer being asked for.")]
    private static string GetAssemblyLocation(Assembly assembly) => assembly.Location;
}
