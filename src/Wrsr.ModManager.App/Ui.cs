using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Wrsr.ModManager.Core;
using Wrsr.ModManager.Services;
using Wrsr.ModManager.ViewModels;

namespace Wrsr.ModManager.Desktop;

/// <summary>Small conversions the views call from <c>x:Bind</c>.</summary>
public static class Ui
{
    /// <summary>Visible when <paramref name="value"/> is true.</summary>
    public static Visibility VisibleIf(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Collapsed when <paramref name="value"/> is true.</summary>
    public static Visibility CollapsedIf(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Visible when <paramref name="value"/> is above zero.</summary>
    public static Visibility VisibleIfPositive(int value) => VisibleIf(value > 0);

    /// <summary>Visible when <paramref name="text"/> has content.</summary>
    public static Visibility VisibleIfText(string? text) => VisibleIf(!string.IsNullOrEmpty(text));

    /// <summary>Visible when <paramref name="value"/> is not null.</summary>
    public static Visibility VisibleIfNotNull(object? value) => VisibleIf(value is not null);

    /// <summary>True when <paramref name="text"/> has content.</summary>
    public static bool HasText(string? text) => !string.IsNullOrEmpty(text);

    /// <summary>The opposite of <paramref name="value"/>.</summary>
    public static bool Not(bool value) => !value;

    /// <summary>The info bar colour for a kind of message.</summary>
    public static InfoBarSeverity Severity(NotificationKind kind) => kind switch
    {
        NotificationKind.Success => InfoBarSeverity.Success,
        NotificationKind.Warning => InfoBarSeverity.Warning,
        NotificationKind.Error => InfoBarSeverity.Error,
        _ => InfoBarSeverity.Informational,
    };

    /// <summary>A small picture for list rows; null when there is none.</summary>
    public static ImageSource? Thumbnail(string? path) => Load(path, 128);

    /// <summary>A larger picture for the details pane; null when there is none.</summary>
    public static ImageSource? Picture(string? path) => Load(path, 720);

    /// <summary>"Update all (3)".</summary>
    public static string UpdateAllLabel(int count) => $"Update all ({count})";

    /// <summary>"Did you mean tatra?".</summary>
    public static string DidYouMean(string? query) => $"Did you mean “{query}”?";

    /// <summary>What happened to one item of a download, in words.</summary>
    public static string StatusText(InstallStatus status) => status switch
    {
        InstallStatus.Installed => "Installed",
        InstallStatus.Updated => "Updated",
        InstallStatus.UpToDate => "Already up to date",
        InstallStatus.ManagedBySteam => "Managed by Steam",
        InstallStatus.NotFound => "Not found",
        _ => "Failed",
    };

    /// <summary>A tick for satisfied requirements, a warning sign otherwise.</summary>
    public static string CheckGlyph(bool ok) => ok ? "\uE73E" : "\uE7BA";

    private static BitmapImage? Load(string? path, int decodeWidth)
    {
        if (string.IsNullOrWhiteSpace(path) || !Uri.TryCreate(path, UriKind.Absolute, out var uri))
        {
            return null;
        }

        // The decode size has to be known before the source, or the full image is decoded.
        var image = new BitmapImage { DecodePixelWidth = decodeWidth };
        image.UriSource = uri;
        return image;
    }
}

/// <summary>
/// Attached properties that turn the view models' formatted text into text elements:
/// search-match highlighting for <see cref="TextBlock"/> and Steam descriptions for
/// <see cref="RichTextBlock"/>.
/// </summary>
public static class Rich
{
    /// <summary>Text pieces with their match flags; matches are shown bold.</summary>
    public static readonly DependencyProperty SegmentsProperty =
        DependencyProperty.RegisterAttached("Segments", typeof(object), typeof(Rich), new PropertyMetadata(null, OnSegmentsChanged));

    /// <summary>A description as formatted runs.</summary>
    public static readonly DependencyProperty RunsProperty =
        DependencyProperty.RegisterAttached("Runs", typeof(object), typeof(Rich), new PropertyMetadata(null, OnRunsChanged));

    /// <summary>Reads <see cref="SegmentsProperty"/>.</summary>
    public static object? GetSegments(DependencyObject element) => element.GetValue(SegmentsProperty);

    /// <summary>Sets <see cref="SegmentsProperty"/>.</summary>
    public static void SetSegments(DependencyObject element, object? value) => element.SetValue(SegmentsProperty, value);

    /// <summary>Reads <see cref="RunsProperty"/>.</summary>
    public static object? GetRuns(DependencyObject element) => element.GetValue(RunsProperty);

    /// <summary>Sets <see cref="RunsProperty"/>.</summary>
    public static void SetRuns(DependencyObject element, object? value) => element.SetValue(RunsProperty, value);

    private static void OnSegmentsChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not TextBlock block)
        {
            return;
        }

        block.Inlines.Clear();
        if (e.NewValue is not IEnumerable<TextSegment> segments)
        {
            return;
        }

        foreach (var segment in segments)
        {
            var run = new Run { Text = segment.Text };
            if (segment.IsMatch)
            {
                run.FontWeight = FontWeights.Bold;
            }

            block.Inlines.Add(run);
        }
    }

    private static void OnRunsChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not RichTextBlock block)
        {
            return;
        }

        block.Blocks.Clear();
        if (e.NewValue is not IEnumerable<BBRun> runs)
        {
            return;
        }

        var paragraph = new Paragraph();
        foreach (var source in runs)
        {
            var lines = source.Text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                {
                    paragraph.Inlines.Add(new LineBreak());
                }

                if (lines[i].Length > 0)
                {
                    paragraph.Inlines.Add(Format(source, lines[i]));
                }
            }
        }

        block.Blocks.Add(paragraph);
    }

    private static Inline Format(BBRun source, string text)
    {
        var run = new Run { Text = text };
        if (source.Bold)
        {
            run.FontWeight = FontWeights.SemiBold;
        }

        if (source.Italic)
        {
            run.FontStyle = Windows.UI.Text.FontStyle.Italic;
        }

        if (source.Underline || source.Strike)
        {
            run.TextDecorations =
                (source.Underline ? Windows.UI.Text.TextDecorations.Underline : Windows.UI.Text.TextDecorations.None)
                | (source.Strike ? Windows.UI.Text.TextDecorations.Strikethrough : Windows.UI.Text.TextDecorations.None);
        }

        if (source.Code)
        {
            run.FontFamily = new FontFamily("Consolas");
        }

        if (source.Heading > 0)
        {
            run.FontSize = source.Heading switch { 1 => 20, 2 => 17, _ => 15 };
        }

        // Descriptions come from the internet: only ordinary web links become clickable.
        if (source.Url.Length > 0
            && Uri.TryCreate(source.Url, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            var link = new Hyperlink { NavigateUri = uri };
            link.Inlines.Add(run);
            return link;
        }

        return run;
    }
}
