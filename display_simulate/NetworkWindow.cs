using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace DisplaySimulator;

internal sealed class NetworkWindow : Window
{
    private const int BodyPageBytes = 4096;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly FontFamily HexFont = new("Consolas, Menlo, DejaVu Sans Mono, Liberation Mono, Courier New");
    private readonly ScrollViewer details = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly SelectableTextBlock requestSummary = CreateValue();
    private readonly SelectableTextBlock requestHeaders = CreateValue();
    private readonly SelectableTextBlock requestBody = CreateValue();
    private readonly SelectableTextBlock responseStatus = CreateValue();
    private readonly SelectableTextBlock responseHeaders = CreateValue();
    private readonly SelectableTextBlock responseBody = CreateValue();
    private readonly SelectableTextBlock responseError = CreateValue();
    private readonly TextBlock incomplete = new() { Text = "Response body incomplete", TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel errorSection = new();
    private readonly StackPanel bodyPages = new() { Spacing = 4 };
    private readonly StackPanel bodyNavigation = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly Button previousPage = new() { Content = "Previous" };
    private readonly Button nextPage = new() { Content = "Next" };
    private readonly TextBox pageInput = new() { Width = 70, Watermark = "Page" };
    private readonly Button goToPage = new() { Content = "Go" };
    private readonly TextBlock pageInfo = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock pageError = new() { IsVisible = false, TextWrapping = TextWrapping.Wrap };
    private byte[] body = Array.Empty<byte>();
    private bool bodyIsText;
    private int page = 1;
    private int pageCount = 1;

    public NetworkWindow()
    {
        Title = "Network";
        Width = 900;
        Height = 650;
        MinWidth = 400;
        MinHeight = 300;

        var warning = new TextBlock
        {
            Text = "Traffic can contain API keys and other secrets. It is kept in memory until the simulator closes.",
            TextWrapping = TextWrapping.Wrap
        };
        var note = new TextBlock
        {
            Text = "Headers are those exposed by HttpClient; transport-added headers (such as Host or cookies) may not be shown.",
            TextWrapping = TextWrapping.Wrap
        };
        var sections = new StackPanel { Spacing = 6 };
        AddHeading(sections, "Request", 20);
        sections.Children.Add(requestSummary);
        AddSection(sections, "Headers", requestHeaders);
        AddSection(sections, "Body", requestBody);
        sections.Children.Add(new Separator { Margin = new Thickness(0, 12) });
        AddHeading(sections, "Response", 20);
        sections.Children.Add(responseStatus);
        AddSection(sections, "Headers", responseHeaders);
        bodyNavigation.Children.Add(previousPage);
        bodyNavigation.Children.Add(nextPage);
        bodyNavigation.Children.Add(pageInput);
        bodyNavigation.Children.Add(goToPage);
        bodyPages.Children.Add(bodyNavigation);
        bodyPages.Children.Add(pageInfo);
        bodyPages.Children.Add(pageError);
        AddSection(sections, "Body (text or hex)", responseBody, bodyPages);
        sections.Children.Add(incomplete);
        AddSection(errorSection, "Error", responseError);
        sections.Children.Add(errorSection);
        details.Content = sections;
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 8, Margin = new Thickness(12) };
        layout.Children.Add(warning);
        Grid.SetRow(note, 1);
        layout.Children.Add(note);
        Grid.SetRow(details, 2);
        layout.Children.Add(details);
        Content = layout;

        previousPage.Click += (_, _) => ShowPage(page - 1);
        nextPage.Click += (_, _) => ShowPage(page + 1);
        goToPage.Click += (_, _) =>
        {
            if (int.TryParse(pageInput.Text, out int requested) && requested >= 1 && requested <= pageCount)
                ShowPage(requested);
            else
            {
                pageError.Text = $"Enter a page number between 1 and {pageCount}.";
                pageError.IsVisible = true;
            }
        };
    }

    public void SetExchange(NetworkExchange exchange)
    {
        requestSummary.Text = $"{exchange.Started:G}  {exchange.Method} {exchange.Url}";
        requestHeaders.Text = exchange.RequestHeaders;
        requestBody.Text = exchange.RequestBody;
        responseStatus.Text = exchange.Status ?? "No response";
        responseHeaders.Text = exchange.ResponseHeaders;
        body = exchange.ResponseBody;
        bodyIsText = IsText(body);
        if (bodyIsText)
            responseBody.ClearValue(TextBlock.FontFamilyProperty);
        else
            responseBody.FontFamily = HexFont;
        pageCount = body.Length == 0 ? 1 : (body.Length - 1) / BodyPageBytes + 1;
        bodyPages.IsVisible = pageCount > 1;
        ShowPage(1);
        incomplete.IsVisible = exchange.ResponseIncomplete;
        errorSection.IsVisible = exchange.Error is not null;
        responseError.Text = exchange.Error ?? "";
        details.Offset = default;
    }

    private static SelectableTextBlock CreateValue() => new()
    {
        TextWrapping = TextWrapping.Wrap
    };

    private static void AddHeading(Panel panel, string title, double fontSize) =>
        panel.Children.Add(new TextBlock { Text = title, FontSize = fontSize, FontWeight = FontWeight.SemiBold });

    private static void AddSection(Panel panel, string title, Control value, Control? beforeValue = null)
    {
        panel.Children.Add(new TextBlock
        {
            Text = title, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0)
        });
        if (beforeValue is not null) panel.Children.Add(beforeValue);
        panel.Children.Add(new Border
        {
            BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4), Padding = new Thickness(8), Child = value
        });
    }

    private void ShowPage(int requested)
    {
        page = requested;
        int start = (page - 1) * BodyPageBytes;
        int end = start + Math.Min(BodyPageBytes, body.Length - start);
        if (bodyIsText)
        {
            while (start > 0 && start < body.Length && (body[start] & 0xC0) == 0x80) start--;
            while (end > 0 && end < body.Length && (body[end] & 0xC0) == 0x80) end--;
            responseBody.Text = StrictUtf8.GetString(body, start, end - start);
        }
        else
        {
            var hex = new StringBuilder();
            const string digits = "0123456789ABCDEF";
            for (int offset = start; offset < end; offset++)
            {
                if (offset > start) hex.Append((offset - start) % 32 == 0 ? '\n' : ' ');
                hex.Append(digits[body[offset] >> 4]);
                hex.Append(digits[body[offset] & 15]);
            }
            responseBody.Text = hex.ToString();
        }
        previousPage.IsEnabled = page > 1;
        nextPage.IsEnabled = page < pageCount;
        pageInput.Text = page.ToString();
        pageInfo.Text = $"Page {page} / {pageCount}  ({(bodyIsText ? "text" : "hex")}, bytes {start + 1}–{end} / {body.Length})";
        pageError.IsVisible = false;
    }

    private static bool IsText(byte[] data)
    {
        try
        {
            StrictUtf8.GetCharCount(data);
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
        for (int i = 0; i < data.Length; i++)
            if ((data[i] < 32 && data[i] is not 9 and not 10 and not 13) || data[i] == 127 ||
                (data[i] == 0xC2 && i + 1 < data.Length && data[i + 1] is >= 0x80 and <= 0x9F))
                return false;
        return true;
    }
}
