using System.Diagnostics;
using Theseus.Core.Opening;

namespace Theseus.Tests;

/// <summary>Runs a program with no protection at all. Only for testing results where Windows' locked box doesn't exist.</summary>
internal sealed class PlainBox : IBox
{
    public BoxAnswer Run(BoxJob job, CancellationToken stop)
    {
        var start = new ProcessStartInfo(job.Program, job.Arguments) { UseShellExecute = false, RedirectStandardOutput = true, WorkingDirectory = job.Folder };
        start.Environment.Clear();
        foreach (var (name, value) in job.Environment)
        {
            start.Environment[name] = value;
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(stop);
        if (!process.WaitForExit(job.Deadline))
        {
            process.Kill();
            return new BoxAnswer(-1, "", "it took too long");
        }

        return new BoxAnswer(process.ExitCode, output.Result, null);
    }
}
