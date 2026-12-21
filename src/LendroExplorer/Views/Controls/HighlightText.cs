using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using MatchRange = LendroExplorer.Core.Search.TextRange;

namespace LendroExplorer.Views.Controls;

public static class HighlightText
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(HighlightText), new PropertyMetadata(string.Empty, OnChanged));

    public static readonly DependencyProperty RangesProperty = DependencyProperty.RegisterAttached(
        "Ranges", typeof(IReadOnlyList<MatchRange>), typeof(HighlightText), new PropertyMetadata(null, OnChanged));

    public static string GetText(DependencyObject element) => (string)element.GetValue(TextProperty);

    public static void SetText(DependencyObject element, string value) => element.SetValue(TextProperty, value);

    public static IReadOnlyList<MatchRange>? GetRanges(DependencyObject element) => (IReadOnlyList<MatchRange>?)element.GetValue(RangesProperty);

    public static void SetRanges(DependencyObject element, IReadOnlyList<MatchRange>? value) => element.SetValue(RangesProperty, value);

    private static void OnChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is not TextBlock textBlock)
        {
            return;
        }

        var text = GetText(textBlock) ?? string.Empty;
        var ranges = GetRanges(textBlock);
        textBlock.Inlines.Clear();

        if (ranges is null || ranges.Count == 0)
        {
            textBlock.Text = text;
            return;
        }

        var position = 0;
        foreach (var range in ranges)
        {
            var start = Math.Clamp(range.Start, 0, text.Length);
            var end = Math.Clamp(range.End, start, text.Length);
            if (start > position)
            {
                textBlock.Inlines.Add(new Run(text[position..start]));
            }

            if (end > start)
            {
                var run = new Run(text[start..end]) { FontWeight = FontWeights.SemiBold };
                run.SetResourceReference(TextElement.BackgroundProperty, "HighlightBrush");
                textBlock.Inlines.Add(run);
            }

            position = end;
        }

        if (position < text.Length)
        {
            textBlock.Inlines.Add(new Run(text[position..]));
        }
    }
}
