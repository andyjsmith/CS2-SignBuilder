using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Colossal.UI;
using Game.SceneFlow;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace SignBuilder.Rendering
{
    /// <summary>A sign face baked to a texture, with its physical size.</summary>
    public sealed class BakedFace
    {
        public Texture2D Texture;
        public float WidthMeters;
        public float HeightMeters;
        public float PixelsPerInch;
        public bool FromCache;
        public string Key;
        /// <summary>What glows at night (LED lettering) on a transparent background, the face's size; null if nothing does.</summary>
        public Texture2D Glow;
    }

    /// <summary>
    /// Bakes sign designs (JSON, see Resources/Renderer/renderer.js) into textures with the game's
    /// Gameface UI engine, off-screen.
    ///
    /// The renderer page is loaded once; each design is pushed with View.ExecuteScript. The sign is
    /// drawn top-left on a transparent page and its pixel bounding box gives the physical size, so
    /// nothing has to be read back from JavaScript. Results are cached as PNGs keyed by a hash of the
    /// design, the resolution and the renderer sources, so a design is only ever rendered once.
    ///
    /// Drawing recipe (proven in the Phase 0 spikes): the view gets a dummy, disabled camera so the
    /// UISystem never draws or blits it; it is sized and enabled explicitly, and we issue
    /// BackendBeginFrame / DrawView / BackendEndFrame ourselves from endFrameRendering.
    /// </summary>
    public sealed class SignFaceBaker : IDisposable
    {
        private const string kHost = "signbuilder";
        private const int kViewWidth = 2048;
        private const int kViewHeight = 1024;
        private const float kMetersPerInch = 0.0254f;

        private readonly string m_ResourcesDir;
        private readonly string m_CacheDir;
        private readonly string m_RendererVersion;
        private UISystem m_UISystem;
        private UIView m_View;
        private Camera m_DummyCamera;
        private RenderTexture m_CameraTarget;
        private MethodInfo m_SendRenderEvent;
        private object m_BeginFrame;
        private object m_EndFrame;
        private bool m_Loaded;
        private bool m_Drawing;

        public SignFaceBaker(string resourcesDir, string cacheDir)
        {
            m_ResourcesDir = resourcesDir;
            m_CacheDir = cacheDir;
            Directory.CreateDirectory(m_CacheDir);
            // Any change to the renderer sources invalidates every cached face.
            var rendererDir = Path.Combine(resourcesDir, "Renderer");
            m_RendererVersion = Hash(File.ReadAllText(Path.Combine(rendererDir, "renderer.js")) + File.ReadAllText(Path.Combine(rendererDir, "renderer.css")));
        }

        public string LastError { get; private set; }

        /// <summary>How the last face was produced: "script" (ExecuteScript) or "reload" (URL navigation).</summary>
        public string LastMode { get; private set; }

#if TESTS
        /// <summary>Lit pixels in the last glow pass (diagnostics for the tests).</summary>
        public int LastGlowPixels { get; private set; }

        /// <summary>Scripts pushed into the off-screen page, and frames it was drawn (leak-e2e: both stay 0 when idle).</summary>
        public int ScriptRuns { get; set; }
        public int DrawnFrames { get; set; }
#endif

        /// <summary>Whether ExecuteScript re-rendering works in this game build; null until first tried.</summary>
        public bool? ScriptMode { get; private set; }

        /// <summary>Diagnostics for the ExecuteScript path (it did not repaint in the first Phase 1 runs).</summary>
        public string ScriptProbe { get; private set; }

        private bool m_UseB;

        /// <summary>Bakes <paramref name="design"/> and yields until <paramref name="onDone"/> has been called (with null on failure).</summary>
        /// <summary>
        /// Bakes a design. There is one off-screen view, so bakes take turns: several started at once (one per sign
        /// of a gantry) would otherwise all read back whichever sign the view drew last.
        /// </summary>
        public IEnumerator Bake(JObject design, float pixelsPerInch, Action<BakedFace> onDone)
        {
            while (m_Busy) yield return null;
            m_Busy = true;
            var start = Time.realtimeSinceStartup;
            var startFrame = Time.frameCount;
            var cold = m_View == null;
            m_Timings.Clear();
            LastError = null;
            // Whatever goes wrong, the caller hears about it and the next bake can start.
            var answered = false;
            void Answer(BakedFace face)
            {
                if (answered) return;
                answered = true;
                onDone(face);
            }
            var inner = Core.Coroutines.Guarded(BakeOne(design, pixelsPerInch, Answer), e =>
            {
                Mod.log.Warn(e, "Drawing a sign failed");
                LastError = e.Message;
                m_Drawing = false;
                Answer(null);
            });
            try
            {
                while (inner.MoveNext()) yield return inner.Current;
            }
            finally
            {
                m_Busy = false;
                var seconds = Time.realtimeSinceStartup - start;
                // Where the time went: the frames waited (slow frames are the game's, or another mod's) and our own work.
                if (seconds > 1f)
                {
                    Mod.log.Info($"Bake took {seconds:F1} s over {Time.frameCount - startFrame} frames (mode {LastMode}{(cold ? ", first bake: renderer started" : "")}" +
                        $"{(LastError != null ? ", " + LastError : "")}; {m_Timings}); legend: {Legend(design)}");
                }
                Core.SignBuilderRuntime.Mark("bake finished");
            }
        }

        /// <summary>
        /// Starts the off-screen renderer ahead of the first bake (after a city loads), so placing the first sign
        /// does not wait for it.
        /// </summary>
        public IEnumerator Warmup()
        {
            if (m_View != null || m_Busy) yield break;
            m_Busy = true;
            var start = Time.realtimeSinceStartup;
            var inner = Core.Coroutines.Guarded(Initialize(), e =>
            {
                Mod.log.Warn(e, "Starting the sign renderer failed");
                LastError = e.Message;
            });
            try
            {
                while (inner.MoveNext()) yield return inner.Current;
            }
            finally
            {
                m_Busy = false;
                Mod.log.Info(m_Loaded ? $"Sign renderer ready in {Time.realtimeSinceStartup - start:F1} s" : $"The sign renderer did not start: {LastError}");
            }
        }

        private bool m_Busy;
        private readonly StringBuilder m_Timings = new();

        /// <summary>Times one synchronous step of a bake (reported with slow bakes).</summary>
        private T Timed<T>(string step, Func<T> work)
        {
            Core.SignBuilderRuntime.Mark("bake: " + step);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var result = work();
            if (m_Timings.Length > 0) m_Timings.Append(", ");
            m_Timings.Append($"{step} {watch.ElapsedMilliseconds} ms");
            return result;
        }

        private static string Legend(JObject design)
        {
            var texts = design.SelectTokens("$..text").Select(t => (string)t).Where(t => !string.IsNullOrEmpty(t)).Take(3);
            return string.Join(" / ", texts);
        }

        /// <summary>Whether a design has anything lit (LED lettering: a message board, or LED text parts).</summary>
        private static bool Glows(JObject design) =>
            (string)design["board"] == "led" || design.SelectTokens("$..type").Any(t => (string)t == "led");

        /// <summary>Bumped when cached faces must not be reused (part of every face's cache key).</summary>
        private const int kCacheVersion = 5;

        private IEnumerator BakeOne(JObject design, float pixelsPerInch, Action<BakedFace> onDone)
        {
            // The design carries its theme (fonts, colors, plates), so theme changes rebake too.
            var json = Core.Themes.ForRender(design).ToString(Formatting.None);
            var key = Hash($"{kCacheVersion}|{m_RendererVersion}|{pixelsPerInch}|{json}");
            var cached = TryLoadCached(key);
            if (cached != null)
            {
                onDone(cached);
                yield break;
            }

            // A renderer whose page did not load (now, or for an earlier sign) starts over.
            if (!m_Loaded) TearDown();
            if (m_View == null) yield return Initialize();
            if (!m_Loaded)
            {
                TearDown();
                onDone(null);
                yield break;
            }

            // Re-render smaller if the sign does not fit the view.
            for (var attempt = 0; attempt < 4; attempt++)
            {
                var ppiText = pixelsPerInch.ToString(System.Globalization.CultureInfo.InvariantCulture);
                byte[] pixels = null;
                int width = 0, height = 0;
                var bounds = default(RectInt);
                var found = false;

                // Fast path: push the design into the already-loaded page.
                if (ScriptMode != false)
                {
                    ScriptProbe = $"readyForBindings={m_View.View.IsReadyForBindings()}";
#if TESTS
                    ScriptRuns++;
#endif
                    Timed("script", () => { m_View.View.ExecuteScript($"window.hsRender({json}, {ppiText});"); return 0; });
                    yield return DrawFrames(4);
                    int w = 0, h = 0;
                    pixels = Timed("readback", () => Readback(out w, out h));
                    width = w;
                    height = h;
                    var b = default(RectInt);
                    found = pixels != null && Timed("bounds", () => FindBounds(pixels, w, h, out b));
                    bounds = b;
                    if (ScriptMode == null) ScriptMode = found;
                }

                // Fallback: load the page again, alternating between two identical pages so it is a full navigation, and
                // draw the design there. (Where scripts never draw, the design goes in the URL hash instead, escaped in
                // pieces: a design carries its whole theme, more than Uri.EscapeDataString takes at once.)
                if (!found)
                {
                    m_Loaded = false;
                    m_UseB = !m_UseB;
                    var page = $"coui://{kHost}/Renderer/{(m_UseB ? "renderer-b.html" : "renderer.html")}";
                    m_View.url = ScriptMode == true ? page : $"{page}#{ppiText}|{Escape(json)}";
                    var deadline = Time.realtimeSinceStartup + 8f;
                    while (!m_Loaded && Time.realtimeSinceStartup < deadline) yield return null;
                    if (!m_Loaded)
                    {
                        LastError ??= "the renderer page did not load";
                        break;
                    }
                    yield return new WaitForSecondsRealtime(0.5f);
                    if (ScriptMode == true) m_View.View.ExecuteScript($"window.hsRender({json}, {ppiText});");
                    yield return DrawFrames(6);
                    pixels = Readback(out width, out height);
                    found = pixels != null && FindBounds(pixels, width, height, out bounds);
                    LastMode = "reload";
                }
                else
                {
                    LastMode = "script";
                }

                if (pixels == null) { LastError = "GPU readback failed"; break; }
                if (!found) { LastError = "there is nothing on it to draw"; break; }
                // The sign is anchored top-left (row height-1 after the flip); touching the right edge
                // or the bottom row means it was clipped.
                if (bounds.xMax >= width || bounds.yMin <= 0)
                {
                    pixelsPerInch *= 0.7f;
                    continue;
                }

                // Padded with transparent pixels (cut out, and not part of the panel's shape) to a multiple of 8 each
                // way: block-compressed textures need multiples of 4, and the glow map is half the size.
                var crop = bounds;
                var paddedWidth = (bounds.width + 7) / 8 * 8;
                var paddedHeight = (bounds.height + 7) / 8 * 8;
                if (bounds.x + paddedWidth <= width && bounds.yMax - paddedHeight >= 0)
                {
                    crop = new RectInt(bounds.x, bounds.yMax - paddedHeight, paddedWidth, paddedHeight);
                }
                var face = new BakedFace
                {
                    Texture = Timed("crop", () => Crop(pixels, width, crop)),
                    PixelsPerInch = pixelsPerInch,
                    WidthMeters = crop.width / pixelsPerInch * kMetersPerInch,
                    HeightMeters = crop.height / pixelsPerInch * kMetersPerInch,
                    Key = key,
                };
                // What glows at night: the same layout drawn again with only the LED lettering showing.
                if (LastMode == "script" && Glows(design))
                {
#if TESTS
                    ScriptRuns++;
#endif
                    Timed("glow script", () => { m_View.View.ExecuteScript($"window.hsRender({json}, {ppiText}, true);"); return 0; });
                    yield return DrawFrames(4);
                    int gw = 0, gh = 0;
                    var lit = Timed("glow readback", () => Readback(out gw, out gh));
                    if (lit != null && gw == width && gh == height)
                    {
                        face.Glow = Timed("glow crop", () => Crop(lit, width, crop));
#if TESTS
                        LastGlowPixels = 0;
                        for (var i = 3; i < lit.Length; i += 4) if (lit[i] > 0) LastGlowPixels++;
#endif
                    }
                }
                Timed("save", () => { Save(key, face); return 0; });
                onDone(face);
                yield break;
            }
            onDone(null);
        }

        private static string Escape(string text)
        {
            const int piece = 16000;
            var result = new StringBuilder(text.Length * 2);
            for (var i = 0; i < text.Length;)
            {
                var length = Math.Min(piece, text.Length - i);
                if (i + length < text.Length && char.IsHighSurrogate(text[i + length - 1])) length--;
                result.Append(Uri.EscapeDataString(text.Substring(i, length)));
                i += length;
            }
            return result.ToString();
        }

        private IEnumerator Initialize()
        {
            m_Loaded = false;
            m_UISystem = GameManager.instance.userInterface.view.uiSystem;
            m_UISystem.AddHostLocation(kHost, m_ResourcesDir, shouldWatch: false);
            // Player themes (fonts, plate artwork) load from ModsData.
            System.IO.Directory.CreateDirectory(Core.SignBuilderRuntime.DataDir);
            m_UISystem.AddHostLocation(Core.Themes.DataHost, Core.SignBuilderRuntime.DataDir, shouldWatch: false);
            foreach (var (host, dir) in Core.Themes.ModHosts) m_UISystem.AddHostLocation(host, dir, shouldWatch: false);

            var go = new GameObject("SignBuilder.SignFaceBakerCamera");
            Object.DontDestroyOnLoad(go);
            m_DummyCamera = go.AddComponent<Camera>();
            m_DummyCamera.enabled = false;
            m_DummyCamera.cullingMask = 0;
            // The view takes its size from this camera, and the camera from its target, so the view is created at full
            // size. Without a camera size the view's first texture is 0x0, which crashes some graphics drivers. The
            // camera is disabled and never renders; the target only gives it a size (and is the smallest format).
            m_CameraTarget = new RenderTexture(kViewWidth, kViewHeight, 0, RenderTextureFormat.R8) { name = "SignBuilder.SignFaceBakerCameraTarget" };
            m_DummyCamera.targetTexture = m_CameraTarget;

            var renderEvents = Type.GetType("cohtml.RenderEvents, Cohtml.Runtime");
            var eventType = Type.GetType("cohtml.RenderEventType, Cohtml.Runtime");
            m_SendRenderEvent = renderEvents?.GetMethod("SendRenderEvent", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (m_SendRenderEvent == null || eventType == null)
            {
                LastError = "cohtml.RenderEvents.SendRenderEvent not found";
                yield break;
            }
            m_BeginFrame = Enum.Parse(eventType, "BackendBeginFrame");
            m_EndFrame = Enum.Parse(eventType, "BackendEndFrame");

            var settings = UIView.Settings.New;
            settings.acceptsInput = false;
            settings.isTransparent = true;
            settings.pixelPerfect = true;
            settings.liveReload = false;
            settings.enableBackdropFilter = false;
            settings.listener.FinishLoad += _ => m_Loaded = true;
            settings.listener.LoadFailed += (url, error) => LastError = $"{url}: {error}";
            m_View = m_UISystem.CreateView(null, settings, m_DummyCamera);
            // The view starts disabled; a disabled view never loads or draws.
            m_View.enabled = true;
            m_View.url = $"coui://{kHost}/Renderer/renderer.html";
            RenderPipelineManager.endFrameRendering += OnEndFrame;

            var deadline = Time.realtimeSinceStartup + 10f;
            while (!m_Loaded && LastError == null && Time.realtimeSinceStartup < deadline) yield return null;
            if (!m_Loaded) LastError ??= "renderer page did not load";
            // Give @font-face fonts a moment before the first sign.
            yield return new WaitForSecondsRealtime(0.5f);
        }

        private IEnumerator DrawFrames(int settleFrames)
        {
            // Let layout, fonts and <img> shields settle, then draw a few frames.
            for (var i = 0; i < settleFrames; i++) yield return null;
            m_Drawing = true;
            for (var i = 0; i < 4; i++) yield return null;
            yield return new WaitForEndOfFrame();
            m_Drawing = false;
        }

        private void OnEndFrame(ScriptableRenderContext ctx, Camera[] cameras)
        {
            if (!m_Drawing) return;
#if TESTS
            DrawnFrames++;
#endif
            m_SendRenderEvent.Invoke(null, new[] { m_BeginFrame, m_UISystem.id, 0u });
            m_View.Draw();
            m_SendRenderEvent.Invoke(null, new[] { m_EndFrame, m_UISystem.id, 0u });
        }

        /// <summary>Reads the view back as RGBA32, flipped so row 0 is the bottom (Unity order).</summary>
        private byte[] Readback(out int width, out int height)
        {
            width = height = 0;
            if (m_View.ViewTexture is not RenderTexture rt) return null;
            var request = AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32);
            request.WaitForCompletion();
            if (request.hasError) return null;
            width = rt.width;
            height = rt.height;
            var data = request.GetData<byte>();
            // cohtml renders top row first; Unity textures store the bottom row first.
            var rowBytes = width * 4;
            var flipped = new byte[data.Length];
            for (var y = 0; y < height; y++)
            {
                NativeArray<byte>.Copy(data, y * rowBytes, flipped, (height - 1 - y) * rowBytes, rowBytes);
            }
            return flipped;
        }

        private static bool FindBounds(byte[] pixels, int width, int height, out RectInt bounds)
        {
            int minX = width, minY = height, maxX = -1, maxY = -1;
            for (var y = 0; y < height; y++)
            {
                var row = y * width * 4;
                for (var x = 0; x < width; x++)
                {
                    if (pixels[row + x * 4 + 3] == 0) continue;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
            bounds = maxX < 0 ? default : new RectInt(minX, minY, maxX - minX + 1, maxY - minY + 1);
            return maxX >= 0;
        }

        private static Texture2D Crop(byte[] pixels, int width, RectInt b)
        {
            var cropped = new byte[b.width * b.height * 4];
            for (var y = 0; y < b.height; y++)
            {
                Buffer.BlockCopy(pixels, ((b.y + y) * width + b.x) * 4, cropped, y * b.width * 4, b.width * 4);
            }
            var tex = new Texture2D(b.width, b.height, TextureFormat.RGBA32, mipChain: true) { name = "SignBuilder.Face", wrapMode = TextureWrapMode.Clamp };
            tex.SetPixelData(cropped, 0);
            tex.Apply(updateMipmaps: true);
            return tex;
        }

        // ------------------------------------------------------------------ cache

        private BakedFace TryLoadCached(string key)
        {
            var png = Path.Combine(m_CacheDir, key + ".png");
            var meta = Path.Combine(m_CacheDir, key + ".json");
            if (!File.Exists(png) || !File.Exists(meta)) return null;
            try
            {
                var info = JObject.Parse(File.ReadAllText(meta));
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: true) { name = "SignBuilder.Face", wrapMode = TextureWrapMode.Clamp };
                if (!tex.LoadImage(File.ReadAllBytes(png))) return null;
                // LoadImage switches the texture to ARGB32, which SurfaceAsset saves but cannot load back.
                var face = Assemblies.SurfaceFactory.Savable(tex);
                if (face != tex) UnityEngine.Object.Destroy(tex);
                Texture2D glow = null;
                var glowPng = Path.Combine(m_CacheDir, key + "_glow.png");
                if (File.Exists(glowPng))
                {
                    var raw = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false);
                    if (raw.LoadImage(File.ReadAllBytes(glowPng)))
                    {
                        glow = raw;
#if TESTS
                        LastGlowPixels = raw.GetPixels32().Count(c => c.a > 0);
#endif
                    }
                }
                return new BakedFace
                {
                    Texture = face,
                    WidthMeters = (float)info["widthMeters"],
                    HeightMeters = (float)info["heightMeters"],
                    PixelsPerInch = (float)info["ppi"],
                    FromCache = true,
                    Glow = glow,
                    Key = key,
                };
            }
            catch (Exception)
            {
                return null;
            }
        }

        private void Save(string key, BakedFace face)
        {
            try
            {
                File.WriteAllBytes(Path.Combine(m_CacheDir, key + ".png"), face.Texture.EncodeToPNG());
                if (face.Glow != null) File.WriteAllBytes(Path.Combine(m_CacheDir, key + "_glow.png"), face.Glow.EncodeToPNG());
                File.WriteAllText(Path.Combine(m_CacheDir, key + ".json"), new JObject
                {
                    ["widthMeters"] = face.WidthMeters,
                    ["heightMeters"] = face.HeightMeters,
                    ["ppi"] = face.PixelsPerInch,
                }.ToString());
            }
            catch (Exception e)
            {
                Mod.log.Warn($"Could not cache sign face {key}: {e.Message}");
            }
        }

        private static string Hash(string text)
        {
            using var sha = SHA1.Create();
            var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        public void Dispose() => TearDown();

        /// <summary>Ends the off-screen renderer, if there is one; the next bake starts a new one.</summary>
        private void TearDown()
        {
            m_Loaded = false;
            m_Drawing = false;
            RenderPipelineManager.endFrameRendering -= OnEndFrame;
            if (m_View != null) m_UISystem.DestroyView(m_View);
            if (m_DummyCamera != null) Object.Destroy(m_DummyCamera.gameObject);
            if (m_CameraTarget != null) { m_CameraTarget.Release(); Object.Destroy(m_CameraTarget); }
            m_View = null;
            m_DummyCamera = null;
            m_CameraTarget = null;
        }
    }
}
