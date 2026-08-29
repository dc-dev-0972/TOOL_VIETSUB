using System.Text.Json;

namespace TOOL_VIETSUB_APP.Core;

internal sealed class DetachedPanelBoundsStore
{
    private const string FileName = "detached-panels.json";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly string _path;
    private readonly Dictionary<string, StoredBounds> _bounds;

    internal DetachedPanelBoundsStore(string? rootDirectory = null)
    {
        var root = rootDirectory ?? AppPaths.ResolveDefaultRootDirectory();
        _path = Path.Combine(root, FileName);
        _bounds = Load(_path);
    }

    internal bool TryGet(string panelId, out Rectangle bounds)
    {
        if (_bounds.TryGetValue(panelId, out var stored)
            && stored.Width > 0
            && stored.Height > 0)
        {
            bounds = new Rectangle(stored.X, stored.Y, stored.Width, stored.Height);
            return true;
        }

        bounds = Rectangle.Empty;
        return false;
    }

    internal void Save(string panelId, Rectangle bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        _bounds[panelId] = new StoredBounds(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(_bounds, JsonOptions));
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or JsonException)
        {
#if DEBUG
            System.Diagnostics.Debug.WriteLine(exception);
#endif
        }
    }

    private static Dictionary<string, StoredBounds> Load(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return new Dictionary<string, StoredBounds>(StringComparer.OrdinalIgnoreCase);
            }

            var stored = JsonSerializer.Deserialize<Dictionary<string, StoredBounds>>(
                File.ReadAllText(path),
                JsonOptions);
            return stored is null
                ? new Dictionary<string, StoredBounds>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, StoredBounds>(stored, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or JsonException)
        {
#if DEBUG
            System.Diagnostics.Debug.WriteLine(exception);
#endif
            return new Dictionary<string, StoredBounds>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private sealed record StoredBounds(int X, int Y, int Width, int Height);
}
