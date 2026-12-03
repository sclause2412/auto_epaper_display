using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Media;

namespace DisplaySimulator;

internal sealed record Settings(
    int Width, int Height, string[] Colors, Color[] Palette, string BaseUrl,
    string ApiKey, string ContentId, int Interval)
{
    public int PlaneBytes => (Width * Height + 7) / 8;
    public int ImageBytes => 5 + PlaneBytes * Colors.Length;
}

internal sealed record Metadata(string Hash, string ResponseId);

internal sealed class SimulatorProtocol : IDisposable
{
    private readonly HttpClient client;

    public SimulatorProtocol(HttpMessageHandler? handler = null)
    {
        client = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(15)
        };
    }

    public static Settings ParseSettings(string widthText, string heightText, string colorsText,
        string urlText, string apiKey, string contentIdText, string intervalText)
    {
        if (!int.TryParse(widthText, out int width) || width is < 1 or > 4096 ||
            !int.TryParse(heightText, out int height) || height is < 1 or > 4096)
            throw new ArgumentException("Width and height must be between 1 and 4096 pixels.");
        if (!int.TryParse(intervalText, out int interval) || interval is < 1 or > 1440)
            throw new ArgumentException("The refresh interval must be between 1 and 1440 minutes.");
        if (!Regex.IsMatch(contentIdText, @"^[0-9]+$") ||
            !long.TryParse(contentIdText, NumberStyles.None, CultureInfo.InvariantCulture, out long contentId))
            throw new ArgumentException("The content ID must be a non-negative 64-bit integer.");
        if (urlText.Length > 256 || !Uri.TryCreate(urlText, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment) || urlText.Any(c => char.IsWhiteSpace(c) || c is '\\' or '@' or '?' or '#'))
            throw new ArgumentException("The server URL must be an HTTP(S) base URL without credentials, a query or a fragment.");
        if (apiKey.Length is < 1 or > 256 || apiKey.Any(c => c is '\r' or '\n'))
            throw new ArgumentException("The API key must be between 1 and 256 characters long and must not contain line breaks.");

        string[] colors = colorsText.Split('|').Select(color => color.Trim().ToLowerInvariant()).ToArray();
        if (colors.Length > 255 || colors.Distinct().Count() != colors.Length ||
            colors.Any(color => !Regex.IsMatch(color, @"^[a-z]+$")))
            throw new ArgumentException("Colors must be unique color names separated by |.");
        Color[] palette;
        try
        {
            palette = colors.Select(Color.Parse).ToArray();
        }
        catch (FormatException)
        {
            throw new ArgumentException("At least one color name is unknown.");
        }
        if (palette.Any(color => color.A != 255))
            throw new ArgumentException("Colors must be fully opaque.");

        var settings = new Settings(width, height, colors, palette, uri.AbsoluteUri.TrimEnd('/'),
            apiKey, contentId.ToString(CultureInfo.InvariantCulture), interval);
        if (settings.ImageBytes > 32 * 1024 * 1024)
            throw new ArgumentException("The EPD2 file must not exceed 32 MiB.");
        return settings;
    }

    private async Task<byte[]> PostAsync(Settings settings, string operation,
        Dictionary<string, string> parameters, int limit, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        token = timeout.Token;
        using var request = new HttpRequestMessage(HttpMethod.Post, settings.BaseUrl + "/api/display/" + operation);
        request.Headers.Add("X-API-Key", settings.ApiKey);
        request.Content = new FormUrlEncodedContent(parameters);
        using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new InvalidDataException($"{operation}: HTTP {(int)response.StatusCode}.");
        if (response.Content.Headers.ContentLength is long declared && declared > limit)
            throw new InvalidDataException($"{operation}: response is too large.");
        await using Stream input = await response.Content.ReadAsStreamAsync(token);
        using var output = new MemoryStream();
        byte[] buffer = new byte[8192];
        int count;
        while ((count = await input.ReadAsync(buffer, token)) != 0)
        {
            if (output.Length + count > limit)
                throw new InvalidDataException($"{operation}: response is too large.");
            output.Write(buffer, 0, count);
        }
        if (response.Content.Headers.ContentLength is long length && output.Length != length)
            throw new InvalidDataException($"{operation}: response is incomplete.");
        return output.ToArray();
    }

    public async Task<Metadata> GetMetadataAsync(Settings settings, CancellationToken token)
    {
        byte[] data = await PostAsync(settings, "current", new()
        {
            ["content_id"] = settings.ContentId,
            ["width"] = settings.Width.ToString(CultureInfo.InvariantCulture),
            ["height"] = settings.Height.ToString(CultureInfo.InvariantCulture),
            ["colors"] = string.Join('|', settings.Colors)
        }, 2047, token);
        using JsonDocument document = JsonDocument.Parse(data);
        JsonElement json = document.RootElement;
        if (json.ValueKind != JsonValueKind.Object ||
            !json.TryGetProperty("width", out JsonElement width) || width.ValueKind != JsonValueKind.Number || !width.TryGetInt32(out int w) || w != settings.Width ||
            !json.TryGetProperty("height", out JsonElement height) || height.ValueKind != JsonValueKind.Number || !height.TryGetInt32(out int h) || h != settings.Height ||
            !json.TryGetProperty("size", out JsonElement size) || size.ValueKind != JsonValueKind.Number || !size.TryGetInt32(out int s) || s != settings.ImageBytes ||
            !json.TryGetProperty("format", out JsonElement format) || format.ValueKind != JsonValueKind.String || format.GetString() != "EPD2" ||
            !json.TryGetProperty("hash", out JsonElement hash) || hash.ValueKind != JsonValueKind.String ||
            !json.TryGetProperty("response_id", out JsonElement id) || id.ValueKind != JsonValueKind.String ||
            !IsHash(hash.GetString()) || !IsHash(id.GetString()))
            throw new InvalidDataException("Invalid EPD2 metadata.");
        return new Metadata(hash.GetString()!.ToLowerInvariant(), id.GetString()!.ToLowerInvariant());
    }

    private static bool IsHash(string? value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);

    public async Task<byte[]> GetImageAsync(Settings settings, Metadata metadata, CancellationToken token) =>
        await PostAsync(settings, "image", new() { ["response_id"] = metadata.ResponseId }, settings.ImageBytes, token);

    public static byte[] DecodeImage(Settings settings, Metadata metadata, byte[] data)
    {
        if (data.Length != settings.ImageBytes)
            throw new InvalidDataException("The EPD2 file has an incorrect length.");
        if ((data[0] * 256 + data[1]) != settings.Width ||
            (data[2] * 256 + data[3]) != settings.Height || data[4] != settings.Colors.Length)
            throw new InvalidDataException("The EPD2 header does not match the display configuration.");
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(data)), metadata.Hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The image SHA-256 hash does not match.");

        byte[] pixels = new byte[settings.Width * settings.Height * 4];
        for (int pixel = 0; pixel < settings.Width * settings.Height; pixel++)
        {
            Color color = Colors.White;
            bool hasColor = false;
            for (int plane = 0; plane < settings.Colors.Length; plane++)
            {
                if ((data[5 + plane * settings.PlaneBytes + pixel / 8] & (1 << (pixel % 8))) == 0)
                    continue;
                if (hasColor)
                    throw new InvalidDataException("A pixel is set in multiple color planes.");
                color = settings.Palette[plane];
                hasColor = true;
            }
            int offset = pixel * 4;
            pixels[offset] = color.B;
            pixels[offset + 1] = color.G;
            pixels[offset + 2] = color.R;
            pixels[offset + 3] = 255;
        }
        return pixels;
    }

    public void Dispose() => client.Dispose();
}
