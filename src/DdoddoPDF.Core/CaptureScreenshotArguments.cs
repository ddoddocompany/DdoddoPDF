namespace DdoddoPDF.Core;

/// <summary>Parses the screenshot-only startup mode: <c>--capture-screenshot &lt;out.png&gt; [document]</c>.</summary>
public static class CaptureScreenshotArguments
{
    public const string Option = "--capture-screenshot";

    /// <summary>
    /// <paramref name="args"/> excludes the executable path. Returns true with a null
    /// <paramref name="outputPath"/> for a normal start, false when the option is used wrongly.
    /// </summary>
    public static bool TryParse(IReadOnlyList<string> args, out string? outputPath, out string? documentPath)
    {
        outputPath = documentPath = null;
        if (!args.Contains(Option)) return true;
        if (args[0] != Option || args.Count is not (2 or 3)) return false;
        if (args.Skip(1).Any(a => string.IsNullOrWhiteSpace(a) || a.StartsWith("--", StringComparison.Ordinal))) return false;
        outputPath = args[1];
        documentPath = args.Count == 3 ? args[2] : null;
        return true;
    }
}
