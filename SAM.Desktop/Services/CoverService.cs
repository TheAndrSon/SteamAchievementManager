using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SAM.Core.Models;
using SAM.Core.Storage;

namespace SAM.Desktop.Services;

public sealed class CoverService : IDisposable
{
    private readonly HttpClient _http;
    private readonly AppStorage _storage;
    private readonly SemaphoreSlim _gate = new(6, 6);
    private readonly ConcurrentDictionary<uint, Task<BitmapImage?>> _requests = new();

    public CoverService(AppStorage storage)
    {
        _storage = storage;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("SAM-Studio/8.0");
    }

    public Task<BitmapImage?> GetCoverAsync(GameSummary game)
    {
        return _requests.GetOrAdd(game.AppId, _ => LoadAsync(game));
    }

    private async Task<BitmapImage?> LoadAsync(GameSummary game)
    {
        string path = Path.Combine(_storage.CoversDirectory, $"{game.AppId}.jpg");        BitmapImage? cached = TryLoad(path);
        if (cached is not null)
        {
            return cached;
        }

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            foreach (string url in new[]
                     {
                         game.PortraitImageUrl,
                         game.HeaderImageUrl,
                         game.IconImageUrl,
                     })
            {
                try
                {
                    byte[] bytes = await _http.GetByteArrayAsync(url).ConfigureAwait(false);
                    if (bytes.Length < 512)
                    {
                        continue;
                    }

                    BitmapImage? image = Decode(bytes);
                    if (image is null)
                    {
                        continue;
                    }

                    await File.WriteAllBytesAsync(path, bytes).ConfigureAwait(false);
                    return image;
                }
                catch (HttpRequestException)
                {
                    // try the next image URL
                }
                catch (TaskCanceledException)
                {
                    return null;
                }
            }
        }
        finally
        {
            _gate.Release();
        }

        return null;
    }

    private static BitmapImage? TryLoad(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 260;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    private static BitmapImage? Decode(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 260;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        _http.Dispose();
        _gate.Dispose();
    }
}
