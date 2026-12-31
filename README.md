# Dalamud ACT Compat

[简体中文](README.md) | [English](README_EN.md)

[官方网站](https://dact.localhost2019.com/) · [最新版本](https://github.com/JackyWilliam/DalamudActCompat/releases/latest) · [第三方扩展兼容说明](docs/third-party-compatibility.md) · [问题反馈](https://github.com/JackyWilliam/DalamudActCompat/issues) · [爱发电支持](https://ifdian.net/a/raynor)

**在 FFXIV 的 Dalamud 中直接使用战斗统计、Cactbot 悬浮窗和常见 ACT 扩展，不需要另外启动 ACT。**

Dalamud ACT Compat（简称 DACT）把 `FFXIV_ACT_Plugin`、`OverlayPlugin` 和游戏内界面整合进一个 Dalamud 插件。Triggernometry、鲶鱼精、FoxTTS 等传统 ACT 扩展运行在独立 Host 进程中；某个扩展卡死时，可以只重启对应 Host，不必立刻重启游戏。

> **DACT 是免费项目。** 插件和一次性激活码均不收费，请勿购买或转售；如果有人借 DACT 或激活码收费，请通过 [Issues](https://github.com/JackyWilliam/DalamudActCompat/issues)、QQ 群或 Discord 联系维护者。

目前主要在 **Windows、XIVLauncherCN、Dalamud API 15** 环境中发布和验证。它不是 Square Enix、Dalamud、ACT、FFLogs 或所捆绑第三方扩展的官方项目。

## 你可以用它做什么

| 功能 | 实际用途 |
| --- | --- |
| 1.0 控制中心 | 顶栏全局搜索（Ctrl+Shift+K）、云同步状态、反馈与帮助；左侧导航直达主页、战斗统计、战斗记录、悬浮窗、扩展、好友、AI 助手、账号与云同步、设置 |
| 皮肤 | 默认的深海原色、艾欧泽亚（赞助 3 级）、通关对应绝境战解锁的绝本铭牌皮肤、启用任意杏仁系插件解锁的「千禧粉梦」，以及等你在客户端里发现的隐藏配色；每款都有自己的控件与浮层样式，可先预览再应用 |
| 游戏内战斗统计 | 查看 4/8/24 人 DPS、rDPS、HPS、总伤害、最高伤害、命中率、死亡和本地 FFLogs 区间估算 |
| 统计样式 | 经典榜、横版和职能分栏三选一；8 人经典表格可自定义，24 人使用固定的职业/名字 + DPS/HPS 紧凑条 |
| 战斗记录 | 按每次进本和每一把战斗保存记录，回看队伍数据与原始日志；「开荒进度」记录高难副本每次打到哪里和最常见的团灭点 |
| Cactbot / HTML 悬浮窗 | 安装 Cactbot 资源，在游戏内创建、缩放、锁定和穿透悬浮窗 |
| 常见 ACT 扩展 | 使用 Triggernometry、PostNamazu、ACT.FoxTTS 和 Cafe.Matcha；也兼容自行导入的 SilverDasher（银山雀儿，不随本插件提供） |
| 自行导入扩展 | 对 DLL/ZIP 做静态预检，确认权限后在通用 Host 中加载兼容的 ACT 插件 |
| 账号与云同步 | 使用激活码注册、可选自动登录、生成最多 3 个好友邀请码，并端到端加密备份配置；每个账号最多同时登录 5 台电脑 |
| 好友与聊天 | 好友页与可单独打开的聊天窗口：在线状态、收发消息及离线来信；支持未读提醒、来信气泡、快捷回复和四种提示音 |
| AI 助手 | 诊断问题、复盘战斗、回答使用问题；默认关闭，使用你自己的 API Key，Key 只存在本机 |
| 反馈 | 顶栏反馈按钮提交问题或建议，可附截图、诊断日志与 AI 对话，回复出现在好友「官方通知」 |
| RPets 共用登录 | 与独立安装的 RPets 同步登录、切换账号和退出状态 |
| 故障隔离与诊断 | 分开查看解析器、共享 Host、抹茶 Host 和通用 Host，按组件停止或重启 |

它不承诺兼容所有 ACT 插件。依赖旧版 .NET Framework、注入、任意内存读写、特殊 ACT 界面或未实现接口的扩展，可能无法运行。

## 安装

### 1. 添加自定义插件仓库

在游戏内输入 `/xlsettings`，打开 **实验性功能（Experimental）→ 自定义插件仓库**，添加下面的地址并保存：

```text
https://raw.githubusercontent.com/JackyWilliam/DalamudActCompatRepo/main/pluginmaster.json
```

### 2. 安装插件

输入 `/xlplugins`，搜索 **DACT**，点击安装。

**装了错误编号 4.4.0.0，无法更新到 0.4.4.0？** 同一仓库内安装独立卫月插件 **[DACT 修复工具](tools/DACT.Repair/README.md)**，停用主插件后点击修复，再重启一次游戏并启用 DACT；保留配置，无需手动卸载重装。

Dalamud 先安装约 31 MiB 的核心包，插件再按缺失项获取 Host、Cactbot 和随包扩展资源；已验证的同版本缓存不会重复下载，下载中断可续传。Cactbot 和随包扩展更新失败时会保留上一份已验证资源；Host 必须与插件同版本，下载失败时会提示并可重试，不会改用旧版本。不要手动解压分包到插件目录。

### 3. 获取一次性激活码

注册 DACT 账号需要一次性激活码，可以自助领取：加入 [Discord 服务器](https://discord.gg/mZHFwXe7Gk)，在右侧成员列表的 Bot 分组找到 DACT 并私聊，输入 `/dact-code` 领取（也可以输入 `/dact` 后点「获取激活码」）。领码要求 Discord 账号注册满 30 天，每个 Discord 只能用领来的码注册一个账号，而且这个账号之后只能绑定领码的那个 Discord，所以领来的码转给别人也用不了。

达不到条件的，可以加入 QQ 群 **1098561701** 找管理员领取，或向已有账号的朋友要邀请码。

首次登录时需要在 Discord 绑定账号，绑定窗口要求照抄口令「本插件完全免费，小店死个妈」（英文用户可用 `DACT is free, resellers go to hell`）。

> 激活码使用后即失效，请勿把收到的激活码发布到 Issue 或其他公开位置。

### 4. 完成首次启动

1. 阅读首次弹出的第三方扩展声明，核对作者、来源、版本、权限和 SHA-256，再决定是否安装及授权。
2. 输入 `/actcompat` 打开控制中心。
3. 在“主页”确认“启用解析”和“自动启动解析器”已开启，“解析器”显示“运行中”。首次打开 1.0 会有一段新版导览，可随时跳过。
4. 输入 `/actcompat meter` 打开战斗统计，对木人或副本敌人造成有效伤害后即可看到数据。
5. 需要 Cactbot、Triggernometry、鲶鱼精或其他扩展时，再到“悬浮窗”和“扩展”页配置。

控制中心顶栏右侧的问号是完整的游戏内帮助，支持中英文关键词搜索和宏指令复制；顶栏搜索框（默认 Ctrl+Shift+K，可在设置里改键或关闭）会同时搜索设置项、页面和帮助。

> **从 0.4.x 更新到 1.0 后需要重新登录一次。** 为了按电脑名记录「最多 5 台设备」，1.0 发布时所有账号统一退出一次；配置、好友和云备份都不受影响。

1.0 起，好友在控制中心左侧导航，可以查找账号、处理好友申请和打开聊天，聊天也能拆成独立窗口。状态弹窗可设置在线状态及是否分享当前副本；来信提醒设置支持独立开关气泡和声音、调整位置与背景透明度、选择及试听四种提示音。每对好友双方合计保留最近 20 条历史和最新 3 条离线待收消息。这里的好友申请与注册用的邀请码是两个独立功能。

> 登录 FFLogs 网站账号后，可以在插件内上传 Network 日志：上传最新日志、选择其中几场上传、实时上传，或在战斗记录里上传单场。解析和上传在游戏之外的辅助进程中进行；第一次使用时会从 NuGet 下载微软官方的 V8 运行库（约 15 MB，按哈希校验）。“打开 FFLogs 上传日志”仍会打开本地 Network 日志目录并复制路径，用于手动上传。诊断日志用于排错，不能代替战斗日志。

## 界面预览

![控制中心概览](docs/images/readme/control-center-overview.png)

| 全局搜索 | 好友与聊天 |
| --- | --- |
| [![全局搜索](docs/images/readme/global-search.png)](docs/images/readme/global-search.png) | [![好友](docs/images/readme/friends.png)](docs/images/readme/friends.png) |
| **战斗记录 · 开荒进度** | **AI 助手** |
| [![战斗记录](docs/images/readme/encounter-history.png)](docs/images/readme/encounter-history.png) | [![AI 助手](docs/images/readme/ai-assistant.png)](docs/images/readme/ai-assistant.png) |
| **战斗统计** | **Cactbot 与 HTML 悬浮窗** |
| [![战斗统计设置](docs/images/readme/combat-meter-settings.png)](docs/images/readme/combat-meter-settings.png) | [![悬浮窗设置](docs/images/readme/overlay-settings.png)](docs/images/readme/overlay-settings.png) |
| **扩展** | **设置** |
| [![扩展管理](docs/images/readme/extension-management.png)](docs/images/readme/extension-management.png) | [![设置](docs/images/readme/general-settings.png)](docs/images/readme/general-settings.png) |
| **外观与皮肤** | **运行状态** |
| [![外观与皮肤](docs/images/readme/skins.png)](docs/images/readme/skins.png) | [![运行状态](docs/images/readme/runtime-status.png)](docs/images/readme/runtime-status.png) |

> 截图为 v1.0.0.0 默认皮肤「深海原色」，数据是插件内置的示例战斗与示例账号。点击小图可查看原图。

## 控制中心

| 页面 | 这里能做什么 |
| --- | --- |
| 主页 | 解析器、扩展、云同步和好友的状态卡片；快捷入口打开统计、战斗记录、运行状态与日志目录；开关解析、自动启动、失焦隐藏网页悬浮窗和精简模式 |
| 战斗统计 | 在三个互斥模板间切换；设置 8/24 人模式、DPS/HPS 排序、透明度和 FFLogs 估算；在样式编辑器的页面预览里点选槽位直接调整 |
| 战斗记录 | 近期战斗、开荒进度与日志文件 |
| 悬浮窗 | 安装 Cactbot；管理文字提醒、时间轴和自定义 HTML 悬浮窗；设置游戏失焦时隐藏网页悬浮窗 |
| 扩展 | 启停扩展；打开扩展配置；检查来源与更新；导入 DLL/ZIP；分配权限 |
| 好友 | 好友列表、申请与添加；聊天与来信提醒设置 |
| AI 助手 | 诊断问题、战斗复盘、使用问答与 AI 设置（服务商、API Key、模型） |
| 账号与云同步 | 注册或登录账号；选择是否自动登录；管理好友邀请码；上传、预览、恢复或回滚端到端加密配置 |
| 设置 | 自动检测或手动选择国服/国际服；外观与皮肤、场景方案；全局搜索快捷键；重启解析器；复制诊断；设置语言和快捷按钮；执行需再次确认的恢复出厂设置 |

“游戏区域”默认读取游戏 Framework 的原生客户端区域值：国服客户端使用国服网络协议，国际服客户端使用国际服网络协议；不根据 Dalamud 语言或安装路径判断，因此国际服中文语言包不会被误判。无法读取游戏区域时暂按国际服处理，并可手动覆盖；切换后插件会刷新正在运行的解析器与扩展 Host，而动作名和日志语言仍跟随游戏客户端。FFLogs 区间估算会同步使用国服 CN 分区或国际服最新全球分区。

## 常用命令

| 命令 | 作用 |
| --- | --- |
| `/actcompat` | 打开或关闭控制中心 |
| `/actcompat on` / `/actcompat off` | 明确打开 / 关闭控制中心 |
| `/actcompat meter on` / `/actcompat meter off` | 打开 / 关闭战斗统计；`meter toggle` 开着就关、关着就开，只写 `meter` 会打开并移到屏幕中间 |
| `/actcompat simple on` / `/actcompat simple off` | 进入 / 退出精简模式；精简主页只保留统计窗开关与退出入口 |
| `/actcompat history` | 打开近期战斗 |
| `/actcompat logs` | 打开已保存的日志文件列表 |
| `/actcompat status` | 查看解析器与各 Host 的运行状态 |
| `/actcompat cactbot` | 打开当前选择的 Cactbot 悬浮窗 |
| `/actcompat overlay [模板名]` | 打开当前或指定的 HTML 悬浮窗 |
| `/actcompat clear` | 清空当前战斗显示，不删除历史或原始日志 |

诊断与开发命令还包括 `/actcompat host`、`stop`、`sample`、`install "<DLL 或 ZIP 路径>"` 和 `factory-reset`。输入未知子命令时，插件会打开内置的完整命令页。

## 战斗统计怎么理解

- **DPS**：按每名玩家自己的有效动作时长计算。
- **EncDPS**：按整场战斗经过时间计算，更接近传统 ACT 的整场口径。
- **rDPS**：根据本地战斗事件和团队增益归属实时估算，不等于 FFLogs 服务器端结果。
- **HPS**：按本把战斗从开怪到结束的完整时间计算，包括转阶段和目标不可选中的时间。
- **最高伤害**：记录本场最高的一次命中；之后出现更高伤害时替换，相同伤害不抖动，下一场重新记录。
- **FFLogs 区间估算**：支持最新一层团队副本（普通、零式）和所有绝境战；把本场数据代入本地缓存曲线，只用于即时参考，不是上传后的正式排名。
- **`--`**：当前还没有足够的有效数据，不表示数值为零。

战斗结束后，实时统计会保留上一把结果；下一场出现有效数据后才从零替换。副本内团灭重开后也遵循这一规则；历史页仍把同一次进本放在一个文件夹里，每一把作为独立子记录保存。转阶段产生的 ACT 片段只在内部合并，不会被误拆成多把。

“重置当前战斗”只结束并清空当前显示，不会删除已经保存的历史和原始 Network 日志。玩家 ID 遮盖也只影响界面显示，不会改写日志内容。

## 扩展、权限与重启

“启用扩展”和“开放权限”是两个独立条件。一个扩展显示已启用，不代表它已经获得网络、文件、游戏指令、原生内存或高风险脚本权限。

| 组件 | 运行位置 | 更新或异常后优先操作 |
| --- | --- | --- |
| Triggernometry、PostNamazu、ACT.FoxTTS、自行导入的 SilverDasher | 共享 Host | `/actcompat status` →“重启共享 Host” |
| Cafe.Matcha | 抹茶专属 Host | `/actcompat status` →“重启抹茶 Host” |
| 自行导入的普通 ACT 扩展 | 通用 Host | `/actcompat status` →“重启通用 Host” |
| FFXIV_ACT_Plugin、OverlayPlugin | 游戏内解析器 | 控制中心“设置”→“重启解析器” |

传统 ACT 扩展以当前 Windows 用户权限运行。独立 Host 能避免大多数扩展崩溃直接带走 FFXIV，但它不是操作系统沙箱；同一 Host 内的恶意 DLL 仍可能调用桌面 API 或影响其他扩展。只安装可信来源，并只开放实际需要的权限。

第三方组件的维护来源、随包版本、安装模型和已验证范围见[第三方 ACT 扩展兼容说明](docs/third-party-compatibility.md)。

## 常见问题

### `/actcompat` 没反应或提示命令不存在

在 `/xlplugins` 中确认 Dalamud ACT Compat 已安装、已启用且没有加载错误。此时插件内的重启和诊断按钮也无法工作，先处理 Dalamud 显示的加载错误。

### 战斗统计窗口不见了或一直为空

1. 输入 `/actcompat meter`，并暂时关闭“脱战自动隐藏”。
2. 确认“主页”和 `/actcompat status` 中的解析器都是“运行中”。
3. 对木人或副本敌人实际造成几次有效伤害；仅进本、选中目标或打开窗口不会产生数据。
4. 仍为空时重启解析器，并重新产生一场新样本。

### 只有某个扩展、TTS、触发器或标点不能用

先确认扩展本身已启用且权限足够，再到 `/actcompat status` 只重启它所在的 Host。不要在解析器未运行时反复重装下游扩展。

### 悬浮窗能显示网页，但没有战斗数据

网页打开不等于数据协议已经连接。先确认解析器和 OverlayPlugin 正在运行，再检查该悬浮窗的现代 OverlayPlugin / ACTWS 自动检测状态并执行“重新检测”。

### 反馈问题需要什么

最方便的是点控制中心顶栏的反馈按钮：可以附截图、诊断日志和 AI 对话，回复会出现在好友「官方通知」。在 Issue 中反馈时，请提供 DACT 版本、发生时间、复现步骤、预期结果、实际现象、`/actcompat status` 中第一个失败的组件和“复制诊断日志”的完整内容。统计缺失或数值异常还需保留对应的 `Network_*.log`。提交前请自行检查角色名、服务器名和本地路径。

## 它是怎么运行的

```text
FFXIV / Dalamud 进程
└─ Dalamud ACT Compat
   ├─ FFXIV_ACT_Plugin + OverlayPlugin
   ├─ 控制中心、战斗统计、历史与悬浮窗
   ├─ 账号、好友和云同步的界面 ── 本机管道 ── DactAccount.exe（独立进程，不开源）
   └─ 有界 IPC
      ├─ 共享 Host：Triggernometry / PostNamazu / FoxTTS / 自行导入的 SilverDasher
      ├─ 抹茶 Host：Cafe.Matcha
      └─ 通用 Host：用户导入的兼容 ACT 扩展
```

解析器和 OverlayPlugin 留在游戏进程中，以便直接接收 Dalamud 数据并绘制界面；传统 ACT 扩展放到独立进程中，便于限流、诊断、停止和重启。IPC 只开放经过定义的消息和游戏指令入口，不向 Host 暴露任意函数指针。

## 开发与构建

需要 Windows、.NET 10 SDK、Git 子模块和 Dalamud API 15 开发文件。

```powershell
git clone --recurse-submodules https://github.com/JackyWilliam/DalamudActCompat.git
cd DalamudActCompat
dotnet restore DalamudActCompat.slnx
dotnet build DalamudActCompat.slnx -c Release
```

本仓库每个发布版更新一次，内容是该版本的完整源码、编译脚本和打包脚本；开发和测试在别处进行。`tools/collect-release.ps1` 会把编译结果打包成发布用的压缩包；打包自己编译的版本时加 `-AllowUnsigned`，这样的版本不能使用账号功能。

- [账号程序与通信方式](docs/account-program.md)
- [第三方许可证与告知](THIRD_PARTY_NOTICES.md)
- [名称和图标](TRADEMARKS.md)

## 许可证

Copyright (C) 2026 DalamudActCompat contributors.

Dalamud ACT Compat 以 [GPL-3.0](LICENSE.md) 发布。登录、好友聊天和云备份由独立程序 `DactAccount.exe` 完成，它不开源，也不在 GPL-3.0 范围内，见[说明](docs/account-program.md)和它的[许可证](vendor/DactAccount/LICENSE.txt)。许可证不授予 DACT 名称和图标的商标权利，修改版要和官方版本明显区分开，见[说明](TRADEMARKS.md)。随包第三方组件分别遵循各自许可证；详情见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) 和发布包内的 `LICENSES/` 目录。
