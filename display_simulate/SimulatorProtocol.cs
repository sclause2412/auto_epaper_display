using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Media;

namespace DisplaySimulator;

internal sealed record Settings(
    int Width, int Height, string[] Colors, Color[] Palette, string BaseUrl,
    string ApiKey, string ContentId, int Interval, int Version)
{
    public int PlaneBytes => (Width * Height + 7) / 8;
    public int V1ImageBytes => 5 + PlaneBytes * Colors.Length;
}

internal sealed record Metadata(string Hash, string ResponseId, int Size);

internal sealed record NetworkExchange(
    DateTime Started, string Method, string Url, string RequestHeaders, string RequestBody,
    string? Status, string ResponseHeaders, byte[] ResponseBody, bool ResponseIncomplete, string? Error);

internal sealed class SimulatorProtocol : IDisposable
{
    private readonly HttpClient client;

    public Action<NetworkExchange>? ExchangeCompleted { get; set; }

    public SimulatorProtocol(HttpMessageHandler? handler = null)
    {
        client = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(15)
        };
    }

    public static Settings ParseSettings(string widthText, string heightText, string colorsText,
        string urlText, string apiKey, string contentIdText, string intervalText, int version)
    {
        if (!int.TryParse(widthText, out int width) || width is < 1 or > 4096 ||
            !int.TryParse(heightText, out int height) || height is < 1 or > 4096)
            throw new ArgumentException("Width and height must be between 1 and 4096 pixels.");
        if (!int.TryParse(intervalText, out int interval) || interval is < 1 or > 1440)
            throw new ArgumentException("The refresh interval must be between 1 and 1440 minutes.");
        if (version is not (1 or 2))
            throw new ArgumentException("The EPD version must be 1 or 2.");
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
            apiKey, contentId.ToString(CultureInfo.InvariantCulture), interval, version);
        if (settings.V1ImageBytes > 32 * 1024 * 1024)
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
        DateTime started = DateTime.Now;
        string requestBody = await request.Content.ReadAsStringAsync(token);
        _ = request.Content.Headers.ContentLength;
        string requestHeaders = FormatHeaders(request.Headers, request.Content.Headers);
        string? status = null;
        string responseHeaders = "";
        string? captureError = null;
        bool bodyFullyRead = false;
        byte[]? body = null;
        using var captured = new MemoryStream();
        try
        {
            using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            status = $"HTTP/{response.Version} {(int)response.StatusCode} {response.ReasonPhrase}";
            responseHeaders = FormatHeaders(response.Headers, response.Content.Headers);
            string? validationError = response.StatusCode != HttpStatusCode.OK
                ? $"{operation}: HTTP {(int)response.StatusCode}."
                : response.Content.Headers.ContentLength is long declared && declared > limit
                    ? $"{operation}: response is too large."
                    : null;
            try
            {
                await using Stream input = await response.Content.ReadAsStreamAsync(token);
                byte[] buffer = new byte[8192];
                int count;
                while ((count = await input.ReadAsync(buffer, token)) != 0)
                {
                    captured.Write(buffer, 0, count);
                    if (validationError is null && captured.Length > limit)
                        validationError = $"{operation}: response is too large.";
                }
                bodyFullyRead = response.Content.Headers.ContentLength is not long length || captured.Length == length;
            }
            catch (Exception error) when (validationError is not null &&
                                          (error is IOException or HttpRequestException or OperationCanceledException))
            {
                captureError = $"Could not fully read response body: {error.Message}";
            }
            if (validationError is not null)
                throw new InvalidDataException(validationError);
            if (!bodyFullyRead)
                throw new InvalidDataException($"{operation}: response is incomplete.");
            return body = captured.ToArray();
        }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException or OperationCanceledException)
        {
            captureError = captureError is null ? error.Message : $"{error.Message}\n{captureError}";
            throw;
        }
        finally
        {
            ExchangeCompleted?.Invoke(new NetworkExchange(started, request.Method.Method, request.RequestUri!.ToString(),
                requestHeaders, requestBody, status, responseHeaders, body ?? captured.ToArray(),
                status is not null && !bodyFullyRead, captureError));
        }
    }

    private static string FormatHeaders(params System.Net.Http.Headers.HttpHeaders[] groups) =>
        string.Join("\n", groups.SelectMany(group => group)
            .Select(header => $"{header.Key}: {string.Join(", ", header.Value)}"));

    public async Task<Metadata> GetMetadataAsync(Settings settings, CancellationToken token)
    {
        var parameters = new Dictionary<string, string>
        {
            ["content_id"] = settings.ContentId,
            ["width"] = settings.Width.ToString(CultureInfo.InvariantCulture),
            ["height"] = settings.Height.ToString(CultureInfo.InvariantCulture),
            ["colors"] = string.Join('|', settings.Colors)
        };
        if (settings.Version >= 2)
            parameters["version"] = settings.Version.ToString(CultureInfo.InvariantCulture);

        byte[] data = await PostAsync(settings, "current", parameters, 2047, token);
        using JsonDocument document = JsonDocument.Parse(data);
        JsonElement json = document.RootElement;
        int minimumSize = settings.Version == 1
            ? settings.V1ImageBytes
            : 10 + settings.Colors.Length * 5;
        bool versionMatches = json.ValueKind == JsonValueKind.Object &&
            (settings.Version < 2 ||
             (json.TryGetProperty("version", out JsonElement version) &&
              version.ValueKind == JsonValueKind.Number &&
              version.TryGetInt32(out int responseVersion) && responseVersion == settings.Version));
        if (json.ValueKind != JsonValueKind.Object ||
            !json.TryGetProperty("width", out JsonElement width) || width.ValueKind != JsonValueKind.Number || !width.TryGetInt32(out int w) || w != settings.Width ||
            !json.TryGetProperty("height", out JsonElement height) || height.ValueKind != JsonValueKind.Number || !height.TryGetInt32(out int h) || h != settings.Height ||
            !json.TryGetProperty("size", out JsonElement size) || size.ValueKind != JsonValueKind.Number || !size.TryGetInt32(out int s) ||
            s < minimumSize || s > 32 * 1024 * 1024 || (settings.Version == 1 && s != settings.V1ImageBytes) ||
            !json.TryGetProperty("format", out JsonElement format) || format.ValueKind != JsonValueKind.String || format.GetString() != "EPD2" ||
            !versionMatches ||
            !json.TryGetProperty("hash", out JsonElement hash) || hash.ValueKind != JsonValueKind.String ||
            !json.TryGetProperty("response_id", out JsonElement id) || id.ValueKind != JsonValueKind.String ||
            !IsHash(hash.GetString()) || !IsHash(id.GetString()))
            throw new InvalidDataException("Invalid EPD2 metadata.");
        return new Metadata(hash.GetString()!.ToLowerInvariant(), id.GetString()!.ToLowerInvariant(), s);
    }

    private static bool IsHash(string? value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);

    public async Task<byte[]> GetImageAsync(Settings settings, Metadata metadata, CancellationToken token) =>
        await PostAsync(settings, "image", new() { ["response_id"] = metadata.ResponseId }, metadata.Size, token);

    public static byte[] DecodeImage(Settings settings, Metadata metadata, byte[] data)
    {
        if (data.Length != metadata.Size)
            throw new InvalidDataException("The EPD2 file has an incorrect length.");
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(data)), metadata.Hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The image SHA-256 hash does not match.");

        byte[] pixels = new byte[settings.Width * settings.Height * 4];
        byte[] occupied = new byte[settings.PlaneBytes];
        Array.Fill(pixels, (byte)255);
        if (settings.Version == 1)
        {
            DecodeV1(settings, data, pixels, occupied);
        }
        else
        {
            DecodeV2(settings, data, pixels, occupied);
        }
        return pixels;
    }

    private static void DecodeV1(Settings settings, byte[] data, byte[] pixels, byte[] occupied)
    {
        if (data.Length != settings.V1ImageBytes ||
            ReadUInt16(data, 0) != settings.Width || ReadUInt16(data, 2) != settings.Height ||
            data[4] != settings.Colors.Length)
            throw new InvalidDataException("The EPD2 header does not match the display configuration.");

        for (int plane = 0; plane < settings.Colors.Length; plane++)
            ApplyPlane(settings, plane, data.AsSpan(5 + plane * settings.PlaneBytes, settings.PlaneBytes), pixels, occupied);
    }

    private static void DecodeV2(Settings settings, byte[] data, byte[] pixels, byte[] occupied)
    {
        if (data.Length < 10 || data[0] != (byte)'E' || data[1] != (byte)'P' || data[2] != (byte)'D' ||
            data[3] != (byte)'2' || data[4] != 2 ||
            ReadUInt16(data, 5) != settings.Width || ReadUInt16(data, 7) != settings.Height ||
            data[9] != settings.Colors.Length)
            throw new InvalidDataException("The EPD2 v2 header does not match the display configuration.");

        int offset = 10;
        for (int plane = 0; plane < settings.Colors.Length; plane++)
        {
            if (data.Length - offset < 4)
                throw new InvalidDataException("The EPD2 v2 file has a truncated plane record.");
            uint payloadLength = ReadUInt32(data, offset);
            offset += 4;
            if (payloadLength > (uint)(data.Length - offset))
                throw new InvalidDataException("The EPD2 v2 plane payload is truncated.");
            byte[] decoded = DecodePlaneV2(data.AsSpan(offset, (int)payloadLength), settings.PlaneBytes);
            offset += (int)payloadLength;
            ApplyPlane(settings, plane, decoded, pixels, occupied);
        }
        if (offset != data.Length)
            throw new InvalidDataException("The EPD2 v2 file contains trailing data.");
    }

    private static byte[] DecodePlaneV2(ReadOnlySpan<byte> payload, int planeSize)
    {
        byte[] plane = new byte[planeSize];
        int source = 0;
        int destination = 0;
        while (source < payload.Length)
        {
            byte control = payload[source++];
            int type = control >> 6;
            if (type == 2)
            {
                int templateLength = control & 0x3f;
                if (source >= payload.Length)
                    throw new InvalidDataException("The EPD2 v2 copy block is truncated.");
                int repetitions = payload[source++];
                if (templateLength > payload.Length - source)
                    throw new InvalidDataException("The EPD2 v2 copy template is truncated.");
                int emitted = templateLength * repetitions;
                if (emitted > planeSize - destination)
                    throw new InvalidDataException("The EPD2 v2 block exceeds the decoded plane size.");
                ReadOnlySpan<byte> template = payload.Slice(source, templateLength);
                source += templateLength;
                for (int repetition = 0; repetition < repetitions; repetition++)
                {
                    template.CopyTo(plane.AsSpan(destination));
                    destination += templateLength;
                }
                continue;
            }

            int length = control & 0x1f;
            bool extended = (control & 0x20) != 0;
            if (length > planeSize)
                throw new InvalidDataException("The EPD2 v2 block length exceeds the plane size.");
            if (extended)
            {
                bool more;
                do
                {
                    if (source >= payload.Length)
                        throw new InvalidDataException("The EPD2 v2 block length is truncated.");
                    byte lengthByte = payload[source++];
                    int digit = lengthByte & 0x7f;
                    if (length > planeSize / 128 ||
                        (length == planeSize / 128 && digit > planeSize % 128))
                        throw new InvalidDataException("The EPD2 v2 block length exceeds the plane size.");
                    length = length * 128 + digit;
                    more = (lengthByte & 0x80) != 0;
                } while (more);
            }
            if (length > planeSize - destination)
                throw new InvalidDataException("The EPD2 v2 block exceeds the decoded plane size.");

            switch (type)
            {
                case 0:
                    if (length > payload.Length - source)
                        throw new InvalidDataException("The EPD2 v2 literal block is truncated.");
                    payload.Slice(source, length).CopyTo(plane.AsSpan(destination));
                    source += length;
                    destination += length;
                    break;
                case 1:
                    if (source >= payload.Length)
                        throw new InvalidDataException("The EPD2 v2 repeat block is truncated.");
                    plane.AsSpan(destination, length).Fill(payload[source++]);
                    destination += length;
                    break;
                case 3:
                    destination += length;
                    break;
            }
        }

        if (destination != planeSize)
            throw new InvalidDataException("The EPD2 v2 plane has an incorrect decoded length.");
        return plane;
    }

    private static void ApplyPlane(Settings settings, int planeIndex, ReadOnlySpan<byte> plane,
        byte[] pixels, byte[] occupied)
    {
        int pixelCount = settings.Width * settings.Height;
        int remainder = pixelCount % 8;
        if (remainder != 0 && (plane[^1] & (0xff << remainder)) != 0)
            throw new InvalidDataException("The EPD2 plane has nonzero padding bits.");

        for (int pixel = 0; pixel < pixelCount; pixel++)
        {
            byte bit = (byte)(1 << (pixel % 8));
            int byteIndex = pixel / 8;
            if ((plane[byteIndex] & bit) == 0)
                continue;
            if ((occupied[byteIndex] & bit) != 0)
                throw new InvalidDataException("A pixel is set in multiple color planes.");
            occupied[byteIndex] |= bit;
            Color color = settings.Palette[planeIndex];
            int offset = pixel * 4;
            pixels[offset] = color.B;
            pixels[offset + 1] = color.G;
            pixels[offset + 2] = color.R;
            pixels[offset + 3] = 255;
        }
    }

    private static int ReadUInt16(byte[] data, int offset) => data[offset] * 256 + data[offset + 1];

    private static uint ReadUInt32(byte[] data, int offset) =>
        ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) |
        ((uint)data[offset + 2] << 8) | data[offset + 3];

    public void Dispose() => client.Dispose();
}
