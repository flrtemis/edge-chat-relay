using System.Reflection;

namespace OpenDialogue;

internal static class BrowserBridge
{
    public static readonly string Script = LoadScript();

    private static string LoadScript()
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream("OpenDialogue.browser-bridge.js")
            ?? throw new InvalidOperationException("Embedded browser bridge script was not found.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
