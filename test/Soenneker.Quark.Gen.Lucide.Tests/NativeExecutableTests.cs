using Soenneker.Utils.Path;
using Soenneker.Utils.Directory.Abstract;
using Soenneker.Utils.MemoryStream;
using Microsoft.Extensions.Logging.Abstractions;
using Soenneker.Utils.File.Abstract;
using Soenneker.Extensions.ValueTask;
using Soenneker.Extensions.Task;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;

namespace Soenneker.Quark.Gen.Lucide.Tests;

public sealed class NativeExecutableTests
{
    private static readonly IDirectoryUtil _directories = new Soenneker.Utils.Directory.DirectoryUtil(new PathUtil(), NullLogger<Soenneker.Utils.Directory.DirectoryUtil>.Instance);

    private static readonly IFileUtil _files = new Soenneker.Utils.File.FileUtil(NullLogger<Soenneker.Utils.File.FileUtil>.Instance, new MemoryStreamUtil());

    [Test]
    public async Task Native_executable_generates_expected_output_and_preserves_unchanged_files(CancellationToken cancellationToken)
    {
        // Native matrix jobs supply the published executable; ordinary managed test runs do not.
        string? executable = Environment.GetEnvironmentVariable("QUARK_NATIVE_TOOL");
        if (string.IsNullOrEmpty(executable)) { TUnit.Core.Skip.Test("Set QUARK_NATIVE_TOOL to run native integration tests."); return; }
        string directory = Path.Combine(Path.GetTempPath(), "quark native " + Guid.NewGuid().ToString("N"));
        await _directories.Create(directory, cancellationToken: cancellationToken);
        try
        {
            string resources = Path.Combine(directory, "Resources");
            await _directories.Create(resources, cancellationToken: cancellationToken);
            await _files.Write(Path.Combine(resources, "search.svg"), "<svg><path d=\"M1 2\"/></svg>", cancellationToken: cancellationToken).NoSync();
            await _files.Write(Path.Combine(directory, "Usage.cs"), "var icon = LucideIcon.Search;", cancellationToken: cancellationToken).NoSync();
            string output = Path.Combine(directory, "obj", "Generated", "Map.g.cs");
            string[] arguments = ["--projectDir", directory, "--resourcesPath", resources, "--output", output];
            string[] expectedValues = ["M1 2", "Search"];
            async Task Run()
            {
                var start = new ProcessStartInfo(executable) { UseShellExecute = false };
                foreach (string argument in arguments) start.ArgumentList.Add(argument);
                using var process = Process.Start(start) ?? throw new Exception("Native tool could not start.");
                await process.WaitForExitAsync(cancellationToken: cancellationToken).NoSync();
                if (process.ExitCode != 0) throw new Exception("Native tool failed: " + process.ExitCode);
            }
            await Run().NoSync();
            string content = await _files.Read(output, cancellationToken: cancellationToken).NoSync();
            foreach (string expected in expectedValues)
                if (!content.Contains(expected, StringComparison.Ordinal)) throw new Exception("Native output is missing " + expected);
            DateTime timestamp = File.GetLastWriteTimeUtc(output);
            await Run().NoSync();
            if (File.GetLastWriteTimeUtc(output) != timestamp) throw new Exception("Unchanged native output was rewritten.");
        }
        finally { await _directories.Delete(directory); }
    }
}
