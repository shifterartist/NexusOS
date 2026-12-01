using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace Playnite.FullscreenApp.Store
{
    /// <summary>
    /// Store pictures on disk (%LOCALAPPDATA%\NexusOS\img): downloaded once, then shown instantly on every later start.
    /// Missing pictures (404) are remembered too, so a known-absent cover never costs a round trip again.
    /// Decoding happens off the UI thread, at the size the tile needs.
    /// </summary>
    internal static class ImgCache
    {
        private static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusOS", "img");
        private static readonly SemaphoreSlim slots = new SemaphoreSlim(8);
        private static readonly ConcurrentDictionary<string, Task<string>> inflight = new ConcurrentDictionary<string, Task<string>>();

        static ImgCache()
        {
            try { Directory.CreateDirectory(Dir); } catch { }
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit = Math.Max(ServicePointManager.DefaultConnectionLimit, 16);
        }

        private static string PathOf(string url)
        {
            using (var md5 = MD5.Create())
            {
                var h = md5.ComputeHash(Encoding.UTF8.GetBytes(url));
                return Path.Combine(Dir, BitConverter.ToString(h).Replace("-", string.Empty).ToLowerInvariant());
            }
        }

        public static bool IsCached(string url)
        {
            if (url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return true;
            var p = PathOf(url);
            return File.Exists(p) || File.Exists(p + ".miss");
        }

        /// <summary>Local file of the picture, downloading it when needed; null when the server has none.</summary>
        public static Task<string> GetAsync(string url)
        {
            if (url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return Task.FromResult(new Uri(url).LocalPath);
            var p = PathOf(url);
            if (File.Exists(p)) return Task.FromResult(p);
            if (File.Exists(p + ".miss")) return Task.FromResult<string>(null);
            return inflight.GetOrAdd(url, u => Task.Run(async () =>
            {
                await slots.WaitAsync();
                try
                {
                    using (var c = new WebClient())
                    {
                        c.Headers[HttpRequestHeader.UserAgent] = "Mozilla/5.0";
                        var data = await c.DownloadDataTaskAsync(u);
                        var tmp = p + ".tmp" + Thread.CurrentThread.ManagedThreadId;
                        File.WriteAllBytes(tmp, data);
                        if (File.Exists(p)) File.Delete(tmp); else File.Move(tmp, p);
                        return p;
                    }
                }
                catch (WebException e) when ((e.Response as HttpWebResponse)?.StatusCode == HttpStatusCode.NotFound)
                {
                    try { File.WriteAllText(p + ".miss", string.Empty); } catch { }
                    return null;
                }
                catch
                {
                    return null;
                }
                finally
                {
                    slots.Release();
                    inflight.TryRemove(u, out _);
                }
            }));
        }

        /// <summary>Decodes a local picture (any thread), frozen so the UI thread can use it.</summary>
        public static BitmapSource Decode(string path, int width)
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bmp.UriSource = new Uri(path);
                if (width > 0) bmp.DecodePixelWidth = width;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                try { File.Delete(path); } catch { }
                return null;
            }
        }
    }
}
