using Soenneker.Utils.Path;
using Soenneker.Utils.Directory.Abstract;
using Soenneker.Utils.MemoryStream;
using Microsoft.Extensions.Logging.Abstractions;
using Soenneker.Utils.File.Abstract;
using System.Threading.Tasks;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using Soenneker.Quark.Gen.Lucide.BuildTasks;

namespace Soenneker.Quark.Gen.Lucide.Tests;

public sealed class ProjectFileEnumeratorTests
{
    private static readonly IDirectoryUtil _directories = new Soenneker.Utils.Directory.DirectoryUtil(new PathUtil(), NullLogger<Soenneker.Utils.Directory.DirectoryUtil>.Instance);

    private static readonly IFileUtil _files = new Soenneker.Utils.File.FileUtil(NullLogger<Soenneker.Utils.File.FileUtil>.Instance, new MemoryStreamUtil());

    [Test]
    public async Task FiltersExtensionsAndPrunesExcludedDirectories()
    {
        string root = Path.Combine(Path.GetTempPath(), "quark-enumeration-" + Guid.NewGuid().ToString("N"));
        await _directories.Create(root);
        try
        {
            foreach (string directory in new[] { "src", "src/nested", "bin", "obj", "node_modules", ".codex-work", ".git", "src/obj" })
            {
                string path = Path.Combine(root, directory);
                await _directories.Create(path);
                await _files.Write(Path.Combine(path, "View.razor"), "");
                await _files.Write(Path.Combine(path, "Code.cs"), "");
                await _files.Write(Path.Combine(path, "Ignored.txt"), "");
            }
            await _files.Write(Path.Combine(root, ".hidden.cs"), "");
            await _files.Write(Path.Combine(root, "Upper.CS"), "");

            string[] actual = ProjectFileEnumerator.EnumerateByExtensions(root, [".cs", ".razor"])
                .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/')).OrderBy(path => path, StringComparer.Ordinal).ToArray();
            string[] expected = new[] { ".hidden.cs", "src/Code.cs", "src/View.razor", "src/nested/Code.cs", "src/nested/View.razor" };
            if (OperatingSystem.IsWindows())
                expected = expected.Append("Upper.CS").ToArray();
            if (!actual.SequenceEqual(expected.OrderBy(path => path, StringComparer.Ordinal)))
                throw new InvalidOperationException("Unexpected project files: " + string.Join(", ", actual));

            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            try
            {
                _ = ProjectFileEnumerator.EnumerateByExtension(root, ".cs", cancellation.Token).ToArray();
                throw new InvalidOperationException("Expected cancellation.");
            }
            catch (OperationCanceledException) { }
        }
        finally
        {
            await _directories.Delete(root);
        }
    }

    [Test]
    public async Task MetadataMatchesFileInfo()
    {
        string root = Path.Combine(Path.GetTempPath(), "quark-metadata-" + Guid.NewGuid().ToString("N"));
        await _directories.Create(root);
        try
        {
            await _directories.Create(Path.Combine(root, "nested"));
            string path = Path.Combine(root, "nested", "input.cs");
            await _files.Write(path, "some source text");
            var entry = ProjectFileEnumerator.EnumerateMetadata(root, [".cs"]).Single();
            var info = new FileInfo(path);
            if (entry != FormattableString.Invariant($".cs|nested/input.cs|{info.Length}|{info.LastWriteTimeUtc.Ticks}"))
                throw new InvalidOperationException("Directory metadata differs from file metadata.");
        }
        finally { await _directories.Delete(root); }
    }

    [Test]
    public void MissingRootIsEmpty()
    {
        if (ProjectFileEnumerator.EnumerateByExtension(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), ".cs").Any())
            throw new InvalidOperationException("A missing root should not return files.");
    }
}
