using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Forms;
using Dalamud.Plugin.Services;
using Microsoft.Web.WebView2.Core;

namespace DalamudActCompat.ActRuntime;

/// <summary>
/// Headless, zero-visible-window WebView2 host for native in-game ImGui overlay rendering.
/// Runs WebView2 on a never-shown STA message host window, streams transparent RGBA frames
/// on demand via CDP screencast, extracts structured Cactbot Raidboss state when applicable,
/// and forwards ImGui mouse/keyboard/IME input back via CDP without ever stealing OS focus.
/// </summary>
public sealed class OffscreenHtmlOverlayHost : IHtmlOverlayHost
{
    /// <summary>
    /// Replaces Chromium's OS-level native &lt;select&gt; popup (which renders in a separate Win32
    /// HWND outside the offscreen compositor) with an in-DOM floating dropdown menu so every
    /// &lt;select&gt; in Cactbot Settings, Kagerou, Skyline, and custom overlays opens and selects
    /// cleanly inside the in-game ImGui overlay.
    /// </summary>
    internal const string OffscreenSelectPopupScript =
        """
        (() => {
          if (window.__dactOffscreenSelectPopupInstalled) return;
          window.__dactOffscreenSelectPopupInstalled = true;

          const POPUP_ID = '__dact_offscreen_select_popup';
          let activeSelect = null;
          let activePopup = null;
          let highlightedIndex = -1;

          const closePopup = () => {
            if (activePopup && activePopup.parentNode) {
              activePopup.parentNode.removeChild(activePopup);
            }
            activePopup = null;
            activeSelect = null;
            highlightedIndex = -1;
          };

          const findTargetSelect = (event) => {
            const path = typeof event.composedPath === 'function' ? event.composedPath() : [event.target];
            for (const node of path) {
              if (node instanceof HTMLSelectElement) {
                if (node.disabled || node.multiple || node.size > 1) return null;
                return node;
              }
            }
            return null;
          };

          const selectOption = (select, optionIndex) => {
            if (!select || optionIndex < 0 || optionIndex >= select.options.length) return;
            const opt = select.options[optionIndex];
            if (!opt || opt.disabled) return;
            const changed = select.selectedIndex !== optionIndex;
            select.selectedIndex = optionIndex;
            closePopup();
            if (changed) {
              select.dispatchEvent(new Event('input', { bubbles: true, composed: true }));
              select.dispatchEvent(new Event('change', { bubbles: true, composed: true }));
            }
          };

          const updateHighlight = () => {
            if (!activePopup) return;
            const items = activePopup.querySelectorAll('[data-dact-opt-idx]');
            for (const item of items) {
              const idx = Number(item.getAttribute('data-dact-opt-idx'));
              const isSelected = activeSelect && idx === activeSelect.selectedIndex;
              const isHovered = idx === highlightedIndex;
              item.style.background = isHovered
                ? '#2d6cdf'
                : isSelected
                  ? 'rgba(45, 108, 223, 0.28)'
                  : 'transparent';
              item.style.color = isHovered ? '#ffffff' : '#f0f4fa';
            }
          };

          const openPopup = (select) => {
            const wasSame = activeSelect === select;
            closePopup();
            if (wasSame) return;

            const rect = select.getBoundingClientRect();
            const popup = document.createElement('div');
            popup.id = POPUP_ID;
            const maxH = 280;
            const spaceBelow = Math.max(0, window.innerHeight - rect.bottom - 8);
            const spaceAbove = Math.max(0, rect.top - 8);
            const openUp = spaceBelow < 140 && spaceAbove > spaceBelow;
            const actualMaxH = Math.max(80, Math.min(maxH, openUp ? spaceAbove : spaceBelow));
            const width = Math.max(rect.width, 160);
            const left = Math.max(4, Math.min(rect.left, window.innerWidth - width - 4));

            popup.style.cssText = [
              'position:fixed',
              `left:${Math.round(left)}px`,
              openUp
                ? `bottom:${Math.round(window.innerHeight - rect.top + 2)}px`
                : `top:${Math.round(rect.bottom + 2)}px`,
              `min-width:${Math.round(width)}px`,
              `max-width:${Math.max(Math.round(width), Math.min(480, window.innerWidth - 16))}px`,
              `max-height:${Math.round(actualMaxH)}px`,
              'overflow-y:auto',
              'overflow-x:hidden',
              'z-index:2147483647',
              'background:#1c2230',
              'color:#f0f4fa',
              'border:1px solid rgba(180,200,230,0.42)',
              'border-radius:6px',
              'box-shadow:0 8px 24px rgba(0,0,0,0.55)',
              'padding:4px 0',
              'font-family:system-ui,-apple-system,"Microsoft YaHei UI",sans-serif',
              'font-size:13px',
              'line-height:1.4',
              'box-sizing:border-box',
              'user-select:none',
            ].join(';');

            const appendOption = (opt, indented) => {
              const row = document.createElement('div');
              row.setAttribute('data-dact-opt-idx', String(opt.index));
              row.textContent = (opt.textContent || opt.label || '').trim();
              row.style.cssText = [
                `padding:6px 12px 6px ${indented ? 22 : 12}px`,
                'white-space:nowrap',
                'overflow:hidden',
                'text-overflow:ellipsis',
                opt.disabled ? 'opacity:0.45;cursor:default' : 'cursor:pointer',
              ].join(';');
              if (!opt.disabled) {
                row.addEventListener('mouseenter', () => {
                  highlightedIndex = opt.index;
                  updateHighlight();
                });
                row.addEventListener('mousedown', (ev) => {
                  ev.preventDefault();
                  ev.stopPropagation();
                  selectOption(select, opt.index);
                });
              }
              popup.appendChild(row);
            };

            for (const child of select.children) {
              if (child.tagName === 'OPTGROUP') {
                const header = document.createElement('div');
                header.textContent = child.label || '';
                header.style.cssText = 'padding:5px 10px 3px;font-size:11px;font-weight:700;color:#9cb0cf;pointer-events:none';
                popup.appendChild(header);
                for (const opt of child.children) {
                  if (opt.tagName === 'OPTION') appendOption(opt, true);
                }
              } else if (child.tagName === 'OPTION') {
                appendOption(child, false);
              }
            }

            (document.body || document.documentElement).appendChild(popup);
            activeSelect = select;
            activePopup = popup;
            highlightedIndex = select.selectedIndex;
            updateHighlight();

            const selectedRow = popup.querySelector(`[data-dact-opt-idx="${select.selectedIndex}"]`);
            if (selectedRow && typeof selectedRow.scrollIntoView === 'function') {
              selectedRow.scrollIntoView({ block: 'nearest' });
            }
          };

          document.addEventListener('mousedown', (event) => {
            if (activePopup && activePopup.contains(event.target)) return;
            const select = findTargetSelect(event);
            if (select) {
              if (event.button === 0) {
                event.preventDefault();
                event.stopPropagation();
                select.focus();
                openPopup(select);
              }
              return;
            }
            if (activePopup) closePopup();
          }, true);

          document.addEventListener('click', (event) => {
            const select = findTargetSelect(event);
            if (select) {
              event.preventDefault();
              event.stopPropagation();
            }
          }, true);

          document.addEventListener('keydown', (event) => {
            if (!activePopup || !activeSelect) return;
            if (event.key === 'Escape') {
              event.preventDefault();
              closePopup();
              return;
            }
            if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
              event.preventDefault();
              const delta = event.key === 'ArrowDown' ? 1 : -1;
              const total = activeSelect.options.length;
              let next = highlightedIndex;
              for (let step = 0; step < total; step++) {
                next = (next + delta + total) % total;
                if (!activeSelect.options[next].disabled) {
                  highlightedIndex = next;
                  updateHighlight();
                  const row = activePopup.querySelector(`[data-dact-opt-idx="${next}"]`);
                  if (row) row.scrollIntoView({ block: 'nearest' });
                  break;
                }
              }
              return;
            }
            if (event.key === 'Enter') {
              event.preventDefault();
              if (highlightedIndex >= 0) selectOption(activeSelect, highlightedIndex);
            }
          }, true);

          window.addEventListener('resize', closePopup);
          window.addEventListener('blur', closePopup);
        })();
        """;

    private const int MinViewportWidth = 80;
    private const int MinViewportHeight = 60;
    private const int MaxViewportWidth = 3840;
    private const int MaxViewportHeight = 2160;
    private const int ResizeThrottleMilliseconds = 50;
    private const long DpiCacheDurationMilliseconds = 2000;
    private const int MaximumWebViewInitializationAttempts = 4;

    private static readonly SemaphoreSlim WebViewInitializationGate = new(1, 1);
    private static readonly object LoaderSync = new();
    private static nint loaderHandle;
    private static string? loadedLoaderPath;
    private static int loaderUserCount;
    private static double cachedDpiScale = 1.0;
    private static long cachedDpiTick = long.MinValue;

    private readonly string userDataDirectory;
    private readonly string loaderPath;
    private readonly bool overlayMode;
    private readonly HtmlOverlayWindowSettings? settings;
    private readonly bool debugMode;
    private readonly IPluginLog log;
    private readonly Action<string>? failureNotification;
    private readonly Action<Uri>? webSocketConnected;
    private readonly object stateLock = new();
    private readonly object mouseMoveLock = new();
    private readonly CancellationTokenSource shutdownCts = new();
    private readonly ConcurrentDictionary<int, byte> browserProcessIds = new();
    private readonly TaskCompletionSource shutdownCompletion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long lastInCombatTicks;

    private volatile Uri pageUri;
    private Thread? staThread;
    private HiddenHostWindow? hostWindow;
    private CoreWebView2Environment? environment;
    private CoreWebView2Controller? controller;
    private CoreWebView2? coreWebView2;
    private CoreWebView2DevToolsProtocolEventReceiver? screencastReceiver;
    private System.Windows.Forms.Timer? autoHideTimer;
    private System.Windows.Forms.Timer? resizeFlushTimer;

    private volatile bool visible;
    private volatile bool temporarilyHidden;
    private volatile bool combatActive;
    private volatile bool autoHiddenOutOfCombat;
    private volatile bool captureVisuals = true;
    private volatile int targetFps = 30;
    private volatile bool screencastActive;
    private volatile bool disposing;
    private int disposeStarted;
    private int shutdownFinalized;
    private int loaderClaimed;

    private int viewportWidth;
    private int viewportHeight;
    private int appliedViewportWidth;
    private int appliedViewportHeight;
    private double appliedRasterizationScale = 1.0;
    private double appliedZoomFactor = 1.0;
    private double screencastDeviceWidth;
    private double screencastDeviceHeight;
    private long lastResizeAppliedTick;
    private int resizeScheduled;

    private volatile int statusValue = (int)OffscreenOverlayStatus.Idle;
    private volatile string statusDetail = string.Empty;

    private OffscreenFrameSnapshot latestFrame;
    private long frameSequence;
    private int decodeInFlight;
    private string? pendingScreencastBase64;
    private long lastFrameAckTimestamp;

    private NativeCactbotSnapshot latestCactbotSnapshot = NativeCactbotSnapshot.Empty;
    private long cactbotVersion;

    // Coalesced pending mouse move so rapid pointer motion never floods CDP.
    private int mouseMovePending;
    private float pendingMouseX;
    private float pendingMouseY;
    private int pendingMouseButtons;

    public OffscreenHtmlOverlayHost(
        Uri pageUri,
        string userDataDirectory,
        string loaderPath,
        string title,
        bool overlayMode,
        HtmlOverlayWindowSettings? settings,
        Size clientSize,
        bool debugMode,
        IPluginLog log,
        Action<string>? failureNotification = null,
        Action<Uri>? webSocketConnected = null)
    {
        this.pageUri = pageUri ?? throw new ArgumentNullException(nameof(pageUri));
        this.userDataDirectory = userDataDirectory;
        this.loaderPath = loaderPath;
        OverlayTitle = title;
        this.overlayMode = overlayMode;
        this.settings = settings;
        DefaultSize = new Size(
            Math.Clamp(clientSize.Width, MinViewportWidth, MaxViewportWidth),
            Math.Clamp(clientSize.Height, MinViewportHeight, MaxViewportHeight));
        viewportWidth = Math.Clamp(settings?.Width ?? DefaultSize.Width, MinViewportWidth, MaxViewportWidth);
        viewportHeight = Math.Clamp(settings?.Height ?? DefaultSize.Height, MinViewportHeight, MaxViewportHeight);
        this.debugMode = debugMode;
        this.log = log;
        this.failureNotification = failureNotification;
        this.webSocketConnected = webSocketConnected;
    }

    public string OverlayTitle { get; }

    public bool IsOverlayMode => overlayMode;

    public bool IsNativeInGame => true;

    public bool IsShown => visible;

    public bool IsVisibleEditing => visible && settings?.IsEditing == true;

    public bool IsSuppressedOrHidden
        => !visible ||
           temporarilyHidden ||
           (overlayMode && (settings?.IsUserHidden == true || autoHiddenOutOfCombat));

    public bool IsCactbotRaidboss => HtmlOverlayForm.IsCactbotRaidbossPage(pageUri);

    public OffscreenOverlayStatus Status => (OffscreenOverlayStatus)statusValue;

    public string StatusDetail => statusDetail;

    public HtmlOverlayWindowSettings? Settings => settings;

    public Size DefaultSize { get; }

    public int ViewportWidth => Volatile.Read(ref viewportWidth);

    public int ViewportHeight => Volatile.Read(ref viewportHeight);

    public IReadOnlyCollection<int> BrowserProcessIds => browserProcessIds.Keys.ToArray();

    public Task ShutdownCompletion => shutdownCompletion.Task;

    public NativeCactbotSnapshot LatestCactbotSnapshot => Volatile.Read(ref latestCactbotSnapshot);

    public event Action? Hidden;

    public bool TryGetLatestFrame(out OffscreenFrameSnapshot frame)
    {
        lock (stateLock)
        {
            frame = latestFrame;
            return frame.Width > 0 && frame.Height > 0 && frame.RgbaPixels.Length > 0;
        }
    }

    public void Show()
    {
        if (disposing)
        {
            return;
        }

        visible = true;
        if (settings is not null)
        {
            settings.IsVisible = true;
        }

        EnsureStaThreadStarted();
        PostToSta(() =>
        {
            UpdateAutoHideState();
            EnsureWebViewInitialized();
            UpdateScreencastState();
        });
    }

    public void Hide()
    {
        var wasVisible = visible;
        visible = false;
        if (settings is not null)
        {
            settings.IsVisible = false;
            settings.SetEditing(false);
        }

        PostToSta(UpdateScreencastState);
        if (wasVisible)
        {
            Hidden?.Invoke();
        }
    }

    public bool Navigate(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (disposing)
        {
            return false;
        }

        pageUri = uri;
        if (staThread is null)
        {
            return true;
        }

        PostToSta(() =>
        {
            if (coreWebView2 is not null && !disposing)
            {
                try
                {
                    coreWebView2.Navigate(uri.AbsoluteUri);
                }
                catch (Exception ex)
                {
                    log.Warning($"Offscreen overlay '{OverlayTitle}' navigate failed: {ex.Message}");
                }
            }
        });
        return true;
    }

    public bool Reload()
    {
        if (disposing || staThread is null)
        {
            return false;
        }

        PostToSta(() =>
        {
            if (coreWebView2 is not null && !disposing)
            {
                try
                {
                    coreWebView2.Reload();
                }
                catch (Exception ex)
                {
                    log.Warning($"Offscreen overlay '{OverlayTitle}' reload failed: {ex.Message}");
                }
            }
        });
        return true;
    }

    public void SetTemporarilyHidden(bool hidden)
    {
        if (temporarilyHidden == hidden)
        {
            return;
        }

        temporarilyHidden = hidden;
        PostToSta(UpdateScreencastState);
    }

    public void SetCombatState(bool inCombat)
    {
        combatActive = inCombat;
        if (inCombat)
        {
            Volatile.Write(ref lastInCombatTicks, Environment.TickCount64);
        }
        PostToSta(() =>
        {
            UpdateAutoHideState();
            UpdateScreencastState();
        });
    }

    public void ApplySettings()
    {
        PostToSta(() =>
        {
            ApplyZoomFactor();
            UpdateAutoHideState();
            if (settings?.Width is > 0 && settings.Height is > 0)
            {
                ApplyViewportSizeOnSta(settings.Width.Value, settings.Height.Value);
            }

            UpdateScreencastState();
            NotifyOverlayStateOnSta();
        });
    }

    public void ResetRegistrationAndLayout()
    {
        settings?.ResetRegistration();
        visible = false;
        viewportWidth = DefaultSize.Width;
        viewportHeight = DefaultSize.Height;
        PostToSta(() =>
        {
            ApplyViewportSizeOnSta(DefaultSize.Width, DefaultSize.Height);
            UpdateScreencastState();
        });
    }

    public void ResizeViewport(int width, int height)
    {
        var clampedWidth = Math.Clamp(width, MinViewportWidth, MaxViewportWidth);
        var clampedHeight = Math.Clamp(height, MinViewportHeight, MaxViewportHeight);
        if (clampedWidth == Volatile.Read(ref viewportWidth) &&
            clampedHeight == Volatile.Read(ref viewportHeight))
        {
            return;
        }

        Volatile.Write(ref viewportWidth, clampedWidth);
        Volatile.Write(ref viewportHeight, clampedHeight);
        if (Interlocked.Exchange(ref resizeScheduled, 1) != 0)
        {
            return;
        }

        if (!TryPostToSta(ProcessPendingResizeOnSta))
        {
            Interlocked.Exchange(ref resizeScheduled, 0);
        }
    }

    public void SetCapturePolicy(bool captureVisualsEnabled, int fps)
    {
        var normalizedFps = fps switch
        {
            <= 15 => 15,
            <= 30 => 30,
            _ => 60,
        };

        var changed = captureVisuals != captureVisualsEnabled || targetFps != normalizedFps;
        captureVisuals = captureVisualsEnabled;
        targetFps = normalizedFps;
        if (changed)
        {
            PostToSta(UpdateScreencastState);
        }
    }

    public void ForwardMouseMove(float x, float y, int buttons)
    {
        if (disposing || coreWebView2 is null)
        {
            return;
        }

        lock (mouseMoveLock)
        {
            pendingMouseX = x;
            pendingMouseY = y;
            pendingMouseButtons = buttons;
        }
        if (Interlocked.Exchange(ref mouseMovePending, 1) != 0)
        {
            return;
        }

        if (!TryPostToSta(() =>
        {
            Interlocked.Exchange(ref mouseMovePending, 0);
            var target = coreWebView2;
            if (target is null || disposing)
            {
                return;
            }

            float px;
            float py;
            int btns;
            lock (mouseMoveLock)
            {
                px = pendingMouseX;
                py = pendingMouseY;
                btns = pendingMouseButtons;
            }

            var (mx, my) = MapCurrentPhysicalToCss(px, py);
            var json = string.Create(
                CultureInfo.InvariantCulture,
                $"{{\"type\":\"mouseMoved\",\"x\":{mx:0.##},\"y\":{my:0.##},\"buttons\":{btns}}}");
            _ = DispatchCdpFireAndForgetAsync(target, "Input.dispatchMouseEvent", json);
        }))
        {
            Interlocked.Exchange(ref mouseMovePending, 0);
        }
    }

    public void ForwardMouseButton(bool down, int button, float x, float y, int clickCount, int buttons)
    {
        if (disposing || coreWebView2 is null)
        {
            return;
        }

        var buttonName = button switch
        {
            0 => "left",
            1 => "right",
            2 => "middle",
            _ => "none",
        };
        var eventType = down ? "mousePressed" : "mouseReleased";
        var clicks = Math.Max(1, clickCount);

        PostToSta(() =>
        {
            var target = coreWebView2;
            if (target is null || disposing)
            {
                return;
            }

            var (mx, my) = MapCurrentPhysicalToCss(x, y);
            if (down)
            {
                var moveJson = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{{\"type\":\"mouseMoved\",\"x\":{mx:0.##},\"y\":{my:0.##},\"buttons\":{buttons}}}");
                _ = DispatchCdpFireAndForgetAsync(target, "Input.dispatchMouseEvent", moveJson);
            }

            var json = string.Create(
                CultureInfo.InvariantCulture,
                $"{{\"type\":\"{eventType}\",\"x\":{mx:0.##},\"y\":{my:0.##},\"button\":\"{buttonName}\",\"buttons\":{buttons},\"clickCount\":{clicks}}}");
            _ = DispatchCdpFireAndForgetAsync(target, "Input.dispatchMouseEvent", json);
        });
    }

    public void ForwardMouseWheel(float x, float y, float deltaX, float deltaY)
    {
        if (disposing || coreWebView2 is null)
        {
            return;
        }

        var dx = MathF.Round(deltaX, 1);
        var dy = MathF.Round(deltaY, 1);

        PostToSta(() =>
        {
            var target = coreWebView2;
            if (target is null || disposing)
            {
                return;
            }

            var (mx, my) = MapCurrentPhysicalToCss(x, y);
            var json = string.Create(
                CultureInfo.InvariantCulture,
                $"{{\"type\":\"mouseWheel\",\"x\":{mx:0.##},\"y\":{my:0.##},\"deltaX\":{dx:0.#},\"deltaY\":{dy:0.#}}}");
            _ = DispatchCdpFireAndForgetAsync(target, "Input.dispatchMouseEvent", json);
        });
    }

    private (double X, double Y) MapCurrentPhysicalToCss(float physicalX, float physicalY)
        => MapPhysicalToCssPoint(
            physicalX,
            physicalY,
            appliedViewportWidth,
            appliedViewportHeight,
            Volatile.Read(ref screencastDeviceWidth),
            Volatile.Read(ref screencastDeviceHeight),
            Volatile.Read(ref appliedRasterizationScale),
            Volatile.Read(ref appliedZoomFactor));

    internal static (double X, double Y) MapPhysicalToCssPoint(
        float physicalX,
        float physicalY,
        double physicalWidth,
        double physicalHeight,
        double deviceWidth,
        double deviceHeight,
        double rasterizationScale,
        double zoomFactor)
    {
        var zoom = Math.Clamp(zoomFactor, 0.25, 4.0);
        var scale = Math.Clamp(rasterizationScale, 0.5, 4.0);
        var effW = Math.Max(1.0, physicalWidth);
        var effH = Math.Max(1.0, physicalHeight);
        // CDP Page.screencastFrame metadata.deviceWidth is already divided by RasterizationScale,
        // while CDP Input.dispatchMouseEvent expects CSS viewport coordinates divided by ZoomFactor too.
        var cssWidth = deviceWidth > 1.0 ? deviceWidth / zoom : effW / (scale * zoom);
        var cssHeight = deviceHeight > 1.0 ? deviceHeight / zoom : effH / (scale * zoom);
        var u = Math.Clamp(physicalX / effW, 0.0, 1.0);
        var v = Math.Clamp(physicalY / effH, 0.0, 1.0);
        return (u * cssWidth, v * cssHeight);
    }

    public void ForwardKeyEvent(bool down, int virtualKey, string key, string code, int modifiers)
    {
        if (disposing || coreWebView2 is null)
        {
            return;
        }

        var eventType = down ? "rawKeyDown" : "keyUp";
        var payload = JsonSerializer.Serialize(new
        {
            type = eventType,
            windowsVirtualKeyCode = virtualKey,
            nativeVirtualKeyCode = virtualKey,
            key,
            code,
            modifiers,
        });

        PostToSta(() =>
        {
            var target = coreWebView2;
            if (target is null || disposing)
            {
                return;
            }

            _ = DispatchCdpFireAndForgetAsync(target, "Input.dispatchKeyEvent", payload);
        });
    }

    public void ForwardTextInput(string text)
    {
        if (disposing || coreWebView2 is null || string.IsNullOrEmpty(text))
        {
            return;
        }

        var payload = JsonSerializer.Serialize(new { text });
        PostToSta(() =>
        {
            var target = coreWebView2;
            if (target is null || disposing)
            {
                return;
            }

            _ = DispatchCdpFireAndForgetAsync(target, "Input.insertText", payload);
        });
    }

    public string ChooseCactbotDirectory(string currentDirectory)
    {
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pickerThread = new Thread(() =>
        {
            var selected = currentDirectory;
            try
            {
                using var dialog = new FolderBrowserDialog
                {
                    Description = "Select Cactbot user directory",
                    SelectedPath = Directory.Exists(currentDirectory) ? currentDirectory : string.Empty,
                    UseDescriptionForTitle = true,
                };
                if (dialog.ShowDialog() == DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
                {
                    selected = dialog.SelectedPath;
                }
            }
            catch (Exception ex)
            {
                log.Warning($"Cactbot directory dialog failed: {ex.Message}");
            }
            finally
            {
                tcs.TrySetResult(selected);
            }
        });
        pickerThread.SetApartmentState(ApartmentState.STA);
        pickerThread.IsBackground = true;
        pickerThread.Start();
        return tcs.Task.Wait(TimeSpan.FromMinutes(2)) ? tcs.Task.Result : currentDirectory;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposeStarted, 1) != 0)
        {
            return;
        }

        Thread? threadToJoin;
        HiddenHostWindow? windowToShutdown;
        lock (stateLock)
        {
            disposing = true;
            visible = false;
            pendingScreencastBase64 = null;
            threadToJoin = staThread;
            windowToShutdown = hostWindow;
        }

        try
        {
            shutdownCts.Cancel();
        }
        catch
        {
        }

        if (settings is not null)
        {
            settings.IsVisible = false;
            settings.SetEditing(false);
        }

        if (threadToJoin is null)
        {
            FinalizeShutdown();
            shutdownCts.Dispose();
            return;
        }

        try
        {
            if (windowToShutdown is not null && windowToShutdown.IsHandleCreated && !windowToShutdown.IsDisposed)
            {
                windowToShutdown.BeginInvoke(ShutdownOnSta);
            }
        }
        catch
        {
        }

        if (Thread.CurrentThread != threadToJoin && threadToJoin.IsAlive)
        {
            threadToJoin.Join(TimeSpan.FromSeconds(3));
        }

        if (!threadToJoin.IsAlive)
        {
            FinalizeShutdown();
        }
    }

    private void EnsureStaThreadStarted()
    {
        lock (stateLock)
        {
            if (staThread is not null || disposing)
            {
                return;
            }

            using var ready = new ManualResetEventSlim(false);
            staThread = new Thread(() => RunStaLoop(ready))
            {
                IsBackground = true,
                Name = $"DACT-OffscreenOverlay-{OverlayTitle}",
            };
            staThread.SetApartmentState(ApartmentState.STA);
            staThread.Start();
            ready.Wait(TimeSpan.FromSeconds(5));
        }
    }

    private void RunStaLoop(ManualResetEventSlim ready)
    {
        try
        {
            hostWindow = new HiddenHostWindow(viewportWidth, viewportHeight);
            // Force HWND creation while keeping Visible == false permanently.
            _ = hostWindow.Handle;
            autoHideTimer = new System.Windows.Forms.Timer { Interval = 250 };
            autoHideTimer.Tick += (_, _) =>
            {
                UpdateAutoHideState();
                UpdateScreencastState();
            };
            autoHideTimer.Start();
            resizeFlushTimer = new System.Windows.Forms.Timer { Interval = ResizeThrottleMilliseconds };
            resizeFlushTimer.Tick += (_, _) =>
            {
                resizeFlushTimer?.Stop();
                if (!disposing)
                {
                    ApplyPendingViewportSizeNowOnSta();
                }
            };
            ready.Set();
            if (!disposing)
            {
                Application.Run();
            }
        }
        catch (Exception ex)
        {
            statusValue = (int)OffscreenOverlayStatus.Error;
            statusDetail = ex.Message;
            log.Error(ex, $"Offscreen overlay STA thread failed for '{OverlayTitle}'.");
            ready.Set();
        }
        finally
        {
            CleanupOnSta();
            FinalizeShutdown();
        }
    }

    private void PostToSta(Action action) => _ = TryPostToSta(action);

    private bool TryPostToSta(Action action)
    {
        var host = hostWindow;
        if (host is null || host.IsDisposed || !host.IsHandleCreated)
        {
            return false;
        }

        try
        {
            if (host.InvokeRequired)
            {
                host.BeginInvoke(action);
            }
            else
            {
                action();
            }

            return true;
        }
        catch
        {
            // Host is shutting down.
            return false;
        }
    }

    private void EnsureWebViewInitialized()
    {
        if (disposing || controller is not null || Status == OffscreenOverlayStatus.Initializing)
        {
            return;
        }

        statusValue = (int)OffscreenOverlayStatus.Initializing;
        statusDetail = "Initializing WebView2...";
        _ = InitializeWebViewAsync();
    }

    private async Task InitializeWebViewAsync()
    {
        for (var attempt = 1; attempt <= MaximumWebViewInitializationAttempts; attempt++)
        {
            if (disposing || hostWindow is null || hostWindow.IsDisposed)
            {
                return;
            }

            try
            {
                EnsureWebView2LoaderLoaded();
                Directory.CreateDirectory(userDataDirectory);

                await WebViewInitializationGate.WaitAsync(shutdownCts.Token).ConfigureAwait(true);
                try
                {
                    if (disposing || hostWindow is null || hostWindow.IsDisposed)
                    {
                        return;
                    }

                    var options = new CoreWebView2EnvironmentOptions(
                        "--autoplay-policy=no-user-gesture-required --disable-background-timer-throttling --disable-renderer-backgrounding --disable-backgrounding-occluded-windows");
                    environment = await CoreWebView2Environment.CreateAsync(
                        browserExecutableFolder: null,
                        userDataFolder: userDataDirectory,
                        options: options).ConfigureAwait(true);
                    if (disposing || hostWindow is null || hostWindow.IsDisposed)
                    {
                        environment = null;
                        return;
                    }

                    controller = await environment.CreateCoreWebView2ControllerAsync(hostWindow.Handle)
                        .ConfigureAwait(true);
                }
                finally
                {
                    WebViewInitializationGate.Release();
                }

                if (disposing || controller is null)
                {
                    if (controller is not null)
                    {
                        try
                        {
                            TrackBrowserProcess(controller.CoreWebView2.BrowserProcessId);
                        }
                        catch
                        {
                        }
                        controller.Close();
                        controller = null;
                    }
                    return;
                }

                controller.DefaultBackgroundColor = Color.Transparent;
                // Render directly in raw physical pixels (1:1 with Dalamud's DX11 backbuffer)
                // at the active monitor DPI scale so text/icons stay razor sharp on 1440p/4K displays.
                var dpiScale = ResolveProcessDpiScale();
                Volatile.Write(ref appliedRasterizationScale, dpiScale);
                controller.BoundsMode = CoreWebView2BoundsMode.UseRawPixels;
                controller.ShouldDetectMonitorScaleChanges = false;
                controller.RasterizationScale = dpiScale;
                appliedViewportWidth = viewportWidth;
                appliedViewportHeight = viewportHeight;
                controller.Bounds = new Rectangle(0, 0, appliedViewportWidth, appliedViewportHeight);
                controller.IsVisible = true;
                ApplyZoomFactor();

                coreWebView2 = controller.CoreWebView2;
                TrackBrowserProcess(coreWebView2.BrowserProcessId);
                coreWebView2.Settings.AreDevToolsEnabled = debugMode;
                coreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                coreWebView2.Settings.IsStatusBarEnabled = false;
                coreWebView2.Settings.IsZoomControlEnabled = false;
                coreWebView2.Settings.AreDefaultScriptDialogsEnabled = false;

                coreWebView2.ProcessFailed += OnProcessFailed;
                coreWebView2.WebMessageReceived += OnWebMessageReceived;
                coreWebView2.ScriptDialogOpening += OnScriptDialogOpening;
                coreWebView2.NavigationCompleted += OnNavigationCompleted;

                await coreWebView2.CallDevToolsProtocolMethodAsync(
                    "Emulation.setDefaultBackgroundColorOverride",
                    "{\"color\":{\"r\":0,\"g\":0,\"b\":0,\"a\":0}}").ConfigureAwait(true);

                await coreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(
                    OffscreenSelectPopupScript).ConfigureAwait(true);

                if (webSocketConnected is not null)
                {
                    await coreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(
                        HtmlOverlayForm.WebSocketProbeScript).ConfigureAwait(true);
                }

                if (IsCactbotRaidboss)
                {
                    await coreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(
                        CactbotNativeBridge.BridgeScript).ConfigureAwait(true);
                }

                screencastReceiver = coreWebView2.GetDevToolsProtocolEventReceiver("Page.screencastFrame");
                screencastReceiver.DevToolsProtocolEventReceived += OnScreencastFrameReceived;

                statusValue = (int)OffscreenOverlayStatus.Ready;
                statusDetail = string.Empty;
                UpdateScreencastState();
                coreWebView2.Navigate(pageUri.AbsoluteUri);
                return;
            }
            catch (OperationCanceledException) when (disposing)
            {
                return;
            }
            catch (Exception ex) when (attempt < MaximumWebViewInitializationAttempts &&
                                       HtmlOverlayForm.IsTransientWebViewInitializationFailure(ex))
            {
                log.Warning(
                    $"Offscreen overlay '{OverlayTitle}' WebView2 init attempt {attempt} failed transiently: {ex.Message}");
                await Task.Delay(attempt * 300, shutdownCts.Token).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                if (disposing)
                {
                    return;
                }

                statusValue = (int)OffscreenOverlayStatus.Error;
                statusDetail = HtmlOverlayForm.DescribeWebViewInitializationFailure(ex);
                log.Error(ex, $"Offscreen overlay '{OverlayTitle}' WebView2 initialization failed.");
                failureNotification?.Invoke(statusDetail);
                return;
            }
        }
    }

    private void UpdateAutoHideState()
    {
        if (!overlayMode || settings is null)
        {
            autoHiddenOutOfCombat = false;
            return;
        }

        if (!settings.AutoHideOutOfCombat || settings.IsEditing)
        {
            autoHiddenOutOfCombat = false;
            return;
        }

        if (combatActive)
        {
            Volatile.Write(ref lastInCombatTicks, Environment.TickCount64);
        }

        var rawTicks = Volatile.Read(ref lastInCombatTicks);
        long? observedCombatTicks = rawTicks > 0 ? rawTicks : null;
        autoHiddenOutOfCombat = CombatAutoHidePolicy.IsHidden(
            settings.AutoHideOutOfCombat,
            settings.AutoHideDelaySeconds,
            combatActive,
            observedCombatTicks,
            Environment.TickCount64);
    }

    private void ApplyZoomFactor()
    {
        if (controller is null)
        {
            return;
        }

        try
        {
            var zoom = settings is null ? 1.0 : Math.Clamp(settings.ZoomFactor, 0.5f, 2.5f);
            Volatile.Write(ref appliedZoomFactor, zoom);
            if (Math.Abs(controller.ZoomFactor - zoom) > 0.005)
            {
                controller.ZoomFactor = zoom;
            }
        }
        catch
        {
            // Ignore transient zoom updates during controller teardown.
        }
    }

    private void ProcessPendingResizeOnSta()
    {
        Interlocked.Exchange(ref resizeScheduled, 0);
        if (disposing)
        {
            return;
        }

        var elapsed = Environment.TickCount64 - lastResizeAppliedTick;
        if (elapsed >= ResizeThrottleMilliseconds)
        {
            resizeFlushTimer?.Stop();
            ApplyPendingViewportSizeNowOnSta();
        }
        else if (resizeFlushTimer is not null && !resizeFlushTimer.Enabled)
        {
            resizeFlushTimer.Interval = Math.Max(15, (int)(ResizeThrottleMilliseconds - elapsed));
            resizeFlushTimer.Start();
        }
    }

    private void ApplyPendingViewportSizeNowOnSta()
    {
        var targetWidth = Volatile.Read(ref viewportWidth);
        var targetHeight = Volatile.Read(ref viewportHeight);
        lastResizeAppliedTick = Environment.TickCount64;
        ApplyViewportSizeOnSta(targetWidth, targetHeight);
    }

    private void ApplyViewportSizeOnSta(int width, int height)
    {
        var clampedWidth = Math.Clamp(width, MinViewportWidth, MaxViewportWidth);
        var clampedHeight = Math.Clamp(height, MinViewportHeight, MaxViewportHeight);
        if (clampedWidth == appliedViewportWidth && clampedHeight == appliedViewportHeight)
        {
            return;
        }

        appliedViewportWidth = clampedWidth;
        appliedViewportHeight = clampedHeight;
        Volatile.Write(ref screencastDeviceWidth, 0);
        Volatile.Write(ref screencastDeviceHeight, 0);
        if (hostWindow is not null && !hostWindow.IsDisposed)
        {
            hostWindow.Size = new Size(clampedWidth, clampedHeight);
        }

        if (controller is not null)
        {
            try
            {
                var dpiScale = ResolveProcessDpiScale();
                if (Math.Abs(Volatile.Read(ref appliedRasterizationScale) - dpiScale) > 0.01)
                {
                    Volatile.Write(ref appliedRasterizationScale, dpiScale);
                    controller.RasterizationScale = dpiScale;
                }

                controller.Bounds = new Rectangle(0, 0, clampedWidth, clampedHeight);
            }
            catch
            {
                // Ignore resize race during teardown.
            }
        }
    }

    private void UpdateScreencastState()
    {
        var target = coreWebView2;
        if (target is null || disposing)
        {
            return;
        }

        var shouldCapture = !IsSuppressedOrHidden && captureVisuals;
        if (shouldCapture == screencastActive)
        {
            return;
        }

        screencastActive = shouldCapture;
        if (shouldCapture)
        {
            // Explicit maxWidth/maxHeight prevents Chromium from downscaling HiDPI/4K frames.
            _ = DispatchCdpFireAndForgetAsync(
                target,
                "Page.startScreencast",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{{\"format\":\"png\",\"everyNthFrame\":1,\"maxWidth\":{MaxViewportWidth},\"maxHeight\":{MaxViewportHeight}}}"));
            // Screencast only emits when a repaint happens. Capture an immediate seed frame so
            // switching from Native Cactbot -> HTML mode or resuming an idle overlay paints at once.
            _ = CaptureSeedFrameAsync(target);
        }
        else
        {
            _ = DispatchCdpFireAndForgetAsync(target, "Page.stopScreencast", "{}");
        }
    }

    private void OnScreencastFrameReceived(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
    {
        var target = coreWebView2;
        if (target is null || disposing)
        {
            return;
        }

        int sessionId;
        string? base64Data;
        try
        {
            using var doc = JsonDocument.Parse(e.ParameterObjectAsJson);
            sessionId = doc.RootElement.GetProperty("sessionId").GetInt32();
            base64Data = doc.RootElement.GetProperty("data").GetString();
            if (doc.RootElement.TryGetProperty("metadata", out var meta))
            {
                if (meta.TryGetProperty("deviceWidth", out var dw) && dw.TryGetDouble(out var devW) && devW > 1)
                {
                    Volatile.Write(ref screencastDeviceWidth, devW);
                }

                if (meta.TryGetProperty("deviceHeight", out var dh) && dh.TryGetDouble(out var devH) && devH > 1)
                {
                    Volatile.Write(ref screencastDeviceHeight, devH);
                }
            }
        }
        catch
        {
            return;
        }

        if (string.IsNullOrEmpty(base64Data) || !screencastActive)
        {
            _ = DispatchCdpFireAndForgetAsync(
                target,
                "Page.screencastFrameAck",
                string.Create(CultureInfo.InvariantCulture, $"{{\"sessionId\":{sessionId}}}"));
            return;
        }

        var minIntervalTicks = Stopwatch.Frequency / Math.Max(1, targetFps);
        var now = Stopwatch.GetTimestamp();
        var elapsed = now - Volatile.Read(ref lastFrameAckTimestamp);
        var ackDelayMs = elapsed < minIntervalTicks
            ? (int)Math.Clamp((minIntervalTicks - elapsed) * 1000 / Stopwatch.Frequency, 1, 100)
            : 0;

        // Keep the latest frame if a decode is already in flight so the final repaint of a UI
        // interaction (click/hover/dropdown) is never silently discarded.
        lock (stateLock)
        {
            pendingScreencastBase64 = base64Data;
        }

        if (Interlocked.Exchange(ref decodeInFlight, 1) == 0)
        {
            _ = Task.Run(DrainPendingScreencastFrames);
        }

        Volatile.Write(ref lastFrameAckTimestamp, now);
        if (ackDelayMs <= 0)
        {
            _ = DispatchCdpFireAndForgetAsync(
                target,
                "Page.screencastFrameAck",
                string.Create(CultureInfo.InvariantCulture, $"{{\"sessionId\":{sessionId}}}"));
        }
        else
        {
            _ = DelayedAckAsync(target, sessionId, ackDelayMs);
        }
    }

    private async Task DelayedAckAsync(CoreWebView2 target, int sessionId, int delayMs)
    {
        try
        {
            await Task.Delay(delayMs).ConfigureAwait(false);
            if (!disposing)
            {
                PostToSta(() =>
                {
                    if (!disposing && ReferenceEquals(coreWebView2, target))
                    {
                        _ = DispatchCdpFireAndForgetAsync(
                            target,
                            "Page.screencastFrameAck",
                            string.Create(CultureInfo.InvariantCulture, $"{{\"sessionId\":{sessionId}}}"));
                    }
                });
            }
        }
        catch
        {
            // Ignore shutdown races.
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string? message;
        try
        {
            message = e.TryGetWebMessageAsString();
        }
        catch
        {
            return;
        }

        if (string.IsNullOrEmpty(message))
        {
            return;
        }

        if (message.StartsWith(CactbotNativeBridge.MessagePrefix, StringComparison.Ordinal))
        {
            try
            {
                var json = message[CactbotNativeBridge.MessagePrefix.Length..];
                var version = Interlocked.Increment(ref cactbotVersion);
                var snapshot = CactbotNativeBridge.ParseSnapshot(json, Stopwatch.GetTimestamp(), version);
                Volatile.Write(ref latestCactbotSnapshot, snapshot);
            }
            catch (Exception ex)
            {
                if (debugMode)
                {
                    log.Warning($"Cactbot native bridge parse failed: {ex.Message}");
                }
            }

            return;
        }

        const string wsPrefix = "dalamud-act-compat:websocket:";
        if (webSocketConnected is not null && message.StartsWith(wsPrefix, StringComparison.Ordinal))
        {
            try
            {
                using var doc = JsonDocument.Parse(message[wsPrefix.Length..]);
                var evt = doc.RootElement.TryGetProperty("event", out var eProp) ? eProp.GetString() : null;
                var url = doc.RootElement.TryGetProperty("url", out var uProp) ? uProp.GetString() : null;
                if (string.Equals(evt, "open", StringComparison.OrdinalIgnoreCase) &&
                    Uri.TryCreate(url, UriKind.Absolute, out var uri))
                {
                    webSocketConnected(uri);
                }
            }
            catch
            {
                // Ignore non-standard probe payloads.
            }
        }
    }

    private void OnScriptDialogOpening(object? sender, CoreWebView2ScriptDialogOpeningEventArgs e)
    {
        // Keep headless pages non-blocking; confirm dialogs accept by default to match modal UX.
        if (e.Kind == CoreWebView2ScriptDialogKind.Confirm)
        {
            e.Accept();
        }
    }

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess && debugMode)
        {
            log.Warning($"Offscreen overlay '{OverlayTitle}' navigation status: {e.WebErrorStatus}");
        }

        if (coreWebView2 is { Source: { Length: > 0 } currentSource } &&
            Uri.TryCreate(currentSource, UriKind.Absolute, out var currentUri))
        {
            pageUri = currentUri;
        }

        NotifyOverlayStateOnSta();
        if (screencastActive && coreWebView2 is { } target)
        {
            _ = CaptureSeedFrameAsync(target);
        }
    }

    private void DrainPendingScreencastFrames()
    {
        try
        {
            while (!disposing)
            {
                string? nextBase64;
                lock (stateLock)
                {
                    nextBase64 = pendingScreencastBase64;
                    pendingScreencastBase64 = null;
                }

                if (string.IsNullOrEmpty(nextBase64))
                {
                    break;
                }

                try
                {
                    var pngBytes = Convert.FromBase64String(nextBase64);
                    var rgba = OffscreenFrameDecoder.DecodePngToStraightRgba(pngBytes, out var width, out var height);
                    if (width > 0 && height > 0 && rgba.Length > 0)
                    {
                        var nextId = Interlocked.Increment(ref frameSequence);
                        lock (stateLock)
                        {
                            latestFrame = new OffscreenFrameSnapshot(rgba, width, height, nextId);
                        }
                    }
                }
                catch
                {
                    // Drop malformed transient frame; next frame will recover automatically.
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref decodeInFlight, 0);
            var hasMore = false;
            lock (stateLock)
            {
                hasMore = !disposing && !string.IsNullOrEmpty(pendingScreencastBase64);
            }

            if (hasMore && Interlocked.Exchange(ref decodeInFlight, 1) == 0)
            {
                _ = Task.Run(DrainPendingScreencastFrames);
            }
        }
    }

    private async Task CaptureSeedFrameAsync(CoreWebView2 target)
    {
        try
        {
            var baselineSequence = Volatile.Read(ref frameSequence);
            await Task.Delay(60).ConfigureAwait(true);
            if (disposing || !screencastActive || !ReferenceEquals(coreWebView2, target))
            {
                return;
            }

            var response = await target.CallDevToolsProtocolMethodAsync(
                "Page.captureScreenshot",
                "{\"format\":\"png\",\"fromSurface\":true}").ConfigureAwait(true);
            if (string.IsNullOrWhiteSpace(response) || disposing)
            {
                return;
            }

            using var doc = JsonDocument.Parse(response);
            if (!doc.RootElement.TryGetProperty("data", out var dataProp))
            {
                return;
            }

            var base64Data = dataProp.GetString();
            if (string.IsNullOrEmpty(base64Data))
            {
                return;
            }

            _ = Task.Run(() =>
            {
                try
                {
                    var pngBytes = Convert.FromBase64String(base64Data);
                    var rgba = OffscreenFrameDecoder.DecodePngToStraightRgba(pngBytes, out var width, out var height);
                    if (width > 0 && height > 0 && rgba.Length > 0)
                    {
                        lock (stateLock)
                        {
                            if (Volatile.Read(ref frameSequence) == baselineSequence)
                            {
                                var nextId = Interlocked.Increment(ref frameSequence);
                                latestFrame = new OffscreenFrameSnapshot(rgba, width, height, nextId);
                            }
                        }
                    }
                }
                catch
                {
                }
            });
        }
        catch
        {
            // Ignore transient screenshot errors during navigation or teardown.
        }
    }

    private void NotifyOverlayStateOnSta()
    {
        var target = coreWebView2;
        if (target is null || disposing)
        {
            return;
        }

        var isLocked = !overlayMode || settings?.IsLocked != false;
        var isEditing = overlayMode && settings?.IsEditing == true;
        var script =
            $"document.documentElement.dataset.dalamudActCompatLocked='{isLocked.ToString().ToLowerInvariant()}';" +
            $"document.documentElement.dataset.dalamudActCompatEditing='{isEditing.ToString().ToLowerInvariant()}';" +
            $"document.dispatchEvent(new CustomEvent('onOverlayStateUpdate',{{detail:{{isLocked:{isLocked.ToString().ToLowerInvariant()},isEditing:{isEditing.ToString().ToLowerInvariant()}}}}}));";
        _ = target.ExecuteScriptAsync(script).ContinueWith(static _ => { }, TaskScheduler.Default);
    }

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        log.Warning($"Offscreen overlay '{OverlayTitle}' WebView2 process failed: {e.ProcessFailedKind}");
        if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
        {
            screencastActive = false;
            if (screencastReceiver is not null)
            {
                try
                {
                    screencastReceiver.DevToolsProtocolEventReceived -= OnScreencastFrameReceived;
                }
                catch
                {
                }
                screencastReceiver = null;
            }
            controller = null;
            coreWebView2 = null;
            statusValue = (int)OffscreenOverlayStatus.Error;
            statusDetail = "Browser process exited.";
        }
    }

    private static async Task DispatchCdpFireAndForgetAsync(CoreWebView2 target, string method, string json)
    {
        try
        {
            await target.CallDevToolsProtocolMethodAsync(method, json).ConfigureAwait(false);
        }
        catch
        {
            // Ignore transient CDP failures during navigation or shutdown.
        }
    }

    private void TrackBrowserProcess(uint processId)
    {
        if (processId > 0)
        {
            browserProcessIds.TryAdd((int)processId, 0);
        }
    }

    private void ShutdownOnSta()
    {
        CleanupOnSta();
        Application.ExitThread();
    }

    private void CleanupOnSta()
    {
        try
        {
            resizeFlushTimer?.Stop();
            resizeFlushTimer?.Dispose();
            resizeFlushTimer = null;
            autoHideTimer?.Stop();
            autoHideTimer?.Dispose();
            autoHideTimer = null;
        }
        catch
        {
        }

        try
        {
            if (screencastReceiver is not null)
            {
                screencastReceiver.DevToolsProtocolEventReceived -= OnScreencastFrameReceived;
                screencastReceiver = null;
            }

            if (coreWebView2 is not null)
            {
                coreWebView2.ProcessFailed -= OnProcessFailed;
                coreWebView2.WebMessageReceived -= OnWebMessageReceived;
                coreWebView2.ScriptDialogOpening -= OnScriptDialogOpening;
                coreWebView2.NavigationCompleted -= OnNavigationCompleted;
                coreWebView2 = null;
            }

            controller?.Close();
            controller = null;
            environment = null;
        }
        catch
        {
        }

        try
        {
            hostWindow?.Dispose();
            hostWindow = null;
        }
        catch
        {
        }

        ReleaseWebView2Loader();
    }

    private void FinalizeShutdown()
    {
        if (Interlocked.Exchange(ref shutdownFinalized, 1) == 0)
        {
            shutdownCompletion.TrySetResult();
        }
    }

    private void EnsureWebView2LoaderLoaded()
    {
        if (string.IsNullOrWhiteSpace(loaderPath) || !File.Exists(loaderPath))
        {
            return;
        }

        lock (LoaderSync)
        {
            if (loaderHandle == 0 || !string.Equals(loadedLoaderPath, loaderPath, StringComparison.OrdinalIgnoreCase))
            {
                if (NativeLibrary.TryLoad(loaderPath, out var handle))
                {
                    loaderHandle = handle;
                    loadedLoaderPath = loaderPath;
                }
            }

            if (loaderHandle != 0 && Interlocked.Exchange(ref loaderClaimed, 1) == 0)
            {
                loaderUserCount++;
            }
        }
    }

    private void ReleaseWebView2Loader()
    {
        if (Interlocked.Exchange(ref loaderClaimed, 0) == 0)
        {
            return;
        }

        lock (LoaderSync)
        {
            loaderUserCount = Math.Max(0, loaderUserCount - 1);
        }
    }

    public static double ResolveProcessDpiScale()
    {
        var now = Environment.TickCount64;
        var lastTick = Volatile.Read(ref cachedDpiTick);
        if (lastTick != long.MinValue && (now - lastTick) < DpiCacheDurationMilliseconds)
        {
            return Volatile.Read(ref cachedDpiScale);
        }

        var resolved = 1.0;
        try
        {
            using var current = Process.GetCurrentProcess();
            var hwnd = current.MainWindowHandle;
            var dpi = hwnd != 0 ? GetDpiForWindow(hwnd) : 0u;
            if (dpi == 0)
            {
                dpi = GetDpiForSystem();
            }

            if (dpi >= 96)
            {
                resolved = Math.Clamp(dpi / 96.0, 1.0, 4.0);
            }
        }
        catch
        {
            // Fallback to 1.0 on environments without per-monitor DPI APIs.
        }

        Volatile.Write(ref cachedDpiScale, resolved);
        Volatile.Write(ref cachedDpiTick, now);
        return resolved;
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    /// <summary>
    /// Never-shown native message window providing an HWND for CoreWebView2Controller
    /// without ever appearing on the desktop, taskbar, Alt-Tab, or stealing OS focus.
    /// </summary>
    private sealed class HiddenHostWindow : Form
    {
        public HiddenHostWindow(int width, int height)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-32000, -32000);
            Size = new Size(width, height);
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                // WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT
                cp.ExStyle |= 0x00000080 | 0x08000000 | 0x00000020;
                return cp;
            }
        }
    }
}
