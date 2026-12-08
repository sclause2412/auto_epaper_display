using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;

namespace DisplaySimulator;

internal sealed class MainWindow : Window
{
    private sealed record SavedSettings(string Width, string Height, string Colors, string Url,
        string ApiKey, string ContentId, string Interval, int ZoomPercent = 100, int? EpdVersion = null);
    private sealed record LogEntry(string Text, NetworkExchange? Exchange);

    private static readonly string SettingsPath = Path.Combine(AppContext.BaseDirectory, "settings.json");
    private static readonly JsonSerializerOptions SettingsJsonOptions = new() { WriteIndented = true };
    private readonly TextBox width = new() { Text = "800" };
    private readonly TextBox height = new() { Text = "480" };
    private readonly TextBox colors = new() { Text = "black|red" };
    private readonly ComboBox epdVersion = new() { ItemsSource = new[] { "V1", "V2" }, SelectedIndex = 0 };
    private readonly TextBox url = new();
    private readonly TextBox apiKey = new();
    private readonly TextBox contentId = new() { Text = "0" };
    private readonly TextBox interval = new() { Text = "60" };
    private readonly Button start = new() { Content = "Start display" };
    private readonly Button stop = new() { Content = "Stop", IsEnabled = false };
    private readonly Button zoomOut = new() { Content = "-", Padding = new Thickness(8, 3) };
    private readonly Button zoomReset = new() { Content = "100 %", Padding = new Thickness(8, 3), MinWidth = 64 };
    private readonly Button zoomIn = new() { Content = "+", Padding = new Thickness(8, 3) };
    private readonly TextBlock status = new() { Text = "Not started", TextWrapping = TextWrapping.Wrap };
    private readonly ListBox log = new();
    private readonly Image image = new()
    {
        Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch
    };
    private readonly Grid screen = new() { Background = Brushes.White };
    private readonly Viewbox displayView = new() { Stretch = Stretch.Fill };
    private readonly TextBlock errorText = new()
    {
        IsVisible = false, HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center,
        TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Black, Margin = new Thickness(10)
    };
    private readonly SimulatorProtocol protocol = new();
    private NetworkWindow? networkWindow;
    private CancellationTokenSource? active;
    private WriteableBitmap? bitmap;
    private int screenWidth = 800;
    private int screenHeight = 480;
    private int zoomPercent = 100;

    public MainWindow()
    {
        Title = "E-Paper Display Simulator";
        Width = 1150;
        Height = 850;
        MinWidth = 400;
        MinHeight = 300;

        var fields = new StackPanel { Spacing = 6 };
        fields.Children.Add(new TextBlock { Text = "Configuration", FontSize = 21, FontWeight = FontWeight.SemiBold });
        AddField(fields, "Width (pixels)", width);
        AddField(fields, "Height (pixels)", height);
        AddField(fields, "Colors (in order, separated by |)", colors);
        AddField(fields, "EPD version", epdVersion);
        AddField(fields, "Server base URL", url);
        fields.Children.Add(new TextBlock
        {
            Text = "HTTP transmits the API key unencrypted. Use HTTPS on untrusted networks.",
            TextWrapping = TextWrapping.Wrap, FontSize = 12
        });
        AddField(fields, "API key", apiKey);
        fields.Children.Add(new TextBlock
        {
            Text = "All settings, including the API key, are stored unencrypted next to the executable.",
            TextWrapping = TextWrapping.Wrap, FontSize = 12
        });
        AddField(fields, "Content ID", contentId);
        AddField(fields, "Refresh interval (minutes)", interval);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(start);
        buttons.Children.Add(stop);
        fields.Children.Add(buttons);

        RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.None);
        screen.Children.Add(image);
        screen.Children.Add(errorText);
        displayView.Child = screen;
        var zoomControls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right };
        zoomControls.Children.Add(zoomOut);
        zoomControls.Children.Add(zoomReset);
        zoomControls.Children.Add(zoomIn);
        ToolTip.SetTip(zoomOut, "Zoom out");
        ToolTip.SetTip(zoomReset, "Original size (100%)");
        ToolTip.SetTip(zoomIn, "Zoom in");
        var displayHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
        displayHeader.Children.Add(new TextBlock
        {
            Text = "Display", FontSize = 21, FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetColumn(zoomControls, 1);
        displayHeader.Children.Add(zoomControls);
        var displayScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new Border
            {
                BorderBrush = Brushes.DimGray, BorderThickness = new Thickness(8), Child = displayView,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
            }
        };
        var right = new Grid { RowDefinitions = new RowDefinitions("Auto,3*,Auto,Auto,1*"), RowSpacing = 10 };
        right.Children.Add(displayHeader);
        Grid.SetRow(displayScroll, 1);
        right.Children.Add(displayScroll);
        Grid.SetRow(status, 2);
        right.Children.Add(status);
        var logTitle = new TextBlock { Text = "Log", FontSize = 16, FontWeight = FontWeight.SemiBold };
        Grid.SetRow(logTitle, 3);
        right.Children.Add(logTitle);
        ScrollViewer.SetVerticalScrollBarVisibility(log, ScrollBarVisibility.Auto);
        ScrollViewer.SetHorizontalScrollBarVisibility(log, ScrollBarVisibility.Auto);
        log.Styles.Add(new Style(selector => selector.OfType<ListBoxItem>())
        {
            Setters =
            {
                new Setter(MinHeightProperty, 0d),
                new Setter(PaddingProperty, new Thickness(4, 1)),
                new Setter(MarginProperty, new Thickness(0)),
                new Setter(BorderThicknessProperty, new Thickness(0))
            }
        });
        log.ItemTemplate = new FuncDataTemplate<LogEntry>((_, _) =>
        {
            var text = new TextBlock { TextWrapping = TextWrapping.NoWrap, LineHeight = 21 };
            text.Bind(TextBlock.TextProperty, new Binding(nameof(LogEntry.Text)));
            return text;
        }, supportsRecycling: true);
        log.SelectionChanged += (_, _) =>
        {
            if (log.SelectedItem is not LogEntry { Exchange: not null } entry) return;
            log.SelectedItem = null;
            if (networkWindow is null)
            {
                var window = new NetworkWindow();
                networkWindow = window;
                window.Closed += (_, _) => networkWindow = null;
                window.SetExchange(entry.Exchange);
                window.Show(this);
            }
            else
            {
                networkWindow.SetExchange(entry.Exchange);
                networkWindow.Activate();
            }
        };
        Grid.SetRow(log, 4);
        right.Children.Add(log);

        var layout = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("300,*"), ColumnSpacing = 24,
            Margin = new Thickness(20), Width = 560
        };
        layout.Children.Add(new ScrollViewer
        {
            Content = fields,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        });
        Grid.SetColumn(right, 1);
        layout.Children.Add(right);
        var windowScroll = new ScrollViewer
        {
            Content = layout,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        windowScroll.SizeChanged += (_, _) => layout.Width = Math.Max(560, windowScroll.Bounds.Width - 40);
        Content = windowScroll;

        LoadSettings();
        if (int.TryParse(width.Text, out int savedWidth) && savedWidth is >= 1 and <= 4096 &&
            int.TryParse(height.Text, out int savedHeight) && savedHeight is >= 1 and <= 4096)
        {
            screenWidth = savedWidth;
            screenHeight = savedHeight;
        }
        UpdateScreenSize();
        zoomOut.Click += (_, _) => SetZoom(zoomPercent - 25);
        zoomReset.Click += (_, _) => SetZoom(100);
        zoomIn.Click += (_, _) => SetZoom(zoomPercent + 25);
        ScalingChanged += (_, _) => UpdateScreenSize();
        foreach (TextBox field in new[] { width, height, colors, url, apiKey, contentId, interval })
            field.PropertyChanged += (_, change) =>
            {
                if (change.Property == TextBox.TextProperty) SaveSettings();
            };
        epdVersion.SelectionChanged += (_, _) => SaveSettings();
        start.Click += (_, _) => Start();
        stop.Click += (_, _) => Stop();
        protocol.ExchangeCompleted = exchange =>
            Message($"🌐  {exchange.Method} {exchange.Url} — {exchange.Status ?? "No response"}", exchange);
        Closed += (_, _) =>
        {
            Stop();
            bitmap?.Dispose();
            protocol.Dispose();
        };
    }

    private void UpdateScreenSize()
    {
        screen.Width = screenWidth / RenderScaling;
        screen.Height = screenHeight / RenderScaling;
        displayView.Width = screen.Width * zoomPercent / 100;
        displayView.Height = screen.Height * zoomPercent / 100;
        zoomReset.Content = $"{zoomPercent} %";
        zoomOut.IsEnabled = zoomPercent > 25;
        zoomIn.IsEnabled = zoomPercent < 400;
    }

    private void SetZoom(int percent)
    {
        zoomPercent = Math.Clamp(percent, 25, 400);
        UpdateScreenSize();
        SaveSettings();
    }

    private void LoadSettings()
    {
        try
        {
            string json = File.ReadAllText(SettingsPath);
            SavedSettings? saved = JsonSerializer.Deserialize<SavedSettings>(json, SettingsJsonOptions);
            if (saved is null || saved.Width is null || saved.Height is null || saved.Colors is null ||
                saved.Url is null || saved.ApiKey is null || saved.ContentId is null || saved.Interval is null ||
                saved.ZoomPercent is < 25 or > 400 || saved.ZoomPercent % 25 != 0 ||
                saved.EpdVersion is not (null or 1 or 2))
                throw new JsonException("Settings are incomplete or invalid.");

            width.Text = saved.Width;
            height.Text = saved.Height;
            colors.Text = saved.Colors;
            epdVersion.SelectedIndex = (saved.EpdVersion ?? 1) - 1;
            url.Text = saved.Url;
            apiKey.Text = saved.ApiKey;
            contentId.Text = saved.ContentId;
            interval.Text = saved.Interval;
            zoomPercent = saved.ZoomPercent;
        }
        catch (FileNotFoundException)
        {
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            status.Text = "Could not load settings.";
            Message($"Could not load settings: {error.Message}");
        }
    }

    private void SaveSettings()
    {
        var saved = new SavedSettings(width.Text ?? "", height.Text ?? "", colors.Text ?? "",
            url.Text ?? "", apiKey.Text ?? "", contentId.Text ?? "", interval.Text ?? "", zoomPercent,
            epdVersion.SelectedIndex + 1);
        string tempPath = Path.Combine(AppContext.BaseDirectory, $".settings-{Guid.NewGuid():N}.tmp");
        try
        {
            try
            {
                File.WriteAllText(tempPath, JsonSerializer.Serialize(saved, SettingsJsonOptions));
                File.Move(tempPath, SettingsPath, true);
            }
            finally
            {
                File.Delete(tempPath);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            status.Text = "Could not save settings.";
            Message($"Could not save settings: {error.Message}");
        }
    }

    private static void AddField(Panel panel, string label, Control field)
    {
        panel.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
        panel.Children.Add(field);
    }

    private void Message(string text, NetworkExchange? exchange = null)
    {
        log.Items.Add(new LogEntry($"{DateTime.Now:T}  {text}", exchange));
        log.ScrollIntoView(log.Items.Count - 1);
    }

    private void SetFieldsEnabled(bool enabled)
    {
        foreach (TextBox field in new[] { width, height, colors, url, apiKey, contentId, interval })
            field.IsEnabled = enabled;
        epdVersion.IsEnabled = enabled;
        start.IsEnabled = enabled;
        stop.IsEnabled = !enabled;
    }

    private void Start()
    {
        Settings settings;
        try
        {
            settings = SimulatorProtocol.ParseSettings(width.Text ?? "", height.Text ?? "", colors.Text ?? "",
                url.Text ?? "", apiKey.Text ?? "", contentId.Text ?? "", interval.Text ?? "",
                epdVersion.SelectedIndex + 1);
        }
        catch (ArgumentException error)
        {
            status.Text = error.Message;
            Message(error.Message);
            return;
        }
        image.Source = null;
        bitmap?.Dispose();
        bitmap = null;
        screenWidth = settings.Width;
        screenHeight = settings.Height;
        UpdateScreenSize();
        image.IsVisible = true;
        errorText.IsVisible = false;
        var cancellation = new CancellationTokenSource();
        active = cancellation;
        SetFieldsEnabled(false);
        Message("Simulation started.");
        _ = RunAsync(settings, cancellation);
    }

    private void Stop()
    {
        CancellationTokenSource? previous = active;
        if (previous is null) return;
        active = null;
        previous.Cancel();
        SetFieldsEnabled(true);
        status.Text = "Stopped; the last image remains visible.";
        Message("Simulation stopped.");
    }

    private async Task RunAsync(Settings settings, CancellationTokenSource cancellation)
    {
        string lastHash = "";
        int failures = 0;
        bool errorDisplayed = false;
        CancellationToken token = cancellation.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                int delay;
                status.Text = "Checking image...";
                Message("Requesting metadata.");
                try
                {
                    Metadata metadata = await protocol.GetMetadataAsync(settings, token);
                    token.ThrowIfCancellationRequested();
                    if (metadata.Hash == lastHash && !errorDisplayed)
                    {
                        Message("Image unchanged; download and refresh skipped.");
                    }
                    else
                    {
                        Message("Downloading and validating image.");
                        byte[] data = await protocol.GetImageAsync(settings, metadata, token);
                        byte[] pixels = await Task.Run(() => SimulatorProtocol.DecodeImage(settings, metadata, data), token);
                        token.ThrowIfCancellationRequested();
                        ShowImage(settings, pixels);
                        lastHash = metadata.Hash;
                        errorDisplayed = false;
                        Message("Image displayed successfully; hash saved.");
                    }
                    failures = 0;
                    delay = settings.Interval * 60;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception error) when (error is HttpRequestException or IOException or JsonException or
                                               InvalidDataException or OperationCanceledException or FormatException)
                {
                    if (token.IsCancellationRequested) break;
                    failures++;
                    string reason = error is OperationCanceledException ? "Request timed out." : error.Message;
                    Message($"Error ({failures}/5): {reason}");
                    if (failures < 5)
                    {
                        delay = 60;
                        Message("Retrying in one minute.");
                    }
                    else
                    {
                        if (!errorDisplayed)
                        {
                            ShowError();
                            errorDisplayed = true;
                            Message("Error shown on the display.");
                        }
                        failures = 0;
                        delay = 3600;
                        Message("Retrying in one hour.");
                    }
                }
                status.Text = $"Waiting until {DateTime.Now.AddSeconds(delay):g} for the next check.";
                await Task.Delay(TimeSpan.FromSeconds(delay), token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(active, cancellation))
            {
                active = null;
                SetFieldsEnabled(true);
            }
            cancellation.Dispose();
        }
    }

    private void ShowImage(Settings settings, byte[] pixels)
    {
        var next = new WriteableBitmap(new PixelSize(settings.Width, settings.Height),
            new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var buffer = next.Lock())
        {
            int rowSize = settings.Width * 4;
            for (int row = 0; row < settings.Height; row++)
                Marshal.Copy(pixels, row * rowSize, IntPtr.Add(buffer.Address, row * buffer.RowBytes), rowSize);
        }
        image.Source = next;
        bitmap?.Dispose();
        bitmap = next;
        image.IsVisible = true;
        errorText.IsVisible = false;
    }

    private void ShowError()
    {
        string retry = DateTime.UtcNow.AddHours(1).ToString("yyyy-MM-dd HH:mm");
        errorText.Text = $"Connection or image request failed.\n5 attempts failed.\nRetry: {retry} UTC\nRetry in one hour.\nPress EN to reboot.";
        image.IsVisible = false;
        errorText.IsVisible = true;
    }
}
