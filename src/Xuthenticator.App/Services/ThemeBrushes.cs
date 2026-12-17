using System.Windows;
using System.Windows.Media;

namespace Xuthenticator.App.Services;

/// <summary>Helpers for resolving theme-aware brushes from application resources.</summary>
public static class ThemeBrushes
{
    public static Brush Resource(string key) =>
        Application.Current?.TryFindResource(key) as Brush ?? Brushes.White;
}
