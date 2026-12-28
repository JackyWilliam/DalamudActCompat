using DalamudActCompat.Audio;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

// Native audio / TTS management and independent WASAPI device routing (with built-in Edge Neural v2 + EdgeTTS.Dalamud IPC support).
public sealed partial class ControlCenterWindow
{
    private bool audioPage;
    private string audioTestPhrase = string.Empty;
    private volatile IReadOnlyList<AudioOutputDeviceInfo> cachedAudioDevices = [];
    private volatile IReadOnlyList<NativeSpeechVoiceInfo> cachedNativeVoices = [];
    private bool audioCatalogLoaded;
    private volatile bool audioVoicesLoading;
    private int voiceRefreshSequence;
    private bool cachedVoicesIncludedOneCore = true;
    private string? audioActionFeedback;

    internal NativeAudioManager? AudioManager { get; set; }

    internal Func<bool>? PlayAudioTestSound { get; set; }

    public void OpenAudioSettings()
    {
        selectedPage = Page.Diagnostics;
        scenesPage = false;
        audioPage = true;
        skinSettings.Close();
        ShowAnimated();
    }

    private bool DrawAudioRoutingCard()
    {
        var changed = false;
        var audio = configuration.Audio;
        var manage = text.Get("管理音频", "Manage audio");
        DactUi.BeginCard("settings-audio", null);
        DactUi.CardTitleRow(
            text.Get("原生音频与 TTS 路由", "Native audio & TTS routing"),
            null,
            DactUi.ButtonWidth(manage, ButtonKind.Ghost, "gear"),
            () =>
            {
                if (DactUi.Button(manage + "##audio-manage", ButtonKind.Ghost, "gear"))
                {
                    audioPage = true;
                    RefreshAudioCatalogs(audio.IncludeOneCoreVoices);
                }
            });

        if (AudioManager is { } manager)
        {
            var telemetry = manager.GetTelemetry();
            DactUi.Pill(
                text.Format($"当前引擎：{telemetry.EffectiveBackendName}", $"Active: {telemetry.EffectiveBackendName}"),
                telemetry.EffectiveBackendName == "None" ? PillTone.Warn : PillTone.Ok);
            var edgeLabel = FormatEdgeTtsPillLabel(telemetry.EdgeTtsStatus, telemetry.EdgeTtsDegraded);
            DactUi.SameLineIfFits(DactUi.PillWidth(edgeLabel));
            DactUi.Pill(
                edgeLabel,
                telemetry.EdgeTtsDegraded || telemetry.EdgeTtsStatus.IsLegacyV1Protocol
                    ? PillTone.Warn
                    : telemetry.EdgeTtsStatus.IsAvailable
                        ? PillTone.Ok
                        : PillTone.Off);
            var deviceLabel = string.IsNullOrWhiteSpace(audio.OutputDeviceId)
                ? text.Get("系统默认输出设备", "System default output")
                : telemetry.SelectedDeviceName;
            DactUi.Hint(text.Format(
                $"独立输出设备：{deviceLabel} · 内置 Edge 神经语音 v2（独立设备 + 极速缓存），兼容 EdgeTTS.Dalamud / ACT.FoxTTS / 原生语音。",
                $"Output device: {deviceLabel} · Built-in Edge Neural v2 (independent device + cache), compatible with EdgeTTS.Dalamud / ACT.FoxTTS / native speech."));
        }
        else
        {
            DactUi.Hint(text.Get(
                "统一管理内置 Edge 神经语音、原生 TTS、独立音频输出设备与 EdgeTTS.Dalamud 兼容路由。",
                "Manage built-in Edge Neural TTS, native speech, independent WASAPI audio output routing, and EdgeTTS.Dalamud integration."));
        }

        var muteTts = audio.MuteAllTts;
        if (DactUi.ToggleRow(
                text.Get("全局静音 TTS 语音播报", "Mute all TTS speech"),
                ref muteTts))
        {
            audio.MuteAllTts = muteTts;
            if (muteTts) AudioManager?.StopTts();
            changed = true;
        }

        DactUi.EndCard();
        return changed;
    }

    private bool DrawAudioPage()
    {
        var audio = configuration.Audio;
        if (!audioCatalogLoaded)
        {
            RefreshAudioCatalogs(audio.IncludeOneCoreVoices);
        }

        var changed = false;
        var back = text.Get("返回设置", "Back to Settings");
        DactUi.PageHeader(
            text.Get("原生音频与 TTS 路由", "Native audio & TTS routing"),
            text.Get(
                "设置 / 音频与 TTS · 内置 Edge 神经语音 v2、EdgeTTS.Dalamud 兼容和独立 WASAPI 音频设备输出。",
                "Settings / Audio & TTS · Built-in Edge Neural v2, EdgeTTS.Dalamud IPC, and independent WASAPI audio routing."),
            DactUi.ButtonWidth(back),
            () =>
            {
                if (DactUi.Button(back + "##audio-back")) audioPage = false;
            });

        var telemetry = AudioManager?.GetTelemetry();

        if (DactUi.BeginGrid("audio-settings-grid", 14))
        {
            using (DactUi.Gap(14))
            {
                changed |= DrawAudioEngineCard(audio, telemetry);
                changed |= DrawBuiltInEdgeNeuralCard(audio);
                changed |= DrawOnlineWindowsSpeechCard(audio);
                changed |= DrawNativeSpeechCard(audio);
            }
            DactUi.NextColumn();
            using (DactUi.Gap(14))
            {
                changed |= DrawAudioDeviceRoutingCard(audio, telemetry);
                DrawAudioTestAndStatusCard(audio, telemetry);
            }
            DactUi.EndGrid();
        }

        if (changed)
        {
            audio.Normalize();
        }

        return changed;
    }

    private bool DrawAudioEngineCard(AudioSettings audio, AudioRuntimeTelemetry? telemetry)
    {
        var changed = false;
        DactUi.BeginCard("audio-engine", text.Get("TTS 语音引擎", "TTS engine"));

        var backendModes = new[]
        {
            TtsBackendMode.Auto,
            TtsBackendMode.NativeEdgeNeural,
            TtsBackendMode.EdgeTtsDalamud,
            TtsBackendMode.NativeWindows,
            TtsBackendMode.ExternalFoxTts,
        };
        var backendLabels = new[]
        {
            text.Get("智能优先（自动选择最快可用 Edge / FoxTTS / 原生）", "Auto (best available Edge / FoxTTS / Native)"),
            text.Get("DACT 内置 Edge 神经语音（新版 v2 + 独立设备 + 缓存）", "DACT Built-in Edge Neural (v2 + WASAPI + cache)"),
            text.Get("EdgeTTS.Dalamud 插件（卫月 IPC）", "EdgeTTS.Dalamud plugin (Dalamud IPC)"),
            // The same engine speaks both kinds; calling an online voice offline here misled people.
            WindowsVoiceRenderer.NeedsNetwork(audio.NativeVoiceId)
                ? text.Get("DACT 原生语音（联网 Windows 语音）", "DACT Native (online Windows voice)")
                : text.Get("DACT 原生语音（离线 Windows SAPI / OneCore）", "DACT Native (offline Windows SAPI / OneCore)"),
            text.Get("外部 Host（ACT.FoxTTS）", "External Host (ACT.FoxTTS)"),
        };
        var selectedBackend = Array.IndexOf(backendModes, audio.TtsBackend);
        if (selectedBackend < 0) selectedBackend = 0;

        DactUi.BeginField(text.Get("首选语音后端", "Preferred TTS backend"));
        if (DactUi.Select("audio-backend", backendLabels, ref selectedBackend))
        {
            audio.TtsBackend = backendModes[selectedBackend];
            AudioManager?.ResetEdgeTtsHealth();
            changed = true;
        }
        DactUi.EndField();

        // Live EdgeTTS.Dalamud status + shortcut to /edgetts settings.
        if (telemetry is not null)
        {
            var edgeStatus = telemetry.EdgeTtsStatus;
            var statusLabel = FormatEdgeTtsPillLabel(edgeStatus, telemetry.EdgeTtsDegraded);
            DactUi.Pill(
                statusLabel,
                telemetry.EdgeTtsDegraded || edgeStatus.IsLegacyV1Protocol
                    ? PillTone.Warn
                    : edgeStatus.IsAvailable
                        ? PillTone.Ok
                        : edgeStatus.IsInstalled
                            ? PillTone.Warn
                            : PillTone.Off);
            if (edgeStatus.IsAvailable)
            {
                var openLabel = text.Get("打开 EdgeTTS 设置", "Open EdgeTTS settings");
                DactUi.SameLineIfFits(DactUi.ButtonWidth(openLabel, ButtonKind.Ghost));
                if (DactUi.Button(openLabel + "##audio-open-edgetts", ButtonKind.Ghost))
                {
                    if (AudioManager?.TryOpenEdgeTtsSettings() != true)
                    {
                        audioActionFeedback = text.Get("请在游戏内输入 /edgetts 打开设置。", "Type /edgetts in-game to open EdgeTTS settings.");
                    }
                }
            }

            if (edgeStatus.IsLegacyV1Protocol)
            {
                DactUi.Hint(text.Get(
                    "检测到本地 EdgeTTS.Dalamud 为旧版 1.0.1.0（旧 v1 协议新文本会被微软接口 403 拦截，仅旧缓存可播）。「智能优先」已自动改用 DACT 内置新版 Edge v2 引擎（0 等待、无报错、支持独立 WASAPI 设备）；待 EdgeTTS.Dalamud 更新后会自动无缝接管。",
                    "Installed EdgeTTS.Dalamud 1.0.1.0 uses the legacy v1 handshake (Microsoft returns 403 on uncached text). Auto mode routes directly to DACT's built-in Edge Neural v2 engine with zero timeout lag and full WASAPI device routing."));
            }
            else if (telemetry.EdgeTtsDegraded)
            {
                DactUi.Hint(text.Get(
                    "EdgeTTS.Dalamud 合成失败或超时，已自动回退至 DACT 内置 Edge v2 / 备用引擎。更新或检查代理后点击「试听 TTS」即可重测。",
                    "EdgeTTS.Dalamud synthesis failed or timed out; fell back to DACT built-in Edge v2 / fallback backend."));
            }
            else if (edgeStatus.IsAvailable)
            {
                DactUi.Hint(text.Get(
                    "已连接新版 EdgeTTS.Dalamud IPC（含 EdgeTTS.Speak / SpeakWithOptions / Stop），可无缝接管 Cactbot、Triggernometry、抹茶和通用插件的 TTS。",
                    "Connected to EdgeTTS.Dalamud IPC (Speak / SpeakWithOptions / Stop). All Cactbot, Triggernometry, Matcha, and generic plugin TTS will route cleanly."));
            }
            else
            {
                DactUi.Hint(text.Get(
                    "未检测到 EdgeTTS.Dalamud 插件；DACT 内置 Edge 神经语音 v2 与离线 Windows 语音可独立工作，无需额外插件。",
                    "EdgeTTS.Dalamud is not loaded; DACT's built-in Edge Neural v2 and offline Windows voices work standalone."));
            }
        }

        if (audio.TtsBackend == TtsBackendMode.EdgeTtsDalamud ||
            (audio.TtsBackend == TtsBackendMode.Auto && (telemetry?.EdgeTtsStatus.IsAvailable == true || audio.EdgeTtsOverrideOptions)))
        {
            var overrideEdge = audio.EdgeTtsOverrideOptions;
            if (DactUi.ToggleRow(
                    text.Get("使用 DACT 覆盖 EdgeTTS.Dalamud 语速/音调/音量", "Override EdgeTTS.Dalamud speed / pitch / volume"),
                    ref overrideEdge))
            {
                audio.EdgeTtsOverrideOptions = overrideEdge;
                changed = true;
            }

            if (audio.EdgeTtsOverrideOptions)
            {
                DactUi.BeginField(text.Get("EdgeTTS 语速", "EdgeTTS speed"));
                var speed = audio.EdgeTtsSpeed;
                if (DactUi.SliderInt("audio-edge-speed", ref speed, 50, 200, $"{speed}%"))
                {
                    audio.EdgeTtsSpeed = speed;
                    changed = true;
                }
                DactUi.EndField();

                DactUi.BeginField(text.Get("EdgeTTS 音调", "EdgeTTS pitch"));
                var pitch = audio.EdgeTtsPitch;
                if (DactUi.SliderInt("audio-edge-pitch", ref pitch, 50, 200, $"{pitch}%"))
                {
                    audio.EdgeTtsPitch = pitch;
                    changed = true;
                }
                DactUi.EndField();

                DactUi.BeginField(text.Get("EdgeTTS 音量", "EdgeTTS volume"));
                var edgeVol = audio.EdgeTtsVolume;
                if (DactUi.SliderInt("audio-edge-vol", ref edgeVol, 0, 100, $"{edgeVol}%"))
                {
                    audio.EdgeTtsVolume = edgeVol;
                    changed = true;
                }
                DactUi.EndField();
            }
        }

        var allowFallback = audio.AllowFallback;
        if (DactUi.ToggleRow(
                text.Get("引擎不可用时自动回退备用引擎", "Automatically fall back when preferred engine is unavailable"),
                ref allowFallback))
        {
            audio.AllowFallback = allowFallback;
            changed = true;
        }

        var queueLabels = new[]
        {
            text.Get("按顺序排队播报", "Queue in order"),
            text.Get("打断上一句立即播报", "Interrupt previous"),
            text.Get("允许重叠混音", "Overlap concurrently"),
        };
        var queuePolicy = (int)audio.QueuePolicy;
        DactUi.BeginField(text.Get("DACT 语音并发策略", "DACT TTS queue policy"));
        if (DactUi.Select("audio-queue-policy", queueLabels, ref queuePolicy))
        {
            audio.QueuePolicy = (TtsQueuePolicy)queuePolicy;
            changed = true;
        }
        DactUi.EndField();

        var muteTts = audio.MuteAllTts;
        if (DactUi.ToggleRow(text.Get("全局静音 TTS", "Mute all TTS"), ref muteTts))
        {
            audio.MuteAllTts = muteTts;
            if (muteTts) AudioManager?.StopTts();
            changed = true;
        }

        var muteSounds = audio.MuteAllSounds;
        if (DactUi.ToggleRow(text.Get("全局静音音效（playSound）", "Mute all sound effects (playSound)"), ref muteSounds))
        {
            audio.MuteAllSounds = muteSounds;
            if (muteSounds) AudioManager?.StopSounds();
            changed = true;
        }

        DactUi.EndCard();
        return changed;
    }

    private bool DrawBuiltInEdgeNeuralCard(AudioSettings audio)
    {
        var changed = false;
        var clearLabel = text.Get("清理缓存", "Clear cache");
        DactUi.BeginCard("audio-builtin-edge", null);
        DactUi.CardTitleRow(
            text.Get("DACT 内置 Edge 神经语音（v2）", "DACT Built-in Edge Neural (v2)"),
            null,
            DactUi.ButtonWidth(clearLabel, ButtonKind.Ghost),
            () =>
            {
                if (DactUi.Button(clearLabel + "##audio-clear-edge-cache", ButtonKind.Ghost, disabled: AudioManager is null))
                {
                    var removed = AudioManager?.ClearBuiltInEdgeCache() ?? 0;
                    audioActionFeedback = text.Format($"已清理 {removed} 条内置 Edge 语音缓存。", $"Cleared {removed} cached Edge TTS audio files.");
                }
            });

        var voiceIds = NativeEdgeTtsSynthesizer.BuiltInVoices.Select(static v => v.ShortName).ToList();
        var voiceLabels = NativeEdgeTtsSynthesizer.BuiltInVoices.Select(static v => v.DisplayName).ToList();
        var selectedVoice = voiceIds.FindIndex(v => string.Equals(v, audio.BuiltInEdgeVoice, StringComparison.OrdinalIgnoreCase));
        if (selectedVoice < 0)
        {
            selectedVoice = voiceIds.Count;
            voiceIds.Add(audio.BuiltInEdgeVoice);
            voiceLabels.Add(audio.BuiltInEdgeVoice);
        }

        DactUi.BeginField(text.Get("微软神经语音角色", "Azure Neural voice"));
        if (DactUi.Select("audio-builtin-edge-voice", voiceLabels.ToArray(), ref selectedVoice))
        {
            audio.BuiltInEdgeVoice = voiceIds[selectedVoice];
            changed = true;
        }
        DactUi.EndField();

        DactUi.BeginField(text.Get("语速", "Speed"));
        var speed = audio.BuiltInEdgeSpeed;
        if (DactUi.SliderInt("audio-builtin-edge-speed", ref speed, 50, 200, $"{speed}%"))
        {
            audio.BuiltInEdgeSpeed = speed;
            changed = true;
        }
        DactUi.EndField();

        DactUi.BeginField(text.Get("音调", "Pitch"));
        var pitch = audio.BuiltInEdgePitch;
        if (DactUi.SliderInt("audio-builtin-edge-pitch", ref pitch, 50, 200, $"{pitch}%"))
        {
            audio.BuiltInEdgePitch = pitch;
            changed = true;
        }
        DactUi.EndField();

        DactUi.BeginField(text.Get("可选代理（留空直连）", "Optional proxy (blank = direct)"));
        var proxy = audio.BuiltInEdgeProxy;
        if (DactUi.Input("audio-builtin-edge-proxy", ref proxy, "http://127.0.0.1:7890 / socks5://127.0.0.1:7891", 200))
        {
            audio.BuiltInEdgeProxy = proxy;
            changed = true;
        }
        DactUi.EndField();

        DactUi.Hint(text.Get(
            "参考 AtmoOmen/EdgeTTS 新版 v2 握手实现，带内存+磁盘双级缓存（重复报点 <1ms），并直接走右侧选定的独立 WASAPI 音频设备输出。",
            "Uses the updated Edge TTS v2 handshake with memory + disk MP3 caching (<1ms on repeat callouts) and routes directly through the independent WASAPI output device."));

        DactUi.EndCard();
        return changed;
    }

    private bool DrawAudioDeviceRoutingCard(AudioSettings audio, AudioRuntimeTelemetry? telemetry)
    {
        var changed = false;
        var refreshLabel = text.Get("刷新设备", "Refresh");
        DactUi.BeginCard("audio-device", null);
        DactUi.CardTitleRow(
            text.Get("独立音频设备路由", "Independent audio output device"),
            null,
            DactUi.ButtonWidth(refreshLabel, ButtonKind.Ghost, "refresh"),
            () =>
            {
                if (DactUi.Button(refreshLabel + "##audio-refresh-devices", ButtonKind.Ghost, "refresh"))
                {
                    RefreshAudioDevices();
                }
            });

        var deviceIds = new List<string> { string.Empty };
        var deviceLabels = new List<string> { text.Get("跟随 Windows 默认输出设备", "Windows default output device") };
        var selectedIndex = 0;

        foreach (var device in cachedAudioDevices)
        {
            var label = device.IsDefault
                ? text.Format($"{device.Name}（默认）", $"{device.Name} (Default)")
                : device.Name;
            if (string.Equals(device.Id, audio.OutputDeviceId, StringComparison.OrdinalIgnoreCase))
            {
                selectedIndex = deviceIds.Count;
            }
            deviceIds.Add(device.Id);
            deviceLabels.Add(label);
        }

        if (!string.IsNullOrWhiteSpace(audio.OutputDeviceId) && selectedIndex == 0)
        {
            var missingName = string.IsNullOrWhiteSpace(audio.OutputDeviceName)
                ? audio.OutputDeviceId
                : audio.OutputDeviceName;
            selectedIndex = deviceIds.Count;
            deviceIds.Add(audio.OutputDeviceId);
            deviceLabels.Add(text.Format($"{missingName}（未连接，暂用默认）", $"{missingName} (Disconnected, using default)"));
        }

        DactUi.BeginField(text.Get("WASAPI 输出设备", "WASAPI output device"));
        if (DactUi.Select("audio-output-device", deviceLabels.ToArray(), ref selectedIndex))
        {
            audio.OutputDeviceId = deviceIds[selectedIndex];
            audio.OutputDeviceName = selectedIndex == 0
                ? string.Empty
                : cachedAudioDevices.FirstOrDefault(d => string.Equals(d.Id, audio.OutputDeviceId, StringComparison.OrdinalIgnoreCase))?.Name
                  ?? audio.OutputDeviceName;
            changed = true;
        }
        DactUi.EndField();

        DactUi.Hint(text.Get(
            "独立 WASAPI 路由对 DACT 内置 Edge 神经语音、离线 Windows 语音、OverlayPlugin 音效（playSound）与好友提示音全部生效，且不会改动游戏在 Windows 音量合成器中的音量；可单独输出到虚拟声卡实现 OBS 直播音轨分离。",
            "Independent WASAPI routing applies to DACT built-in Edge Neural TTS, offline Windows voices, OverlayPlugin sounds (playSound), and friend alerts without altering the game's Windows mixer volume—ideal for virtual audio cables / OBS track separation."));

        DactUi.BeginField(text.Get("主音量", "Master volume"));
        var master = audio.MasterVolume;
        if (DactUi.SliderInt("audio-master-vol", ref master, 0, 100, $"{master}%"))
        {
            audio.MasterVolume = master;
            changed = true;
        }
        DactUi.EndField();

        DactUi.BeginField(text.Get("DACT TTS 音量", "DACT TTS volume"));
        var ttsVol = audio.TtsVolume;
        if (DactUi.SliderInt("audio-tts-vol", ref ttsVol, 0, 100, $"{ttsVol}%"))
        {
            audio.TtsVolume = ttsVol;
            changed = true;
        }
        DactUi.EndField();

        DactUi.BeginField(text.Get("音效音量（playSound）", "Sound effect volume (playSound)"));
        var soundVol = audio.SoundVolume;
        if (DactUi.SliderInt("audio-sound-vol", ref soundVol, 0, 100, $"{soundVol}%"))
        {
            audio.SoundVolume = soundVol;
            changed = true;
        }
        DactUi.EndField();

        var routeFriendSound = audio.RouteFriendNotificationSound;
        if (DactUi.ToggleRow(
                text.Get("好友来信提示音也路由到此独立设备", "Route friend message sounds to this device"),
                ref routeFriendSound))
        {
            audio.RouteFriendNotificationSound = routeFriendSound;
            changed = true;
        }

        if (telemetry?.UsingFallbackDevice == true)
        {
            DactUi.Pill(
                text.Get("所选设备当前离线，已自动回退到系统默认设备", "Selected device offline; fell back to default"),
                PillTone.Warn);
        }

        DactUi.EndCard();
        return changed;
    }

    private bool DrawNativeSpeechCard(AudioSettings audio)
    {
        var changed = false;
        var refreshLabel = text.Get("刷新语音", "Refresh");
        DactUi.BeginCard("audio-native-speech", null);
        DactUi.CardTitleRow(
            text.Get("离线 Windows 语音（断网兜底）", "Offline Windows speech (fallback)"),
            null,
            DactUi.ButtonWidth(refreshLabel, ButtonKind.Ghost, "refresh"),
            () =>
            {
                if (DactUi.Button(refreshLabel + "##audio-refresh-voices", ButtonKind.Ghost, "refresh", disabled: audioVoicesLoading))
                {
                    RefreshNativeVoices(audio.IncludeOneCoreVoices);
                }
            });

        var includeOneCore = audio.IncludeOneCoreVoices;
        if (DactUi.ToggleRow(
                text.Get("包含 Windows OneCore 语音", "Include Windows OneCore voices"),
                ref includeOneCore))
        {
            audio.IncludeOneCoreVoices = includeOneCore;
            changed = true;
            RefreshNativeVoices(includeOneCore);
        }

        DactUi.BeginField(text.Get("离线语音角色", "Offline voice"));
        changed |= DrawWindowsVoiceSelect("audio-native-voice", audio, online: false);
        DactUi.EndField();
        if (!WindowsVoiceRenderer.NeedsNetwork(audio.NativeVoiceId))
        {
            changed |= DrawNativeRate(audio, text.Get("离线语速", "Offline speech rate"));
        }

        DactUi.EndCard();
        return changed;
    }

    // Windows lists the online voices of third-party voice packs among its own, and DACT used to show
    // them under "offline". They get their own card, which most players, having no such pack, never see.
    private bool DrawOnlineWindowsSpeechCard(AudioSettings audio)
    {
        var selected = WindowsVoiceRenderer.NeedsNetwork(audio.NativeVoiceId);
        if (!selected && !cachedNativeVoices.Any(static voice => WindowsVoiceRenderer.NeedsNetwork(voice.Id)))
        {
            return false;
        }

        DactUi.BeginCard("audio-online-speech", text.Get("联网 Windows 语音", "Online Windows speech"));
        DactUi.Hint(text.Get(
            "由电脑上装的第三方语音包提供，要联网才能播报，断网时不会出声。",
            "Provided by a third-party voice pack on this PC. Needs the internet and stays silent without it."));
        DactUi.BeginField(text.Get("联网语音角色", "Online voice"));
        var changed = DrawWindowsVoiceSelect("audio-online-voice", audio, online: true);
        DactUi.EndField();
        if (selected)
        {
            changed |= DrawNativeRate(audio, text.Get("联网语速", "Online speech rate"));
        }
        DactUi.EndCard();
        return changed;
    }

    private bool DrawWindowsVoiceSelect(string id, AudioSettings audio, bool online)
    {
        var (ids, labels, selected) = ListWindowsVoices(cachedNativeVoices, audio.NativeVoiceId, online, text);
        if (!DactUi.Select(id, labels, ref selected)) return false;
        audio.NativeVoiceId = ids[selected];
        return true;
    }

    /// <summary>
    /// The choices of one of the two voice lists. Both set the same voice, so the list the saved voice
    /// is not in starts with an entry that says so, and picking that entry keeps the saved voice.
    /// </summary>
    internal static (string[] Ids, string[] Labels, int Selected) ListWindowsVoices(
        IReadOnlyList<NativeSpeechVoiceInfo> voices, string savedId, bool online, UiText text)
    {
        var savedHere = WindowsVoiceRenderer.NeedsNetwork(savedId) == online;
        var ids = new List<string>();
        var labels = new List<string>();
        if (online)
        {
            ids.Add(savedHere ? string.Empty : savedId);
            labels.Add(text.Get("不使用（用离线语音）", "None (use the offline voice)"));
        }
        else
        {
            if (!savedHere)
            {
                ids.Add(savedId);
                labels.Add(text.Get("未使用（正在用联网语音）", "Not in use (an online voice is selected)"));
            }
            ids.Add(string.Empty);
            labels.Add(text.Get("系统默认语音", "System default voice"));
        }

        var selected = 0;
        foreach (var voice in voices.Where(voice => WindowsVoiceRenderer.NeedsNetwork(voice.Id) == online))
        {
            if (savedHere && string.Equals(voice.Id, savedId, StringComparison.OrdinalIgnoreCase)) selected = ids.Count;
            ids.Add(voice.Id);
            labels.Add(voice.IsOneCore ? $"{voice.Name} [OneCore]" : voice.Name);
        }

        // Its voice pack may be gone, or the list still loading; the choice itself must stay visible.
        if (savedHere && selected == 0 && !string.IsNullOrWhiteSpace(savedId))
        {
            selected = ids.Count;
            ids.Add(savedId);
            labels.Add(text.Format($"已保存语音（{savedId}）", $"Saved voice ({savedId})"));
        }
        return (ids.ToArray(), labels.ToArray(), selected);
    }

    private static bool DrawNativeRate(AudioSettings audio, string label)
    {
        DactUi.BeginField(label);
        var rate = audio.NativeTtsRate;
        var rateText = rate > 0 ? $"+{rate}" : rate.ToString();
        var changed = DactUi.SliderInt("audio-native-rate", ref rate, -10, 10, rateText);
        if (changed) audio.NativeTtsRate = rate;
        DactUi.EndField();
        return changed;
    }

    private void DrawAudioTestAndStatusCard(AudioSettings audio, AudioRuntimeTelemetry? telemetry)
    {
        DactUi.BeginCard("audio-test", text.Get("试听与实时状态", "Test & live status"));

        if (string.IsNullOrEmpty(audioTestPhrase))
        {
            audioTestPhrase = text.Get("左半场安全，准备分散。", "Left safe, prepare to spread.");
        }

        DactUi.BeginField(text.Get("试听文本", "Sample phrase"));
        DactUi.Input("audio-test-text", ref audioTestPhrase, text.Get("输入要播报的测试文本", "Enter text to speak"), 200);
        DactUi.EndField();

        var speakLabel = text.Get("试听 TTS", "Test TTS");
        var soundLabel = text.Get("试听音效", "Test sound");
        var stopLabel = text.Get("停止全部", "Stop all");

        if (DactUi.Button(speakLabel + "##audio-test-tts", ButtonKind.Primary, disabled: AudioManager is null))
        {
            var ok = AudioManager?.Speak(audioTestPhrase, "ui-test") == true;
            audioActionFeedback = ok
                ? text.Get("已发送试听请求。", "Test utterance dispatched.")
                : text.Get("当前没有可用的语音后端可播报。", "No available TTS backend handled the request.");
        }

        DactUi.SameLineIfFits(DactUi.ButtonWidth(soundLabel));
        if (DactUi.Button(soundLabel + "##audio-test-sound", disabled: PlayAudioTestSound is null))
        {
            audioActionFeedback = PlayAudioTestSound?.Invoke() == true
                ? text.Get("已通过当前独立输出设备播放测试音效。", "Played test sound on the selected output device.")
                : text.Get("测试音效没有播放出来，请换一个输出设备再试。", "The test sound could not be played. Try another output device.");
        }

        DactUi.SameLineIfFits(DactUi.ButtonWidth(stopLabel, ButtonKind.Ghost));
        if (DactUi.Button(stopLabel + "##audio-stop-all", ButtonKind.Ghost, disabled: AudioManager is null))
        {
            AudioManager?.StopAll();
            audioActionFeedback = text.Get("已停止当前播放并清空队列。", "Stopped playback and cleared the queue.");
        }

        if (!string.IsNullOrWhiteSpace(audioActionFeedback))
        {
            DactUi.Hint(audioActionFeedback);
        }

        if (telemetry is not null)
        {
            DactUi.Divider();
            var lastEngine = string.IsNullOrWhiteSpace(telemetry.LastEngineUsed)
                ? text.Get("尚未播报", "None yet")
                : $"{telemetry.LastEngineUsed} ({telemetry.LastSource})";
            var foxStatusLabel = telemetry.FoxTtsAvailable
                ? text.Get("可用", "Ready")
                : text.Get("未就绪", "Unavailable");
            DactUi.Wrapped(
                text.Format(
                    $"当前生效引擎：{telemetry.EffectiveBackendName} · 外部 FoxTTS：{foxStatusLabel}\n" +
                    $"最近一次播报：{lastEngine} · 待播队列：{telemetry.PendingQueueCount}",
                    $"Effective engine: {telemetry.EffectiveBackendName} · External FoxTTS: {foxStatusLabel}\n" +
                    $"Last spoken: {lastEngine} · Queue: {telemetry.PendingQueueCount}"),
                DactTheme.Palette.Muted,
                DactFonts.Small);

            if (!string.IsNullOrWhiteSpace(telemetry.LastError))
            {
                DactUi.Wrapped(
                    text.Format($"最近错误：{telemetry.LastError}", $"Last error: {telemetry.LastError}"),
                    DactUi.DangerText,
                    DactFonts.Small);
            }
        }

        DactUi.EndCard();
    }

    private string FormatEdgeTtsPillLabel(EdgeTtsStatus status, bool degraded = false)
    {
        if (status.IsLegacyV1Protocol)
        {
            return text.Format(
                $"EdgeTTS.Dalamud {status.Version} 旧协议（已由内置 v2 接管）",
                $"EdgeTTS.Dalamud {status.Version} legacy v1 (using built-in v2)");
        }

        if (status.IsAvailable && degraded)
        {
            return text.Get("EdgeTTS.Dalamud 合成异常（已回退）", "EdgeTTS.Dalamud degraded (fell back)");
        }

        if (status.IsAvailable)
        {
            return string.IsNullOrWhiteSpace(status.Version)
                ? text.Get("EdgeTTS.Dalamud 已连接", "EdgeTTS.Dalamud connected")
                : text.Format($"EdgeTTS.Dalamud {status.Version} 已连接", $"EdgeTTS.Dalamud {status.Version} connected");
        }

        if (status.IsInstalled)
        {
            return text.Get("EdgeTTS.Dalamud 未启用", "EdgeTTS.Dalamud disabled");
        }

        return text.Get("未安装 EdgeTTS.Dalamud", "EdgeTTS.Dalamud not installed");
    }

    private void RefreshAudioCatalogs(bool includeOneCore)
    {
        audioCatalogLoaded = true;
        RefreshAudioDevices();
        RefreshNativeVoices(includeOneCore);
    }

    private void RefreshAudioDevices()
    {
        _ = Task.Run(() =>
        {
            var devices = AudioManager is not null
                ? AudioManager.GetOutputDevices()
                : AudioDeviceCatalog.GetActiveOutputDevices();
            cachedAudioDevices = devices;
        });
    }

    private void RefreshNativeVoices(bool includeOneCore)
    {
        if (audioVoicesLoading && cachedVoicesIncludedOneCore == includeOneCore)
        {
            return;
        }

        audioVoicesLoading = true;
        cachedVoicesIncludedOneCore = includeOneCore;
        var seq = Interlocked.Increment(ref voiceRefreshSequence);
        _ = Task.Run(async () =>
        {
            try
            {
                if (AudioManager is not null)
                {
                    var voices = await AudioManager.GetNativeVoicesAsync(includeOneCore).ConfigureAwait(false);
                    if (Volatile.Read(ref voiceRefreshSequence) == seq)
                    {
                        cachedNativeVoices = voices;
                    }
                }
            }
            catch
            {
                if (Volatile.Read(ref voiceRefreshSequence) == seq)
                {
                    cachedNativeVoices = [];
                }
            }
            finally
            {
                if (Volatile.Read(ref voiceRefreshSequence) == seq)
                {
                    audioVoicesLoading = false;
                }
            }
        });
    }
}
