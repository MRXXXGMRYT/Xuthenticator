using System.Windows.Media;

namespace Xuthenticator.App.Controls;

public static partial class IconData
{
    private static readonly Dictionary<string, Geometry?> Cache = new(StringComparer.Ordinal);

    /// <summary>
    /// Returns the frozen geometry for a Lucide icon (24x24 grid, stroke-based) or null when unknown.
    /// </summary>
    public static Geometry? GetGeometry(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        lock (Cache)
        {
            if (Cache.TryGetValue(name, out var cached))
            {
                return cached;
            }

            Geometry? geometry = null;
            if (Raw.TryGetValue(name, out var paths))
            {
                try
                {
                    var group = new GeometryGroup { FillRule = FillRule.Nonzero };
                    foreach (var d in paths)
                    {
                        group.Children.Add(Geometry.Parse(d));
                    }

                    group.Freeze();
                    geometry = group;
                }
                catch (FormatException)
                {
                    geometry = null;
                }
            }

            Cache[name] = geometry;
            return geometry;
        }
    }
}
