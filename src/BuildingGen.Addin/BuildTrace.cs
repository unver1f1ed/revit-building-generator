using System.Diagnostics;
using System.IO;

namespace BuildingGen.Addin;

/// <summary>
/// Cheap phase timing. Create an empty file BuildingGen.trace.log in the user profile folder before starting Revit:
/// the timings are appended to it. Without the file nothing is written.
/// </summary>
internal static class BuildTrace
{
    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "BuildingGen.trace.log");
    private static readonly bool Enabled = File.Exists(LogPath);

    public static Stopwatch Start() => Stopwatch.StartNew();

    /// <summary>Writes the time since the previous phase and restarts the stopwatch.</summary>
    public static void Phase(string name, Stopwatch watch)
    {
        if (Enabled)
        {
            try
            {
                File.AppendAllText(LogPath, $"{name}: {watch.ElapsedMilliseconds} ms{Environment.NewLine}");
            }
            catch (IOException)
            {
                // Timing is optional and must not break a build.
            }
        }

        watch.Restart();
    }
}
