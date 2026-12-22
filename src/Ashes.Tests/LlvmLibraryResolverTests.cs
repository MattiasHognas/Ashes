using System.Reflection;
using Ashes.Backend.Llvm.Interop;
using Shouldly;

namespace Ashes.Tests;

public sealed class LlvmLibraryResolverTests
{
    private static readonly string AppDirectory = Path.Combine(Path.GetTempPath(), "ashes-app");
    private static readonly string ExtractionDirectory = Path.Combine(Path.GetTempPath(), "ashes-extracted");

    [Test]
    public void Library_file_name_should_follow_the_host_operating_system()
    {
        LlvmLibraryResolver.LibraryFileName(isWindows: false).ShouldBe("libLLVM.so");
        LlvmLibraryResolver.LibraryFileName(isWindows: true).ShouldBe("libLLVM.dll");
    }

    [Test]
    public void Locate_should_return_the_library_beside_the_application()
    {
        string expected = Path.Combine(AppDirectory, "libLLVM.so");

        LlvmLibraryResolver.Location location = LlvmLibraryResolver.Locate([AppDirectory], "libLLVM.so", path => string.Equals(path, expected, StringComparison.Ordinal));

        location.Path.ShouldBe(expected);
        location.Error.ShouldBeNull();
    }

    [Test]
    public void Locate_should_refuse_when_the_application_directory_has_no_library()
    {
        List<string> probed = [];

        LlvmLibraryResolver.Location location = LlvmLibraryResolver.Locate(
            [AppDirectory],
            "libLLVM.so",
            path =>
            {
                probed.Add(path);
                return false;
            });

        location.Path.ShouldBeNull();
        location.Error.ShouldNotBeNull();
        location.Error.ShouldContain(Path.Combine(AppDirectory, "libLLVM.so"));
        location.Error.ShouldContain("bash scripts/download-llvm-native.sh");
        probed.ShouldBe([Path.Combine(AppDirectory, "libLLVM.so")]);
    }

    [Test]
    public void Locate_should_never_probe_outside_the_given_directories()
    {
        List<string> probed = [];

        LlvmLibraryResolver.Locate(
            [AppDirectory, ExtractionDirectory],
            "libLLVM.so",
            path =>
            {
                probed.Add(path);
                return false;
            });

        probed.ShouldBe([Path.Combine(AppDirectory, "libLLVM.so"), Path.Combine(ExtractionDirectory, "libLLVM.so")]);
    }

    [Test]
    public void Locate_should_prefer_the_application_directory_over_an_extraction_directory()
    {
        LlvmLibraryResolver.Location location = LlvmLibraryResolver.Locate([AppDirectory, ExtractionDirectory], "libLLVM.dll", _ => true);

        location.Path.ShouldBe(Path.Combine(AppDirectory, "libLLVM.dll"));
    }

    [Test]
    public void Locate_should_fall_back_to_the_extraction_directory_of_a_single_file_application()
    {
        string extracted = Path.Combine(ExtractionDirectory, "libLLVM.so");

        LlvmLibraryResolver.Location location = LlvmLibraryResolver.Locate([AppDirectory, ExtractionDirectory], "libLLVM.so", path => string.Equals(path, extracted, StringComparison.Ordinal));

        location.Path.ShouldBe(extracted);
    }

    [Test]
    public void Locate_should_refuse_when_no_directory_is_known()
    {
        LlvmLibraryResolver.Location location = LlvmLibraryResolver.Locate([], "libLLVM.so", _ => true);

        location.Path.ShouldBeNull();
        location.Error.ShouldNotBeNull();
        location.Error.ShouldContain("libLLVM.so");
    }

    [Test]
    public void Deployment_directories_should_be_the_application_directory_alone_unless_single_file()
    {
        string searchDirectories = string.Join(Path.PathSeparator, ExtractionDirectory, AppDirectory);

        LlvmLibraryResolver.DeploymentDirectories(AppDirectory, isSingleFile: false, searchDirectories).ShouldBe([AppDirectory]);
    }

    [Test]
    public void Deployment_directories_should_add_the_native_search_directories_of_a_single_file_application()
    {
        string searchDirectories = string.Join(Path.PathSeparator, ExtractionDirectory, AppDirectory) + Path.PathSeparator;

        LlvmLibraryResolver.DeploymentDirectories(AppDirectory, isSingleFile: true, searchDirectories).ShouldBe([AppDirectory, ExtractionDirectory]);
        LlvmLibraryResolver.DeploymentDirectories(AppDirectory, isSingleFile: true, null).ShouldBe([AppDirectory]);
    }

    [Test]
    public void Check_version_should_accept_the_pinned_version()
    {
        LlvmLibraryResolver.CheckVersion("23.1.7", 23, 1, 7, "/app/libLLVM.so").ShouldBeNull();
    }

    [Test]
    public void Check_version_should_name_both_versions_on_a_mismatch()
    {
        string? error = LlvmLibraryResolver.CheckVersion("23.1.7", 22, 1, 8, "/app/libLLVM.so");

        error.ShouldNotBeNull();
        error.ShouldContain("/app/libLLVM.so");
        error.ShouldContain("22.1.8");
        error.ShouldContain("23.1.7");
        error.ShouldContain("bash scripts/download-llvm-native.sh");
    }

    [Test]
    public void Backend_assembly_should_carry_the_pinned_llvm_version()
    {
        string? pinned = null;
        foreach (AssemblyMetadataAttribute attribute in typeof(LlvmLibraryResolver).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (string.Equals(attribute.Key, "LlvmVersion", StringComparison.Ordinal))
            {
                pinned = attribute.Value;
            }
        }

        pinned.ShouldNotBeNull();
        Version.TryParse(pinned, out Version? parsed).ShouldBeTrue();
        parsed.ShouldNotBeNull();
        parsed.Build.ShouldBeGreaterThanOrEqualTo(0);
    }
}
