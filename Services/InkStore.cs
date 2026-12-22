using System.Windows.Ink;

namespace PptAnnotator.Services;

public sealed class SlideInkEntry
{
    public required string PresentationKey { get; init; }
    public required int SlideId { get; init; }
    public required int SlideIndex { get; set; }
    public StrokeCollection Strokes { get; } = new();
    public double CanvasWidth { get; set; }
    public double CanvasHeight { get; set; }
}

public sealed class InkStore
{
    private readonly Dictionary<string, SlideInkEntry> _entries = new();

    private static string MakeKey(string presentationKey, int slideId)
        => $"{presentationKey}|{slideId}";

    public SlideInkEntry GetOrCreate(string presentationKey, int slideId, int slideIndex)
    {
        var key = MakeKey(presentationKey, slideId);
        if (!_entries.TryGetValue(key, out var entry))
        {
            entry = new SlideInkEntry
            {
                PresentationKey = presentationKey,
                SlideId = slideId,
                SlideIndex = slideIndex
            };
            _entries[key] = entry;
        }
        else
        {
            entry.SlideIndex = slideIndex;
        }

        return entry;
    }

    public bool HasAnyInk(string presentationKey)
    {
        var prefix = presentationKey + "|";
        return _entries.Any(kvp =>
            kvp.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            kvp.Value.Strokes.Count > 0);
    }

    public IReadOnlyList<SlideInkEntry> GetAnnotatedSlides(string presentationKey)
    {
        var prefix = presentationKey + "|";
        return _entries
            .Where(kvp =>
                kvp.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                kvp.Value.Strokes.Count > 0)
            .Select(kvp => kvp.Value)
            .OrderBy(e => e.SlideIndex)
            .ToList();
    }

    public void ClearPresentation(string presentationKey)
    {
        var prefix = presentationKey + "|";
        var keysToRemove = _entries.Keys
            .Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .ToList();
        foreach (var k in keysToRemove)
        {
            _entries.Remove(k);
        }
    }

    public void ClearAll()
    {
        _entries.Clear();
    }
}
