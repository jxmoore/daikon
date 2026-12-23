using System.Runtime.InteropServices;
using Interop.UIAutomationClient;

namespace Daikon.Capture;

/// <summary>
/// Reads what is under the mouse, or selected, in other apps through UI Automation, the interface that screen
/// readers use. Call it from one background thread: a busy app can take a while to answer.
/// </summary>
internal sealed class UiReader
{
    private const int TextPattern = 10014;
    private const int BoundingRectangle = 30001;
    private const int ControlType = 30003;
    private const int Image = 50006;
    private const int ListItem = 50007;
    private const int DataItem = 50029;
    private const int Document = 50030;
    private const int Window = 50032;
    private const int MaxTextLength = 5000;
    private const int MinPictureSize = 48;

    private readonly IUIAutomation _automation;

    public UiReader()
    {
        var automation = new CUIAutomation8();
        if (automation is IUIAutomation2 configurable)
        {
            configurable.ConnectionTimeout = 1500;
            configurable.TransactionTimeout = 1500;
        }

        _automation = automation;
    }

    public IUIAutomationElement? ElementAt(Native.POINT point) =>
        Try(() => _automation.ElementFromPoint(new tagPOINT { x = point.X, y = point.Y }));

    /// <summary>Whether the element is an item of a file list, or part of one.</summary>
    public bool IsListItem(IUIAutomationElement element) =>
        Try(() => SelfAndParents(element, 4).Any(e => e.CurrentControlType is ListItem or DataItem));

    /// <summary>Bounds of the picture under the point, or null.</summary>
    public Native.RECT? PictureAt(IUIAutomationElement element, Native.POINT point) => Try<Native.RECT?>(() =>
    {
        // Pages often lay a link, a button or a tint over a picture, so also look inside the nearest containers.
        foreach (var candidate in SelfAndParents(element, 3))
        {
            var type = candidate.CurrentControlType;
            if (type == Image)
            {
                var own = ToRect(candidate.CurrentBoundingRectangle);
                if (IsPicture(own, point))
                {
                    return own;
                }

                continue; // A small icon; a picture may still lie behind it.
            }

            if (type is Document or Window)
            {
                return null;
            }

            var cache = _automation.CreateCacheRequest();
            cache.AddProperty(BoundingRectangle);
            var images = candidate.FindAllBuildCache(
                TreeScope.TreeScope_Descendants, _automation.CreatePropertyCondition(ControlType, Image), cache);
            Native.RECT? best = null;
            for (var i = 0; i < Math.Min(images.Length, 200); i++)
            {
                var rect = ToRect(images.GetElement(i).CachedBoundingRectangle);
                if (IsPicture(rect, point) && (best is null || rect.Width < best.Value.Width))
                {
                    best = rect;
                }
            }

            if (best is not null)
            {
                return best;
            }
        }

        return null;
    });

    /// <summary>Selected text around the element. With a point, only if the point is on the selection.</summary>
    public string? SelectedText(IUIAutomationElement? element, Native.POINT? point) =>
        element is null ? null : Try(() =>
        {
            foreach (var candidate in SelfAndParents(element, 40))
            {
                if (candidate.GetCurrentPattern(TextPattern) is not IUIAutomationTextPattern pattern)
                {
                    continue;
                }

                var text = Read(pattern, point);
                if (text is not null)
                {
                    return text;
                }
            }

            return null;
        });

    public IUIAutomationElement? Focused() => Try(() => _automation.GetFocusedElement());

    private static string? Read(IUIAutomationTextPattern pattern, Native.POINT? point)
    {
        var ranges = pattern.GetSelection();
        if (ranges is null)
        {
            return null;
        }

        var parts = new List<string>();
        var rectangles = new List<Native.RECT>();
        for (var i = 0; i < ranges.Length; i++)
        {
            var range = ranges.GetElement(i);
            var text = range.GetText(MaxTextLength);
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            parts.Add(text);
            if (point is not null && range.GetBoundingRectangles() is double[] values)
            {
                for (var j = 0; j + 3 < values.Length; j += 4)
                {
                    rectangles.Add(new Native.RECT
                    {
                        Left = (int)values[j],
                        Top = (int)values[j + 1],
                        Right = (int)(values[j] + values[j + 2]),
                        Bottom = (int)(values[j + 1] + values[j + 3]),
                    });
                }
            }
        }

        if (parts.Count == 0)
        {
            return null;
        }

        // Some apps report no rectangles; then the selection itself has to be enough.
        if (point is { } p && rectangles.Count > 0 && !rectangles.Any(r => r.Contains(p, margin: 12)))
        {
            return null;
        }

        // U+FFFC stands for embedded objects such as emoji pictures.
        return string.Join(Environment.NewLine, parts).Replace("\uFFFC", "").Replace("\r\n", "\n").Replace('\r', '\n').Trim();
    }

    private IEnumerable<IUIAutomationElement> SelfAndParents(IUIAutomationElement element, int max)
    {
        var walker = _automation.RawViewWalker;
        for (var current = element; current is not null && max-- > 0; current = walker.GetParentElement(current))
        {
            yield return current;
        }
    }

    private static bool IsPicture(Native.RECT rect, Native.POINT point) =>
        rect.Width >= MinPictureSize && rect.Height >= MinPictureSize && rect.Contains(point);

    private static Native.RECT ToRect(tagRECT r) => new() { Left = r.left, Top = r.top, Right = r.right, Bottom = r.bottom };

    /// <summary>Other apps close windows and drop elements at any moment, so a failed call means "nothing there".</summary>
    private static T? Try<T>(Func<T?> read)
    {
        try
        {
            return read();
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or UnauthorizedAccessException
            or TimeoutException or InvalidCastException or ArgumentException or NotImplementedException)
        {
            return default;
        }
    }
}
