using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using PstSearch.Core.Search;

namespace PstSearch.App.Controls;

/// <summary>
/// Attached properties that render text with search matches (marked by <see cref="Highlight"/>)
/// highlighted: <c>HighlightText.Text</c> for a TextBlock, <c>HighlightText.Document</c> for a
/// read-only RichTextBox (selectable, scrollable message body).
/// </summary>
public static class HighlightText
{
    private static readonly Brush MatchBackground = new SolidColorBrush(Color.FromRgb(0xFF, 0xE0, 0x66));

    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(HighlightText), new PropertyMetadata(null, OnTextChanged));

    public static string? GetText(DependencyObject o) => (string?)o.GetValue(TextProperty);
    public static void SetText(DependencyObject o, string? value) => o.SetValue(TextProperty, value);

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb) return;
        tb.Inlines.Clear();
        foreach (var inline in BuildInlines(e.NewValue as string ?? "")) tb.Inlines.Add(inline);
    }

    public static readonly DependencyProperty DocumentProperty = DependencyProperty.RegisterAttached(
        "Document", typeof(string), typeof(HighlightText), new PropertyMetadata(null, OnDocumentChanged));

    public static string? GetDocument(DependencyObject o) => (string?)o.GetValue(DocumentProperty);
    public static void SetDocument(DependencyObject o, string? value) => o.SetValue(DocumentProperty, value);

    private static void OnDocumentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not RichTextBox rtb) return;
        var paragraph = new Paragraph { Margin = new Thickness(0) };
        Run? firstMatch = null;
        foreach (var inline in BuildInlines(e.NewValue as string ?? ""))
        {
            paragraph.Inlines.Add(inline);
            if (firstMatch == null && inline is Run r && r.Background != null) firstMatch = r;
        }
        rtb.Document = new FlowDocument(paragraph) { PagePadding = new Thickness(4) };
        if (firstMatch != null)
            rtb.Dispatcher.BeginInvoke(() => firstMatch.BringIntoView(), System.Windows.Threading.DispatcherPriority.Background);
        else
            rtb.ScrollToHome();
    }

    private static IEnumerable<Inline> BuildInlines(string text)
    {
        foreach (var (segment, isMatch) in Highlight.Segments(text))
        {
            yield return isMatch
                ? new Run(segment) { Background = MatchBackground, FontWeight = FontWeights.SemiBold }
                : new Run(segment);
        }
    }
}
