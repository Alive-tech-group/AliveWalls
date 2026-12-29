package com.alivewall.app.engine

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Bitmap
import android.graphics.Color
import android.view.View
import android.webkit.ConsoleMessage
import android.webkit.RenderProcessGoneDetail
import android.webkit.WebChromeClient
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import androidx.webkit.WebViewAssetLoader
import com.alivewall.app.data.EngineSettings
import com.alivewall.app.data.LivelyPropertiesParser
import com.alivewall.app.data.LivelyProperty
import com.alivewall.app.data.WallpaperItem
import com.alivewall.app.data.WallpaperType
import java.io.File

object WebWallpaperRuntime {

    private const val ASSET_HOST = "appassets.androidplatform.net"

    fun createAssetLoader(context: Context): WebViewAssetLoader {
        val localRoot = File(context.filesDir, "wallpapers").apply { mkdirs() }
        return WebViewAssetLoader.Builder()
            .setDomain(ASSET_HOST)
            .addPathHandler("/assets/", WebViewAssetLoader.AssetsPathHandler(context))
            .addPathHandler("/local/", WebViewAssetLoader.InternalStoragePathHandler(context, localRoot))
            .build()
    }

    fun resolveUrl(item: WallpaperItem): String {
        return when (item.type) {
            WallpaperType.LOCAL_WEB -> "https://$ASSET_HOST/local/${item.sourcePath.trimStart('/')}"
            WallpaperType.WEB_URL -> item.sourcePath
            WallpaperType.LOCAL_VIDEO,
            WallpaperType.LOCAL_IMAGE -> ""
        }
    }

    @SuppressLint("SetJavaScriptEnabled")
    fun configureWebView(
        webView: WebView,
        context: Context,
        settingsProvider: () -> EngineSettings,
        propertiesProvider: () -> List<LivelyProperty>,
        onPageReady: (() -> Unit)? = null,
        onRenderProcessGone: ((Boolean) -> Unit)? = null
    ) {
        val assetLoader = createAssetLoader(context)

        webView.setBackgroundColor(Color.BLACK)
        webView.setLayerType(View.LAYER_TYPE_HARDWARE, null)
        webView.setRendererPriorityPolicy(WebView.RENDERER_PRIORITY_BOUND, true)
        webView.isVerticalScrollBarEnabled = false
        webView.isHorizontalScrollBarEnabled = false
        webView.overScrollMode = View.OVER_SCROLL_NEVER

        with(webView.settings) {
            javaScriptEnabled = true
            domStorageEnabled = true
            mediaPlaybackRequiresUserGesture = false
            allowFileAccess = false
            allowContentAccess = false
            mixedContentMode = WebSettings.MIXED_CONTENT_COMPATIBILITY_MODE
            cacheMode = WebSettings.LOAD_DEFAULT
            useWideViewPort = true
            loadWithOverviewMode = true
            setSupportZoom(false)
            builtInZoomControls = false
            displayZoomControls = false
            textZoom = 100
        }

        webView.webChromeClient = object : WebChromeClient() {
            override fun onConsoleMessage(consoleMessage: ConsoleMessage?): Boolean = true
        }

        webView.webViewClient = object : WebViewClient() {
            override fun shouldInterceptRequest(
                view: WebView?,
                request: WebResourceRequest?
            ): WebResourceResponse? {
                val url = request?.url ?: return null
                return assetLoader.shouldInterceptRequest(url)
            }

            override fun onPageStarted(view: WebView?, url: String?, favicon: Bitmap?) {
                super.onPageStarted(view, url, favicon)
                view?.evaluateJavascript(buildBootstrapScript(settingsProvider()), null)
            }

            override fun onPageFinished(view: WebView?, url: String?) {
                super.onPageFinished(view, url)
                val target = view ?: return
                val settings = settingsProvider()
                target.evaluateJavascript(buildBootstrapScript(settings), null)
                val propsJs = LivelyPropertiesParser.buildAllPropertiesJs(propertiesProvider())
                if (propsJs.isNotBlank()) {
                    target.evaluateJavascript(propsJs, null)
                }
                onPageReady?.invoke()
            }

            override fun onRenderProcessGone(
                view: WebView?,
                detail: RenderProcessGoneDetail?
            ): Boolean {
                onRenderProcessGone?.invoke(detail?.didCrash() == true)
                return true
            }
        }
    }

    fun buildBootstrapScript(settings: EngineSettings): String {
        val fps = settings.targetFps
        val muted = settings.muteAudio
        val renderScale = settings.renderScale.coerceIn(0.5f, 1.0f)
        return """
            (function() {
              window.__ALIVE_TARGET_FPS__ = $fps;
              window.__ALIVE_MUTED__ = $muted;
              window.__ALIVE_RENDER_SCALE__ = $renderScale;

              if (!window.__ALIVE_BRIDGE_INSTALLED__) {
                window.__ALIVE_BRIDGE_INSTALLED__ = true;
                window.__ALIVE_PAUSED__ = false;
                window.__ALIVE_AUDIO_CTXS__ = [];

                // Scale devicePixelRatio in JS so renderScale lowers WebGL/Canvas GPU load
                // while VirtualDisplay stays 100% fullscreen edge-to-edge on Samsung/Android GPUs.
                try {
                  var origDpr = window.devicePixelRatio || 1;
                  Object.defineProperty(window, 'devicePixelRatio', {
                    configurable: true,
                    get: function() {
                      var s = window.__ALIVE_RENDER_SCALE__ || 1;
                      return Math.max(0.75, origDpr * s);
                    }
                  });
                } catch (e) {}

                // Proper handle-tracked, pause-aware requestAnimationFrame throttle
                var origRAF = window.requestAnimationFrame.bind(window);
                var origCAF = window.cancelAnimationFrame.bind(window);
                var nextId = 1;
                var pending = new Map();
                var pausedQueue = new Map();
                var lastDispatchTs = 0;
                var nativeTickId = 0;

                function scheduleTick() {
                  if (nativeTickId !== 0 || window.__ALIVE_PAUSED__ || pending.size === 0) return;
                  nativeTickId = origRAF(function(ts) {
                    nativeTickId = 0;
                    if (window.__ALIVE_PAUSED__) {
                      pending.forEach(function(cb, id) { pausedQueue.set(id, cb); });
                      pending.clear();
                      return;
                    }
                    var targetFps = window.__ALIVE_TARGET_FPS__ || 30;
                    var minInterval = targetFps >= 120 ? 0 : (1000 / Math.max(15, targetFps));
                    if (minInterval === 0 || ts - lastDispatchTs >= minInterval * 0.92) {
                      lastDispatchTs = ts;
                      var batch = Array.from(pending.entries());
                      pending.clear();
                      for (var i = 0; i < batch.length; i++) {
                        try { batch[i][1](ts); } catch (e) {}
                      }
                    }
                    if (pending.size > 0 && !window.__ALIVE_PAUSED__) {
                      scheduleTick();
                    }
                  });
                }

                window.requestAnimationFrame = function(cb) {
                  if (typeof cb !== 'function') return 0;
                  var id = nextId++;
                  if (window.__ALIVE_PAUSED__) {
                    pausedQueue.set(id, cb);
                  } else {
                    pending.set(id, cb);
                    scheduleTick();
                  }
                  return id;
                };

                window.cancelAnimationFrame = function(id) {
                  pending.delete(id);
                  pausedQueue.delete(id);
                  if (pending.size === 0 && nativeTickId !== 0) {
                    origCAF(nativeTickId);
                    nativeTickId = 0;
                  }
                };

                // Lightweight audio mute handling (no MutationObserver DOM overhead)
                function applyMediaMute() {
                  var m = !!window.__ALIVE_MUTED__;
                  try {
                    var media = document.querySelectorAll('video, audio');
                    for (var i = 0; i < media.length; i++) {
                      media[i].muted = m;
                    }
                  } catch (e) {}
                }

                window.__ALIVE_SET_MUTED__ = function(m) {
                  window.__ALIVE_MUTED__ = !!m;
                  applyMediaMute();
                  if (window.__ALIVE_MASTER_GAIN__) {
                    try { window.__ALIVE_MASTER_GAIN__.gain.value = window.__ALIVE_MUTED__ ? 0 : 1; } catch (e) {}
                  }
                };

                document.addEventListener('play', function(e) {
                  var el = e.target;
                  if (el && (el.tagName === 'VIDEO' || el.tagName === 'AUDIO')) {
                    if (window.__ALIVE_MUTED__) el.muted = true;
                    if (window.__ALIVE_PAUSED__) {
                      el.__aliveWasPlaying = true;
                      try { el.pause(); } catch (err) {}
                    }
                  }
                }, true);

                try {
                  var OrigAC = window.AudioContext || window.webkitAudioContext;
                  if (OrigAC && !window.__ALIVE_AC_WRAPPED__) {
                    window.__ALIVE_AC_WRAPPED__ = true;
                    var WrappedAC = function() {
                      var ctx = new OrigAC();
                      try {
                        window.__ALIVE_AUDIO_CTXS__.push(ctx);
                        var gain = ctx.createGain();
                        gain.gain.value = window.__ALIVE_MUTED__ ? 0 : 1;
                        gain.connect(ctx.destination);
                        window.__ALIVE_MASTER_GAIN__ = gain;
                        if (window.__ALIVE_PAUSED__ && typeof ctx.suspend === 'function') {
                          ctx.suspend();
                        }
                      } catch (e) {}
                      return ctx;
                    };
                    WrappedAC.prototype = OrigAC.prototype;
                    if (window.AudioContext) window.AudioContext = WrappedAC;
                    if (window.webkitAudioContext) window.webkitAudioContext = WrappedAC;
                  }
                } catch (e) {}

                applyMediaMute();

                // Global pause gate (freezes RAF, media elements, and AudioContexts)
                window.__ALIVE_SET_PAUSED__ = function(paused) {
                  var next = !!paused;
                  if (window.__ALIVE_PAUSED__ === next) return;
                  window.__ALIVE_PAUSED__ = next;

                  if (next) {
                    if (nativeTickId !== 0) {
                      origCAF(nativeTickId);
                      nativeTickId = 0;
                    }
                    pending.forEach(function(cb, id) { pausedQueue.set(id, cb); });
                    pending.clear();
                    try {
                      var media = document.querySelectorAll('video, audio');
                      for (var i = 0; i < media.length; i++) {
                        if (!media[i].paused) {
                          media[i].__aliveWasPlaying = true;
                          media[i].pause();
                        }
                      }
                    } catch (e) {}
                    for (var c = 0; c < window.__ALIVE_AUDIO_CTXS__.length; c++) {
                      try { window.__ALIVE_AUDIO_CTXS__[c].suspend(); } catch (e) {}
                    }
                  } else {
                    try {
                      var mediaR = document.querySelectorAll('video, audio');
                      for (var j = 0; j < mediaR.length; j++) {
                        if (mediaR[j].__aliveWasPlaying) {
                          mediaR[j].__aliveWasPlaying = false;
                          if (window.__ALIVE_MUTED__) mediaR[j].muted = true;
                          var p = mediaR[j].play();
                          if (p && p.catch) p.catch(function(){});
                        }
                      }
                    } catch (e) {}
                    for (var d = 0; d < window.__ALIVE_AUDIO_CTXS__.length; d++) {
                      try { window.__ALIVE_AUDIO_CTXS__[d].resume(); } catch (e) {}
                    }
                    lastDispatchTs = 0;
                    pausedQueue.forEach(function(cb, id) { pending.set(id, cb); });
                    pausedQueue.clear();
                    scheduleTick();
                  }

                  window.__ALIVE_NOTIFY_VISIBLE__(!next);
                };

                // LivelyProperty bridge
                window.__ALIVE_UPDATE_PROP__ = function(key, val) {
                  if (typeof window.livelyPropertyListener === 'function') {
                    try { window.livelyPropertyListener(key, val); } catch (e) {}
                  }
                };

                // Parallax bridge
                window.__ALIVE_DISPATCH_PARALLAX__ = function(x, y, xStep, yStep) {
                  window.dispatchEvent(new CustomEvent('alive:parallax', {
                    detail: { x: x, y: y, xStep: xStep, yStep: yStep }
                  }));
                };

                // Gyro bridge
                window.__ALIVE_DISPATCH_GYRO__ = function(pitch, roll, x, y, z) {
                  window.dispatchEvent(new CustomEvent('alive:gyro', {
                    detail: { pitch: pitch, roll: roll, x: x, y: y, z: z }
                  }));
                };

                // Visibility bridge
                window.__ALIVE_NOTIFY_VISIBLE__ = function(v) {
                  if (typeof window.__aliveSetVisible === 'function') {
                    try { window.__aliveSetVisible(!!v); } catch (e) {}
                  }
                  if (typeof window.livelyWallpaperPlaybackChanged === 'function') {
                    try { window.livelyWallpaperPlaybackChanged(JSON.stringify({ IsPaused: !v })); } catch (e) {}
                  }
                };
              } else {
                if (window.__ALIVE_SET_MUTED__) window.__ALIVE_SET_MUTED__($muted);
              }
            })();
        """.trimIndent()
    }

    fun applyRuntimeSettingsJs(settings: EngineSettings): String {
        val renderScale = settings.renderScale.coerceIn(0.5f, 1.0f)
        return "window.__ALIVE_TARGET_FPS__=${settings.targetFps};window.__ALIVE_RENDER_SCALE__=$renderScale;if(window.__ALIVE_SET_MUTED__){window.__ALIVE_SET_MUTED__(${settings.muteAudio});}"
    }

    fun applyPausedJs(paused: Boolean): String {
        return "if(window.__ALIVE_SET_PAUSED__){window.__ALIVE_SET_PAUSED__($paused);}"
    }

    fun applyVisibilityJs(visible: Boolean): String = applyPausedJs(!visible)
}
