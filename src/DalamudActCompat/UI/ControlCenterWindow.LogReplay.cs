using System.Numerics;
using Dalamud.Bindings.ImGui;
using DalamudActCompat.ActRuntime;
using DalamudActCompat.Core.Models;
using DalamudActCompat.Meter;
using DalamudActCompat.Parser;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

public sealed partial class ControlCenterWindow
{
    private static readonly double[] ReplaySpeeds = [0.5, 1.0, 2.0, 4.0, 8.0, 16.0];

    private ImportedLogSession? importedLogSession;
    private int importedSelectedIndex;
    private Encounter? importedMappedEncounter;
    private int importedMappedEncounterIndex = -1;
    private readonly CombatDrilldownView importedDrilldown = new();
    private Task? logImportTask;
    private CancellationTokenSource? logImportCts;
    private double logImportProgress;
    private string? logImportError;
    private string? logImportNotice;
    // Environment.TickCount64 deadline: notices are also posted from import and export tasks,
    // where ImGui.GetTime() must not be called.
    private long logImportNoticeUntil;

    private double replaySpeed = 1.0;
    private bool replayToOverlays = true;
    private bool replayToExternalHosts;
    // Set while the warning about Triggernometry acting for real waits for a confirmation.
    private bool replayExternalHostsPending;
    private bool replayUpdateMeter = true;
    private bool replayStopOnLiveCombat = true;
    private bool replayRebaseTimestamps = true;
    private float? pendingSeekFraction;
    private bool isDraggingSeekSlider;

    private string[] cachedLocalNetworkLogs = [];
    private double localNetworkLogsRefreshedAt;
    private int selectedLocalNetworkLogIndex = -1;

    internal LogReplayController? LogReplay { get; set; }

    internal Action<Action<string?>>? PickActLogFile { get; set; }

    internal Action<Encounter>? ImportEncounterToHistory { get; set; }

    internal Action<Encounter>? ShowEncounterInMeter { get; set; }

    internal Action<Encounter, GameChatChannel, EncounterExportPreset>? SendEncounterToChat { get; set; }

    private void DrawImportReplayTab(bool wide, float height)
    {
        var s = DactUi.S;
        var palette = DactTheme.Palette;

        DrawImportToolbar();
        var toolbarUsed = ImGui.GetItemRectSize().Y + ImGui.GetStyle().ItemSpacing.Y;
        var bodyHeight = Math.Max(260 * s, height - toolbarUsed);

        if (logImportTask is { IsCompleted: false })
        {
            DactUi.BeginCard("log-import-progress", null);
            DactUi.Text(text.Format($"正在解析 ACT 日志… {logImportProgress * 100:0}%", $"Parsing ACT log… {logImportProgress * 100:0}%"));
            ImGui.ProgressBar((float)Math.Clamp(logImportProgress, 0, 1), new Vector2(-1, 18 * s));
            if (DactUi.Button(text.Get("取消解析", "Cancel") + "##log-import-cancel", ButtonKind.Ghost))
            {
                logImportCts?.Cancel();
            }
            DactUi.EndCard();
            return;
        }

        if (!string.IsNullOrWhiteSpace(logImportError))
        {
            DactUi.Wrapped(text.Format($"日志导入失败：{logImportError}", $"Log import failed: {logImportError}"), DactUi.Danger, DactFonts.Small);
        }

        if (!string.IsNullOrWhiteSpace(logImportNotice) && Environment.TickCount64 < logImportNoticeUntil)
        {
            DactUi.Wrapped(logImportNotice, palette.Accent, DactFonts.Small);
        }

        if (importedLogSession is null)
        {
            DactUi.BeginCard("log-import-empty", null);
            DactUi.Wrapped(
                text.Get(
                    "导入任意原版 ACT 或 DACT 生成的 Network_*.log 文件，可离线还原全部场次的 DPS / rDPS / 技能与承伤 / 死亡回放，导出单场日志，或按倍速回放至 Cactbot 悬浮窗与 Triggernometry 触发器。",
                    "Import any FFXIV ACT or DACT Network_*.log file to reconstruct DPS/rDPS, skill breakdowns, and death recaps offline, trim single-pull logs, or replay fights at custom speed to Cactbot overlays and Triggernometry."),
                palette.Muted);
            DactUi.EndCard();
            return;
        }

        if (importedLogSession.Encounters.Count == 0)
        {
            DactUi.BeginCard("log-import-no-fights", null);
            DactUi.Wrapped(
                text.Format(
                    $"已读取 {importedLogSession.FileName}（共 {importedLogSession.TotalLines:N0} 行），但未在其中检测到有效战斗记录。",
                    $"Read {importedLogSession.FileName} ({importedLogSession.TotalLines:N0} lines), but no combat encounters were found."),
                palette.Muted);
            DactUi.EndCard();
            return;
        }

        if (importedSelectedIndex < 0 || importedSelectedIndex >= importedLogSession.Encounters.Count)
        {
            importedSelectedIndex = 0;
        }

        var selected = importedLogSession.Encounters[importedSelectedIndex];
        if (importedMappedEncounter is null || importedMappedEncounterIndex != importedSelectedIndex)
        {
            importedMappedEncounter = ActEncounterMapper.Map(selected.Snapshot);
            importedMappedEncounterIndex = importedSelectedIndex;
        }

        var listWidth = wide ? 248 * s : ImGui.GetContentRegionAvail().X;
        if (DactUi.BeginPanel("log-import-list", new Vector2(wide ? listWidth : -1, wide ? bodyHeight : 210 * s), 8, 2))
        {
            var summary = text.Format(
                $"{importedLogSession.FileName} · {importedLogSession.Encounters.Count} 场",
                $"{importedLogSession.FileName} · {importedLogSession.Encounters.Count} fights");
            DactUi.Wrapped(summary, DactUi.HintColor, DactFonts.Small);
            DactUi.Space(4);
            for (var index = 0; index < importedLogSession.Encounters.Count; index++)
            {
                var item = importedLogSession.Encounters[index];
                if (DrawImportedEncounterItem(item, index == importedSelectedIndex))
                {
                    importedSelectedIndex = index;
                    importedMappedEncounter = ActEncounterMapper.Map(item.Snapshot);
                    importedMappedEncounterIndex = index;
                }
            }
        }
        DactUi.EndPanel();

        if (wide) ImGui.SameLine(0, 14 * s);

        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
        ImGui.BeginChild("log-import-detail", new Vector2(-1, bodyHeight), false);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 12) * s);

        DrawReplayTransportCard(importedLogSession, selected);
        DrawImportedEncounterDetailCard(importedLogSession, selected, importedMappedEncounter);

        ImGui.PopStyleVar();
        ImGui.EndChild();
        ImGui.PopStyleColor();
        ImGui.PopStyleVar();
    }

    private void DrawImportToolbar()
    {
        var s = DactUi.S;
        RefreshLocalNetworkLogs();
        ImGui.BeginGroup();
        var pickLabel = text.Get("导入 ACT 日志 (.log)", "Import ACT log (.log)");
        var busy = logImportTask is { IsCompleted: false };
        if (DactUi.Button(pickLabel + "##log-import-pick", ButtonKind.Primary, "folder", disabled: busy || PickActLogFile is null) &&
            PickActLogFile is not null)
        {
            PickActLogFile(path =>
            {
                if (!string.IsNullOrWhiteSpace(path))
                {
                    StartLogImport(path);
                }
            });
        }

        if (cachedLocalNetworkLogs.Length > 0)
        {
            ImGui.SameLine(0, 8 * s);
            var preview = selectedLocalNetworkLogIndex >= 0 && selectedLocalNetworkLogIndex < cachedLocalNetworkLogs.Length
                ? Path.GetFileName(cachedLocalNetworkLogs[selectedLocalNetworkLogIndex])
                : text.Get("快捷选择本机 Network_*.log…", "Quick-load local Network_*.log…");
            var comboWidth = Math.Min(320 * s, Math.Max(180 * s, ImGui.GetContentRegionAvail().X - 10 * s));
            ImGui.SetNextItemWidth(comboWidth);
            if (ImGui.BeginCombo("##quick-local-logs", preview))
            {
                for (var index = 0; index < cachedLocalNetworkLogs.Length; index++)
                {
                    var filePath = cachedLocalNetworkLogs[index];
                    var name = Path.GetFileName(filePath);
                    var selected = index == selectedLocalNetworkLogIndex;
                    if (ImGui.Selectable($"{name}##local-log-{index}", selected))
                    {
                        selectedLocalNetworkLogIndex = index;
                        StartLogImport(filePath);
                    }
                }
                ImGui.EndCombo();
            }
        }
        ImGui.EndGroup();
    }

    private void RefreshLocalNetworkLogs()
    {
        var now = ImGui.GetTime();
        if (now - localNetworkLogsRefreshedAt < 3.0)
        {
            return;
        }

        localNetworkLogsRefreshedAt = now;
        var dir = ActiveCombatLogDirectory?.Invoke();
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            cachedLocalNetworkLogs = [];
            return;
        }

        try
        {
            cachedLocalNetworkLogs = Directory.EnumerateFiles(dir, "Network_*.log", SearchOption.TopDirectoryOnly)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .Take(15)
                .ToArray();
        }
        catch
        {
            cachedLocalNetworkLogs = [];
        }
    }

    internal void StartLogImport(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        logImportCts?.Cancel();
        logImportCts?.Dispose();
        logImportCts = new CancellationTokenSource();
        var token = logImportCts.Token;
        logImportError = null;
        logImportProgress = 0;
        var progress = new Progress<double>(value => logImportProgress = value);
        var resolveStatus = StatusName;

        logImportTask = Task.Run(async () =>
        {
            try
            {
                var session = await NetworkLogImporter.ImportFileAsync(filePath, resolveStatus, progress, token).ConfigureAwait(false);
                importedLogSession = session;
                importedSelectedIndex = 0;
                importedMappedEncounter = null;
                importedMappedEncounterIndex = -1;
                ShowImportNotice(text.Format(
                    $"已导入 {session.FileName}：解析出 {session.Encounters.Count} 场战斗。",
                    $"Imported {session.FileName}: {session.Encounters.Count} encounter(s) parsed."));
            }
            catch (OperationCanceledException)
            {
                logImportError = text.Get("已取消导入。", "Import cancelled.");
            }
            catch (Exception ex)
            {
                logImportError = ex.Message;
            }
        }, CancellationToken.None);
    }

    private bool DrawImportedEncounterItem(ImportedLogEncounter item, bool selected)
    {
        var s = DactUi.S;
        var snap = item.Snapshot;
        ImGui.PushID($"imp-{item.Index}");
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var height = (8 + 22 + 3 + 16 + 8) * s;
        var clicked = ImGui.InvisibleButton("imported-fight", new Vector2(width, height));
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        var fill = DactMotion.Color(ImGuiP.GetItemID(), DactTheme.Palette.Hover with { W = selected ? 1 : hovered ? .5f : 0 }, DactMotion.Fast);
        if (fill.W > 0) draw.AddRectFilled(start, start + new Vector2(width, height), DactUi.U32(fill), 8 * s);
        if (selected)
            draw.AddRect(start, start + new Vector2(width, height), DactUi.U32(DactTheme.Palette.Accent with { W = .55f }), 8 * s, ImDrawFlags.None, Math.Max(1, s));

        string? pillLabel = item.Outcome switch
        {
            ImportedLogOutcome.Cleared => text.Get("通关", "Cleared"),
            ImportedLogOutcome.Wipe => text.Get("团灭", "Wipe"),
            _ => null,
        };
        var pillTone = item.Outcome == ImportedLogOutcome.Cleared ? PillTone.Ok : PillTone.Error;
        var pillWidth = pillLabel is null ? 0 : DactUi.PillWidth(pillLabel, false);
        var right = start.X + width - 10 * s;
        if (pillLabel is not null)
        {
            DactUi.DrawPill(draw, new Vector2(right - pillWidth, start.Y + 8 * s), pillLabel, pillTone, false);
        }

        var enemyOrZone = string.Equals(snap.EnemyName, snap.ZoneName, StringComparison.OrdinalIgnoreCase)
            ? LocalizeZone?.Invoke(snap.TerritoryId, snap.EnemyName) ?? snap.EnemyName
            : snap.EnemyName;
        var titleText = $"#{item.Index} · {enemyOrZone}";
        var fittedTitle = DactUi.Fit(titleText, right - (start.X + 10 * s) - (pillWidth > 0 ? pillWidth + 6 * s : 0));
        DactUi.DrawText(draw, new Vector2(start.X + 10 * s, start.Y + 8 * s), 22 * s, fittedTitle, selected ? DactTheme.Palette.Text : DactTheme.Palette.Muted);

        var duration = snap.CombatDuration ?? TimeSpan.Zero;
        var totalDamage = snap.Combatants.Sum(static c => c.TotalDamage);
        var deaths = snap.Combatants.Sum(static c => c.Deaths);
        var dps = totalDamage / Math.Max(1.0, duration.TotalSeconds);
        var detail = $"{snap.StartTime.LocalDateTime:HH:mm:ss} · {FormatFightDuration(duration)} · {FormatCompact(dps)} DPS" +
                     (deaths > 0 ? $" · {text.Format($"死亡 {deaths}", $"KO {deaths}")}" : string.Empty);
        DactUi.DrawText(draw, new Vector2(start.X + 10 * s, start.Y + 33 * s), 16 * s, DactUi.Fit(detail, width - 20 * s), DactTheme.Palette.Muted, DactFonts.Small);
        if (hovered) DactUi.Tooltip($"{titleText}\n{detail}\n{text.Format($"共 {item.LineCount:N0} 行日志", $"{item.LineCount:N0} log lines")}");
        ImGui.PopID();
        return clicked;
    }

    private void DrawReplayTransportCard(ImportedLogSession session, ImportedLogEncounter selected)
    {
        var s = DactUi.S;
        var replay = LogReplay;
        var status = replay?.Status ?? LogReplayStatus.Empty;
        var playing = status.State == LogReplayState.Playing;
        var paused = status.State == LogReplayState.Paused;
        var running = playing || paused;

        DactUi.BeginCard("log-replay-transport", null);
        var statusLabel = status.State switch
        {
            LogReplayState.Playing => text.Format($"回放中 · {status.Speed:0.##}x", $"Playing · {status.Speed:0.##}x"),
            LogReplayState.Paused => text.Get("已暂停", "Paused"),
            LogReplayState.Completed => text.Get("回放完成", "Completed"),
            LogReplayState.Stopped => text.Get("已停止", "Stopped"),
            LogReplayState.Error => text.Get("回放出错", "Error"),
            _ => text.Get("就绪", "Ready"),
        };
        var statusTone = status.State switch
        {
            LogReplayState.Playing => PillTone.Ok,
            LogReplayState.Paused => PillTone.Warn,
            LogReplayState.Error => PillTone.Error,
            _ => PillTone.Off,
        };
        DactUi.CardTitleRow(
            text.Get("离线回放控制台", "Offline replay controls"),
            null,
            DactUi.PillWidth(statusLabel, false),
            () => DactUi.Pill(statusLabel, statusTone, false));
        DactUi.Hint(text.Get(
            "回放不会写入当前实时日志，也不会进入实时解析和 FFLogs；回放期间悬浮窗和扩展发出的标点、目标标记、喊话和邮差按键会被拦下。",
            "Replay never writes to the live log or reaches the live parser and FFLogs. While it runs, waymarks, target markers, chat and PostNamazu key presses from overlays and extensions are blocked."));

        // Primary transport buttons
        if (!playing)
        {
            var playLabel = paused ? text.Get("继续回放", "Resume") : text.Get("开始回放本场", "Play this fight");
            if (DactUi.Button(playLabel + "##replay-play", ButtonKind.Primary, "play", disabled: replay is null))
            {
                if (paused)
                {
                    replay!.Resume();
                }
                else
                {
                    var options = new LogReplayOptions(
                        Speed: replaySpeed,
                        DispatchToOverlays: replayToOverlays,
                        DispatchToExternalHosts: replayToExternalHosts,
                        UpdateLiveMeter: replayUpdateMeter,
                        RebaseTimestamps: replayRebaseTimestamps,
                        StopOnLiveCombat: replayStopOnLiveCombat || replayToExternalHosts);
                    replay!.Start(session.FilePath, selected, options);
                }
            }
        }
        else
        {
            if (DactUi.Button(text.Get("暂停", "Pause") + "##replay-pause", ButtonKind.Primary))
            {
                replay!.Pause();
            }
        }

        ImGui.SameLine(0, 8 * s);
        if (DactUi.Button(text.Get("停止", "Stop") + "##replay-stop", ButtonKind.Secondary, disabled: !running))
        {
            replay?.Stop(clearMeterPreview: true);
        }

        // Speed presets
        ImGui.SameLine(0, 12 * s);
        foreach (var speed in ReplaySpeeds)
        {
            var active = Math.Abs(replaySpeed - speed) < 0.01;
            var label = $"{speed:0.#}x";
            var btnWidth = DactUi.ButtonWidth(label);
            DactUi.SameLineIfFits(btnWidth, 4);
            if (DactUi.Button($"{label}##replay-spd-{speed}", active ? ButtonKind.Primary : ButtonKind.Ghost))
            {
                replaySpeed = speed;
                replay?.SetSpeed(speed);
            }
        }

        // Progress / Seek bar
        var sliderVal = isDraggingSeekSlider && pendingSeekFraction.HasValue
            ? pendingSeekFraction.Value
            : (float)status.ProgressFraction;
        var elapsedText = FormatFightDuration(status.Elapsed);
        var totalText = FormatFightDuration(status.TotalDuration > TimeSpan.Zero ? status.TotalDuration : selected.Snapshot.CombatDuration ?? TimeSpan.Zero);
        var progressOverlay = $"{elapsedText} / {totalText}  ({status.CurrentLineIndex:N0} / {Math.Max(status.TotalLines, selected.LineCount):N0})";
        ImGui.SetNextItemWidth(-1);
        if (ImGui.SliderFloat("##replay-seek", ref sliderVal, 0f, 1f, progressOverlay))
        {
            pendingSeekFraction = sliderVal;
            isDraggingSeekSlider = true;
        }
        if (ImGui.IsItemDeactivatedAfterEdit() && pendingSeekFraction is { } targetFraction && replay is not null)
        {
            isDraggingSeekSlider = false;
            pendingSeekFraction = null;
            if (running)
            {
                replay.SeekToFraction(targetFraction);
            }
            else
            {
                var startOffset = (int)Math.Round(targetFraction * Math.Max(0, selected.LineCount - 1));
                var options = new LogReplayOptions(
                    Speed: replaySpeed,
                    DispatchToOverlays: replayToOverlays,
                    DispatchToExternalHosts: replayToExternalHosts,
                    UpdateLiveMeter: replayUpdateMeter,
                    RebaseTimestamps: replayRebaseTimestamps,
                    StopOnLiveCombat: replayStopOnLiveCombat || replayToExternalHosts);
                replay.Start(session.FilePath, selected, options, startOffset);
            }
        }
        else if (!ImGui.IsItemActive())
        {
            isDraggingSeekSlider = false;
            pendingSeekFraction = null;
        }

        // Target dispatch options
        DactUi.InlineToggle(text.Get("推送到 Cactbot / 悬浮窗", "Dispatch to Cactbot / Overlays"), ref replayToOverlays);
        ImGui.SameLine(0, 14 * s);
        DactUi.InlineToggle(text.Get("同步动画更新统计窗", "Animate Combat Meter"), ref replayUpdateMeter);
        // Triggers react to replayed lines for real. The broker blocks what others would see,
        // but Triggernometry's own key, mouse, window-message and launch actions run inside the
        // Host, so turning this on needs an explicit confirmation, and a live pull always stops
        // the replay while it is on.
        var wantsExternalHosts = replayToExternalHosts || replayExternalHostsPending;
        if (DactUi.InlineToggle(text.Get("触发 Triggernometry 等外部扩展", "Trigger Triggernometry / external Hosts"), ref wantsExternalHosts))
        {
            if (wantsExternalHosts)
            {
                replayExternalHostsPending = true;
            }
            else
            {
                replayToExternalHosts = false;
                replayExternalHostsPending = false;
            }
        }
        ImGui.SameLine(0, 14 * s);
        var stopOnLiveCombat = replayStopOnLiveCombat || replayToExternalHosts;
        if (DactUi.InlineToggle(text.Get("进真实战斗时自动停止", "Stop on live combat"), ref stopOnLiveCombat) && !replayToExternalHosts)
        {
            replayStopOnLiveCombat = stopOnLiveCombat;
        }

        if (replayExternalHostsPending)
        {
            DactUi.Wrapped(text.Get(
                "触发器会对回放的每一行真的做出反应：语音、画图照常；邮差的标点、标记、喊话、按键会被拦下；但 Triggernometry 自带的「按键」「鼠标」「窗口消息」「启动程序」动作仍会真的执行。开启后，进真实战斗时一定会停止回放。",
                "Triggers really react to every replayed line: speech and drawings run; PostNamazu waymarks, markers, chat and key presses are blocked; but Triggernometry's own key, mouse, window-message and launch-program actions still run for real. While this is on, a live pull always stops the replay."),
                DactUi.Danger, DactFonts.Small);
            DactUi.Wrapped(text.Get(
                "你自己安装的插件和银山雀儿收不到回放，免得把旧记录当成新数据传出去。",
                "Plugins you installed yourself and SilverDasher do not receive the replay, so old fights are never uploaded as new data."),
                DactUi.HintColor, DactFonts.Small);
            if (DactUi.Button(text.Get("确认开启", "Turn on") + "##replay-hosts-confirm", ButtonKind.Primary))
            {
                replayToExternalHosts = true;
                replayExternalHostsPending = false;
            }
            ImGui.SameLine(0, 8 * s);
            if (DactUi.Button(text.Get("取消", "Cancel") + "##replay-hosts-cancel", ButtonKind.Ghost))
            {
                replayExternalHostsPending = false;
            }
        }

        if (!string.IsNullOrWhiteSpace(status.ErrorMessage))
        {
            DactUi.Wrapped(status.ErrorMessage, DactUi.Danger, DactFonts.Small);
        }
        else if (!string.IsNullOrWhiteSpace(status.LastLinePreview))
        {
            DactUi.Wrapped(status.LastLinePreview, DactUi.HintColor, DactFonts.Small);
        }

        DactUi.EndCard();
    }

    private void DrawImportedEncounterDetailCard(
        ImportedLogSession session,
        ImportedLogEncounter selected,
        Encounter mapped)
    {
        var s = DactUi.S;
        var palette = DactTheme.Palette;
        var zone = LocalizeZone?.Invoke(mapped.TerritoryId, mapped.ZoneName) ?? mapped.ZoneName;

        // Action strip for this imported encounter
        if (DactUi.Button(text.Get("导入到战斗记录", "Import to History") + "##imp-save-hist", ButtonKind.Primary, "download", disabled: ImportEncounterToHistory is null))
        {
            ImportEncounterToHistory?.Invoke(mapped);
            ShowImportNotice(text.Get("已导入到近期战斗记录。", "Imported into Recent Encounters."));
        }

        var showMeterLabel = text.Get("在统计窗显示", "Show in Meter");
        DactUi.SameLineIfFits(DactUi.ButtonWidth(showMeterLabel, ButtonKind.Secondary, "meter"), 8);
        if (DactUi.Button(showMeterLabel + "##imp-show-meter", ButtonKind.Secondary, "meter", disabled: ShowEncounterInMeter is null))
        {
            ShowEncounterInMeter?.Invoke(mapped);
            ShowImportNotice(text.Get("已在战斗统计窗口显示本场数据。", "Displayed encounter in Combat Meter."));
        }

        var trimLabel = text.Get("导出单场 .log", "Export single .log");
        DactUi.SameLineIfFits(DactUi.ButtonWidth(trimLabel, ButtonKind.Secondary, "folder"), 8);
        if (DactUi.Button(trimLabel + "##imp-export-log", ButtonKind.Secondary, "folder"))
        {
            ExportSingleEncounterLog(session, selected, mapped);
        }

        var exportTextLabel = text.Get("导出战绩", "Export summary");
        DactUi.SameLineIfFits(DactUi.ButtonWidth(exportTextLabel, ButtonKind.Secondary, "copy"), 8);
        if (DactUi.Button(exportTextLabel + "##imp-export-text", ButtonKind.Secondary, "copy"))
        {
            ImGui.OpenPopup("imported-export-popup");
        }
        MeterQuickActions.DrawExportPopup(
            "imported-export-popup",
            mapped,
            configuration.Meter,
            text,
            LocalizeZone,
            SendEncounterToChat,
            ShowImportNotice);

        var players = mapped.Combatants.Count(static c => !MeterService.IsLimitBreak(c));
        var seconds = Math.Max(1.0, mapped.EffectiveDuration.TotalSeconds);
        DactUi.StatTiles(
            new DactUi.StatTileData("users", text.Get("队伍人数", "Party"), players.ToString(), palette.Text, zone),
            new DactUi.StatTileData("meter", text.Get("总伤害", "Damage"), FormatCompact(mapped.TotalDamage), palette.Text,
                text.Format($"队伍 DPS {FormatCompact(mapped.TotalDamage / seconds)}", $"Party DPS {FormatCompact(mapped.TotalDamage / seconds)}")),
            new DactUi.StatTileData("shield", text.Get("死亡", "Deaths"), mapped.TotalDeaths.ToString(),
                mapped.TotalDeaths > 0 ? palette.Gold : palette.Text,
                FormatFightDuration(mapped.EffectiveDuration)));

        DrawPartyPerformance(mapped);
        importedDrilldown.Draw(mapped, configuration.Meter, text, "imported-log-detail");
    }

    private void ExportSingleEncounterLog(ImportedLogSession session, ImportedLogEncounter selected, Encounter mapped)
    {
        var baseDir = ActiveCombatLogDirectory?.Invoke();
        if (string.IsNullOrWhiteSpace(baseDir))
        {
            baseDir = Paths?.EncounterLogDirectory ?? Path.GetDirectoryName(session.FilePath) ?? Environment.CurrentDirectory;
        }

        var safeTitle = new string(
            FightTitle(mapped).Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch).ToArray())
            .Trim();
        if (string.IsNullOrWhiteSpace(safeTitle))
        {
            safeTitle = "Encounter";
        }
        if (safeTitle.Length > 36)
        {
            safeTitle = safeTitle[..36];
        }

        // Not in the combat-log folder itself: FFLogs live logging follows the newest *.log
        // there and per-pull upload scans it, so an export written mid-raid would pull the
        // live logger onto an old fight. Both only look at the top level of the folder.
        var exportDir = Path.Combine(baseDir, "Exported");
        var destFile = Path.Combine(
            exportDir,
            $"Trimmed_{mapped.StartTime.LocalDateTime:yyyyMMdd-HHmmss}_Pull{selected.Index}_{safeTitle}.log");

        _ = Task.Run(async () =>
        {
            try
            {
                Directory.CreateDirectory(exportDir);
                await NetworkLogImporter.ExportEncounterLogAsync(session.FilePath, selected, destFile).ConfigureAwait(false);
                ShowImportNotice(text.Format(
                    $"已导出单场日志：Exported\\{Path.GetFileName(destFile)}",
                    $"Exported single-pull log: Exported\\{Path.GetFileName(destFile)}"));
            }
            catch (Exception ex)
            {
                logImportError = ex.Message;
            }
        });
    }

    // Plugin unload: an import still reading a large log must not keep running in the
    // background after this load context is gone.
    public void CancelLogImport() => logImportCts?.Cancel();

    private void ShowImportNotice(string message)
    {
        logImportNotice = message;
        logImportNoticeUntil = Environment.TickCount64 + 4000;
    }
}
