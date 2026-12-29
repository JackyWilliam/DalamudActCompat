# 第三方 ACT 扩展兼容说明

2026-10-10 新增 [ACTLogsUploader 与绝神兵工具手动兼容](manual-act-plugins.md)：两者由第三个通用 Host 加载，不随包分发。修复通用 Host 的 TTS 来源校验、仅订阅后置事件时的日志丢失，以及上传目录和 .NET 运行时依赖兼容；开发分支尚未发布。

2026-09-14 新增 [Simulant 手动导入兼容适配](simulant-compatibility.md)：DACT 仅适配用户自行提供的原版 DLL；未安装时隐藏，不提供下载或随包分发。共享 Host 离线联调与本机国服 7.56 的 64 组静态签名检查通过，实际游戏模拟待验收。

核对日期：2026-09-17；0.4.4.0 已完成 7.56 热修离线回归，实际游戏语音、字幕仍需更新后验收，正式发布状态以 GitHub Release 为准。

7.56 热修的国服、国际服和韩服操作码已按上游分别核对。解析链已更新到
IINACT 2.10.3.8、OverlayPlugin Core 0.19.108、Machina 7.56h 事件表、
Unscrambler.XIV 7.56.1 和 FFXIV_ACT_Plugin 3.0.3.1。
国服 `2026.09.15.0000.0000` 使用 Unscrambler 7.56.1 的完整操作码定义，并从正在运行的
国服客户端动态定位地区专用密钥表，不复用国际服固定内存地址。未来游戏版本未被正式支持时，
插件会明确提示兜底解析不保证 FF Logs 排名有效，不再静默生成看似安全的上传日志。

Triggernometry 中文维护版 2.4.3.0、ACT.FoxTTS 3.3.1.189、PostNamazu
1.3.6.6 和 Cafe.Matcha 26.9.26.1753（DACT5）随本插件发布。SilverDasher（银山雀儿）不再随本插件发布，
只兼容用户自行导入的完整 ZIP；旧版本已经装好的副本、设置和启用状态保留。
首次安装，以及随包或在线 DLL 的版本/哈希实际变化后，
游戏内会弹出告知窗口，展示 DLL 作者、当前维护者、版本、许可证、项目网址、
源码网址、DLL 实际下载网址和 SHA-256；窗口不会自动打开网页，未确认时不会加载
这些 DLL。Triggernometry 2.2 的区域事件接口已接入 Host，保留旧版方法接口；抹茶
和银山雀儿在加载时使用 7.56h 的国服/国际服映射；2026-09-21 已按抹茶上游
`3e4ecb4` 补齐 FateInfo `0x0154` 与抹茶 WorldVisitQueue `0x01E8`。
抹茶 DACT4 包同步该提交的动态事件、FATE、副本和世界数据，兼容 DLL 保持不变；现在的 DACT5 包
沿用这些数据，兼容 DLL 换成按上游提交 `d4fffc6` 构建的版本。
完整包按 ZIP 哈希识别数据更新，旧版缺少包哈希的安装需要重新确认安装一次；
更新时保留用户禁用状态。Cactbot 官方包自 1.0.0.8 起为 0.37.6（含上游的 7.56 / 7.58 数据），
旧安装在更新 DACT 后自动升级，`cactbot/user/` 下的文件保留。上述信息仅说明组件来源，不代表原作者或维护者与本项目存在合作、
认可或联系。单纯升级 DalamudActCompat 不再重复告知；权限确认也只在尚无明确决定的
能力出现时显示。插件每次启动还会检查公开上游：Triggernometry 使用公开提供的
DLL/汉化文件地址，FoxTTS 使用 GitHub 最新 Release；发现文件版本
或哈希变化后先停止旧扩展的后续加载并再次弹窗，确认后才安装下载缓存中的版本。
PostNamazu 自 1.0.0.10 起随包的是本项目从上游 master（提交 `521007c`）按上游 CI 步骤自行构建的
DLL，不是官方发布包：仿生石 v0.1.0.0 需要的调用调度器在上游 master 里，但还没有进入正式发布。它保持源码
声明的版本号 1.3.6.6，不参与在线更新（官方 1.3.6.6 版本号相同，会把没有调度器的包换回来）；上游发布更新的
正式版后换回官方包。构建方法见 `tools/build-postnamazu-snapshot.ps1`。
单个来源离线或检查失败时保留经过锁定校验的随包版本，不影响主体启动。

| 组件 | 当前维护来源 | 发布物/安装模型 | 当前兼容范围 |
| --- | --- | --- | --- |
| Cactbot | [OverlayPlugin/cactbot](https://github.com/OverlayPlugin/cactbot) | 官方 Release ZIP；OverlayPlugin addon，包含 DLL、UI、资源与时间轴 | 可独立安装完整资源；内置 Cactbot 事件源；HTML Overlay 编辑模式禁用 WebView2 输入，由宿主检测全局鼠标并让唯一目标窗口取得 Windows 鼠标捕获，同时只在可见编辑窗口下方启用完全透明的 Dalamud 鼠标输入层，阻止游戏重置光标且不切换外部窗口焦点；锁定后移除输入层并恢复网页交互，等待游戏内联动验收 |
| CactbotSelf / MoreLogLine | [tssailzz8/cacbotSelf](https://github.com/tssailzz8/cacbotSelf) | `CactbotSelf.dll` 或作者 ZIP；ACT + OverlayPlugin 扩展 | 可安装和加载；额外日志/摄像机/标点能力需游戏内逐项实测 |
| PostNamazu | [Natsukage/PostNamazu](https://github.com/Natsukage/PostNamazu) | `PostNamazu.dll` 或作者 ZIP；普通 ACT 插件，同时联动 FFXIV_ACT_Plugin、OverlayPlugin、Triggernometry | 在原共享 Host 中运行；程序集、`InitPlugin`、ACT/FFXIV facade、日志、Clipboard 和语义命令 Broker 分阶段显示状态。“复制日志”只在 UI 线程快照，拼接和 Clipboard 重试转到有界 STA 队列。任意地址读写/`calli` 已禁止；游戏命令默认拒绝，等待游戏内逐动作验收 |
| ACT.FoxTTS | [Noisyfox/ACT.FoxTTS](https://github.com/Noisyfox/ACT.FoxTTS) | 当前官方 Release 为 7z，解压后选择 `ACT.FoxTTS.dll`；普通 ACT 插件 | 在原共享 Host 中运行并可加载；音频设备和所选网络语音后端等待游戏内实测 |
| Triggernometry 中文维护版 | [MnFeN/Triggernometry](https://github.com/MnFeN/Triggernometry) | `Triggernometry.dll` + `*.triglations.xml`；普通 ACT 插件 | 在原共享 Host 中运行；离线真实 DLL 已验证配置读取、标准日志、网络等价事件、区域限制、战斗开始/结束、正则、游戏侧 TTS 授权和 Host 内输出调度闭环。管理员状态保持真实，普通权限能力改为说明；网络、外部程序和高风险脚本默认拒绝；实际音频设备输出仍待游戏内手测 |
| SilverDasher | FFCafe / The Players | 不随本插件发布；用户从作者的 QQ 群 582145824 取得完整 `0.7.0.1` ZIP 后自行导入 | 确认权限后在原共享 Host 中最后加载；其他版本在导入时会被拒绝并说明原因。通知、日志、TTS、订阅和受控内存兼容桥已接入 |
| Cafe.Matcha | [thewakingsands/matcha](https://github.com/thewakingsands/matcha) | 精确源码提交 `d4fffc6` 加公开 DACT 兼容补丁；完整包与入口 DLL 双哈希固定 | 默认启用；严格在共享 Host 插件之后启动，单独运行于第二个 Host，拥有独立 IPC、收发包有界队列、权限快照、停止和重启入口 |
| Triggernometry 原版 | [paissaheavyindustries/Triggernometry](https://github.com/paissaheavyindustries/Triggernometry) | Release ZIP；普通 ACT 插件 | 仅保留兼容基线，不作为中文用户首选来源 |

`quisquous/cactbot` 是旧上游，不再作为安装器的当前来源。CactbotSelf 也不是
Cactbot 本体，两者在设置页和安装目录中保持独立。

传统 ACT 插件由 `DalamudActCompat.Host.exe` 加载，不再由 FFXIV/Dalamud 进程直接
加载。FoxTTS、PostNamazu、Triggernometry 和 SilverDasher 保持在原共享 Host；
Cafe.Matcha 独占第二个 Host。抹茶崩溃不会终止共享 Host 或游戏内核心。Host 崩溃、
断管和阻塞读线程已有自动检测/终止测试；这提供进程级故障隔离，但 Host 仍是普通
用户权限的完整信任进程，不能视为 OS 沙箱。

“DLL 成功加载”只代表基础 ABI 通过，不代表插件所有功能已经兼容。完整联动依赖
ACT 的日志、战斗生命周期、插件列表、TTS/声音、WinForms 兼容对象，以及
OverlayPlugin 的事件源、WebSocket 和基于 WebView2 的 Cactbot HTML Overlay 窗口。
